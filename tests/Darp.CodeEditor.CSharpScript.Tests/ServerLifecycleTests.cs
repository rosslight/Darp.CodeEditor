using System.Buffers;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Darp.CodeEditor.CSharpScript.Protocol;
using Darp.CodeEditor.LanguageClient;
using Darp.CodeEditor.Lsp;
using Darp.CodeEditor.Tests;
using ScriptTests.Api;

namespace Darp.CodeEditor.CSharpScript.Tests;

public sealed class ServerLifecycleTests
{
    private static string[] Diagnosed(IEnumerable<JsonElement> messages) =>
        [
            .. messages
                .Where(m =>
                    m.TryGetProperty("method", out JsonElement method)
                    && method.ValueEquals("textDocument/publishDiagnostics")
                )
                .Select(m => m.GetProperty("params").GetProperty("version").GetRawText()),
        ];

    [Fact]
    public async Task A_restart_reopens_documents_in_their_environment()
    {
        Assert.SkipUnless(ScriptServerFixture.HasServer, "This app has no C# script server next to it.");
        var time = new ManualTime();
        await using var server = new CSharpScriptServer(new CSharpScriptServerOptions { TimeProvider = time });
        await server.StartAsync(TestContext.Current.CancellationToken);
        using var script = await Script<ScriptTestGlobals>.OpenAsync(
            server,
            new CSharpScriptEnvironment<ScriptTestGlobals> { Imports = ["ScriptTests.Api"] },
            $"var api = ApiType.Value;\n{Script<ScriptTestGlobals>.EndMarker}"
        );
        (await script.DiagnosticsAsync()).ShouldBeEmpty();
        int first = server.ProcessId.ShouldNotBeNull();

        Process.GetProcessById(first).Kill();
        // The server restarts after its delay.
        await Wait.UntilAsync(() => server.State == LanguageServerState.Restarting);
        time.Advance(TimeSpan.FromSeconds(0.5));
        await Wait.UntilAsync(() => server.ProcessId is { } id && id != first && script.Document.Features is not null);

        await Wait.UntilAsync(() => script.Document.Diagnostics.Count > 0);
        (await script.DiagnosticsAsync()).ShouldBeEmpty();
        CompletionList list = await script.CompleteAsync();
        list.Items.ShouldContain(item => item.Label == "ApiType");
    }

    [Fact]
    public async Task Only_the_latest_version_publishes_diagnostics()
    {
        await using var server = RawServer.Start();
        await server.InitializeAsync();
        var messages = new List<string> { RawServer.Open("untitled:a", "int x = 0;") };
        for (int version = 1; version <= 4; version++)
            messages.Add(RawServer.Change("untitled:a", version, $"int x = {version};"));
        await server.WriteAsync(messages);

        List<JsonElement> read = await server.ReadUntilAsync(m =>
            m.TryGetProperty("method", out JsonElement method)
            && method.ValueEquals("textDocument/publishDiagnostics")
            && m.GetProperty("params").GetProperty("version").GetInt32() == 4
        );
        Diagnosed(read).ShouldBe(["4"]);
    }

    [Fact]
    public async Task A_cancelled_request_stops_and_the_server_goes_on()
    {
        await using var server = RawServer.Start();
        await server.InitializeAsync();
        string text = string.Concat(Enumerable.Repeat("int value = Add(1, 2);\n", 2000));
        await server.WriteAsync([
            RawServer.Open("untitled:a", text),
            RawServer.Request(10, "textDocument/completion", RawServer.Position("untitled:a", 1000, 0)),
            """{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":10}}""",
        ]);
        JsonElement answer = (await server.ReadUntilAsync(m => IsAnswerTo(m, 10)))[^1];
        answer.GetProperty("error").GetProperty("code").GetInt32().ShouldBe(JsonRpcErrorCodes.RequestCancelled);

        await server.WriteAsync([
            RawServer.Request(11, "textDocument/completion", RawServer.Position("untitled:a", 1000, 0)),
        ]);
        JsonElement next = (await server.ReadUntilAsync(m => IsAnswerTo(m, 11)))[^1];
        next.GetProperty("result").GetProperty("items").GetArrayLength().ShouldBeGreaterThan(100);
    }

    [Fact]
    public async Task A_cancelled_request_keeps_the_two_lists_before_it_resolving()
    {
        await using var server = RawServer.Start();
        await server.InitializeAsync();
        string request = RawServer.Position("untitled:a", 0, "var builder = new Str".Length);
        await server.WriteAsync([RawServer.Open("untitled:a", "var builder = new Str")]);
        // The item of the first of two lists that reached the client.
        string first = "";
        for (int id = 10; id < 12; id++)
        {
            await server.WriteAsync([RawServer.Request(id, "textDocument/completion", request)]);
            JsonElement items = (await server.ReadUntilAsync(m => IsAnswerTo(m, id)))[^1]
                .GetProperty("result")
                .GetProperty("items");
            if (id == 10)
                first = items
                    .EnumerateArray()
                    .Single(i => i.GetProperty("label").ValueEquals("StringBuilder"))
                    .GetRawText();
        }

        await server.WriteAsync([
            RawServer.Request(12, "textDocument/completion", request),
            """{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":12}}""",
        ]);
        await server.ReadUntilAsync(m => IsAnswerTo(m, 12));

        await server.WriteAsync([RawServer.Request(13, "completionItem/resolve", first)]);
        JsonElement resolved = (await server.ReadUntilAsync(m => IsAnswerTo(m, 13)))[^1].GetProperty("result");
        resolved.TryGetProperty("additionalTextEdits", out JsonElement edits).ShouldBeTrue();
        edits.GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task A_client_without_insert_and_replace_edits_gets_an_edit_up_to_the_caret_inside_a_word()
    {
        await using var server = RawServer.Start();
        await server.InitializeAsync();
        await server.WriteAsync([
            RawServer.Open("untitled:a", "awatotals"),
            RawServer.Request(2, "textDocument/completion", RawServer.Position("untitled:a", 0, 3)),
        ]);
        JsonElement edit = (await server.ReadUntilAsync(m => IsAnswerTo(m, 2)))[^1]
            .GetProperty("result")
            .GetProperty("items")
            .EnumerateArray()
            .Single(i => i.GetProperty("label").ValueEquals("await"))
            .GetProperty("textEdit");
        edit.TryGetProperty("insert", out _).ShouldBeFalse();
        edit.GetProperty("range").GetProperty("end").GetProperty("character").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task Without_the_folder_of_dotnet_docs_hover_answers_without_them()
    {
        string missing = Path.Combine(AppContext.BaseDirectory, "missing-dotnet-docs");
        await using var server = RawServer.Start(ScriptAppFiles.ServerCommand(missing));
        await server.InitializeAsync();
        await server.WriteAsync([
            RawServer.Open("untitled:a", "var text = string.Concat(\"a\", \"b\");"),
            RawServer.Request(2, "textDocument/hover", RawServer.Position("untitled:a", 0, 20)),
        ]);
        JsonElement answer = (await server.ReadUntilAsync(m => IsAnswerTo(m, 2)))[^1];
        string hover = answer.GetProperty("result").GetProperty("contents").GetProperty("value").GetString() ?? "";
        hover.ShouldContain("string.Concat(");
        hover.ShouldNotContain("Concatenates");
    }

    [Fact]
    public void The_server_runs_on_the_host_of_the_installed_runtime_only()
    {
        string root = Directory.CreateTempSubdirectory("script-host").FullName;
        try
        {
            string installed = Path.Combine(root, "shared", "Microsoft.NETCore.App", "10.0.0");
            string selfContained = Path.Combine(root, "apps", "tools", "app");
            Directory.CreateDirectory(installed);
            Directory.CreateDirectory(selfContained);
            string host = Path.Combine(root, "dotnet");
            File.WriteAllText(host, "");

            ScriptAppFiles.InstalledHost(installed + Path.DirectorySeparatorChar, "").ShouldBe(host);
            ScriptAppFiles.InstalledHost(selfContained + Path.DirectorySeparatorChar, "").ShouldBeNull();
            File.Delete(host);
            ScriptAppFiles.InstalledHost(installed + Path.DirectorySeparatorChar, "").ShouldBeNull();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task A_reference_that_is_no_dotnet_assembly_is_left_out()
    {
        string folder = Directory.CreateTempSubdirectory("script-native").FullName;
        try
        {
            // A native library, as a publish for a runtime identifier puts next to the assemblies.
            string native = Path.Combine(folder, "native.dll");
            File.WriteAllBytes(native, [0x7F, (byte)'E', (byte)'L', (byte)'F', 0, 0, 0, 0]);
            await using var server = RawServer.Start();
            await server.InitializeAsync();
            await server.WriteAsync([
                RawServer.Open("untitled:a", "Gree", native),
                RawServer.Request(2, "textDocument/completion", RawServer.Position("untitled:a", 0, 4)),
            ]);
            JsonElement items = (await server.ReadUntilAsync(m => IsAnswerTo(m, 2)))[^1]
                .GetProperty("result")
                .GetProperty("items");
            items.EnumerateArray().ShouldContain(i => i.GetProperty("label").ValueEquals("Greeting"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_reference_without_xml_docs_next_to_it_has_those_in_a_folder_of_the_frameworks_docs()
    {
        string root = Directory.CreateTempSubdirectory("script-shared").FullName;
        try
        {
            // As a marked package that another shared framework of the app has: that framework's folder has no docs.
            ScriptEnvironmentData data = ScriptAppFiles
                .Read()
                .Describe(new CSharpScriptEnvironment<ScriptTestGlobals>());
            string extra = data.References.Single(r => r.EndsWith("Tests.Extra.dll", StringComparison.Ordinal));
            string shared = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "shared")).FullName, "Extra.dll");
            string docs = Directory.CreateDirectory(Path.Combine(root, "docs")).FullName;
            File.Copy(extra, shared);
            File.Copy(Path.ChangeExtension(extra, ".xml"), Path.Combine(docs, "Extra.xml"));
            await using var server = RawServer.Start(ScriptAppFiles.ServerCommand(docs));
            await server.InitializeAsync();
            string text = "ScriptTests.Extra.ExtraTools.Twice(2);";
            await server.WriteAsync([
                RawServer.Open(
                    "untitled:a",
                    text,
                    data with
                    {
                        References = [.. data.References.Select(r => r == extra ? shared : r)],
                    }
                ),
                RawServer.Request(2, "textDocument/hover", RawServer.Position("untitled:a", 0, 31)),
            ]);
            JsonElement answer = (await server.ReadUntilAsync(m => IsAnswerTo(m, 2)))[^1];
            string hover = answer.GetProperty("result").GetProperty("contents").GetProperty("value").GetString() ?? "";
            hover.ShouldContain("Doubles a number.");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_listed_file_of_a_shared_framework_is_in_its_folder_on_the_runtime_that_runs_the_app()
    {
        Assert.SkipWhen(AppContext.GetData("APP_CONTEXT_DEPS_FILES") is null, "No .NET host started this app.");
        ScriptAppFiles
            .PathOfListed("shared/Microsoft.NETCore.App/System.Runtime.dll")
            .ShouldBe(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "System.Runtime.dll"));
    }

    [Fact]
    public void The_frameworks_are_the_shared_ones_of_the_manifests_that_the_host_read_not_the_app()
    {
        // A .NET installation and an app, each in a folder with a semicolon, the app in one that looks like a framework's.
        string root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "dot;net"));
        string app = Path.Combine(root, "shared", "App", "1.0.0");
        string aspNetCore = Path.Combine(root, "dotnet", "shared", "Microsoft.AspNetCore.App", "10.0.1");
        string netCore = Path.Combine(root, "dotnet", "shared", "Microsoft.NETCore.App", "10.0.1");
        string tool = Path.Combine(root, "Tool", "1.0.0");
        string manifests = string.Join(
            ';',
            Path.Combine(app, "App.deps.json"),
            Path.Combine(tool, "Tool.deps.json"),
            Path.Combine(aspNetCore, "Microsoft.AspNetCore.App.deps.json"),
            Path.Combine(netCore, "Microsoft.NETCore.App.deps.json")
        );

        ScriptAppFiles
            .Frameworks(manifests, app + Path.DirectorySeparatorChar)
            .ShouldBe(
                new Dictionary<string, string>
                {
                    ["Microsoft.AspNetCore.App"] = aspNetCore,
                    ["Microsoft.NETCore.App"] = netCore,
                }
            );
        ScriptAppFiles.Frameworks(null, app).ShouldBeEmpty();
    }

    [Fact]
    public void A_helper_rolls_forward_to_the_newer_runtime_of_its_app()
    {
        foreach (string helper in (string[])["csharp-server", "csharp-runner"])
        {
            string folder = Path.Combine(AppContext.BaseDirectory, "helpers", helper);
            Assert.SkipUnless(Directory.Exists(folder), "This app has no C# helpers next to it.");
            string config = File.ReadAllText(Directory.GetFiles(folder, "*.runtimeconfig.json").Single());
            JsonDocument
                .Parse(config)
                .RootElement.GetProperty("runtimeOptions")
                .GetProperty("rollForward")
                .GetString()
                .ShouldBe("Major");
        }
    }

    [Fact]
    public void A_helper_on_the_installed_dotnet_runs_on_the_runtime_that_runs_the_app()
    {
        (_, string[] arguments) = ScriptAppFiles.RunnerCommand();
        Assert.SkipWhen(arguments is [], "This app starts its helpers through their app hosts.");
        string runtime = new DirectoryInfo(RuntimeEnvironment.GetRuntimeDirectory()).Name;
        arguments[..3].ShouldBe(["exec", "--fx-version", runtime]);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("-warnaserror+", false)]
    [InlineData("dotnet_diagnostic.CS8009.severity = error", false)]
    public async Task A_warning_of_the_emit_alone_keeps_the_severity_that_the_arguments_and_configs_give_it(
        string setting,
        bool compiles
    )
    {
        string folder = Directory.CreateTempSubdirectory("script-culture-").FullName;
        try
        {
            // A reference for a culture gets its warning only when the emit writes the script's reference to it.
            string cultured = Path.Combine(folder, "Cultured.dll");
            WriteCulturedAssembly(cultured);
            string config = Path.Combine(folder, "script.globalconfig");
            bool isArgument = setting.StartsWith('-');
            await File.WriteAllTextAsync(
                config,
                $"is_global = true\n{(isArgument ? "" : setting)}\n",
                TestContext.Current.CancellationToken
            );
            await using var server = RawServer.Start();
            await server.InitializeAsync();
            ScriptEnvironmentData data = ScriptAppFiles
                .Read()
                .Describe(
                    new CSharpScriptEnvironment<ScriptTestGlobals>
                    {
                        CompilerArguments = isArgument ? [setting] : ["-analyzerconfig:" + config],
                    }
                );
            string compile = JsonSerializer.Serialize(
                new ScriptCompileParams(
                    data with
                    {
                        References = [.. data.References, cultured],
                    },
                    "Cultured.Tools.Run();"
                ),
                ScriptProtocolJson.Default.ScriptCompileParams
            );
            await server.WriteAsync([RawServer.Request(2, ScriptCompileParams.Method, compile)]);
            JsonElement answer = (await server.ReadUntilAsync(m => IsAnswerTo(m, 2)))[^1];
            ScriptCompileResult result = answer
                .GetProperty("result")
                .Deserialize(ScriptProtocolJson.Default.ScriptCompileResult)
                .ShouldNotBeNull();
            if (compiles)
            {
                result.Diagnostics.ShouldBeEmpty();
                result.Script.ShouldNotBeNull();
            }
            else
            {
                LspDiagnostic error = result.Diagnostics.ShouldHaveSingleItem();
                error.Code.ShouldBe("CS8009");
                error.Severity.ShouldBe(1);
                result.Script.ShouldBeNull();
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// An assembly for French, as a satellite assembly is, but with a method to call: <c>Cultured.Tools.Run()</c>.
    /// </summary>
    private static void WriteCulturedAssembly(string path)
    {
        var metadata = new MetadataBuilder();
        metadata.AddModule(
            0,
            metadata.GetOrAddString("Cultured.dll"),
            metadata.GetOrAddGuid(Guid.NewGuid()),
            default,
            default
        );
        metadata.AddAssembly(
            metadata.GetOrAddString("Cultured"),
            new Version(1, 0, 0, 0),
            metadata.GetOrAddString("fr"),
            default,
            default,
            AssemblyHashAlgorithm.Sha1
        );
        AssemblyReferenceHandle runtime = metadata.AddAssemblyReference(
            metadata.GetOrAddString("System.Runtime"),
            new Version(8, 0, 0, 0),
            default,
            metadata.GetOrAddBlob((byte[])[0xB0, 0x3F, 0x5F, 0x7F, 0x11, 0xD5, 0x0A, 0x3A]),
            default,
            default
        );
        TypeReferenceHandle objectType = metadata.AddTypeReference(
            runtime,
            metadata.GetOrAddString("System"),
            metadata.GetOrAddString("Object")
        );
        var signature = new BlobBuilder();
        new BlobEncoder(signature).MethodSignature().Parameters(0, type => type.Void(), _ => { });
        var code = new InstructionEncoder(new BlobBuilder());
        code.OpCode(ILOpCode.Ret);
        var bodies = new BlobBuilder();
        int body = new MethodBodyStreamEncoder(bodies).AddMethodBody(code);
        MethodDefinitionHandle run = metadata.AddMethodDefinition(
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodImplAttributes.IL,
            metadata.GetOrAddString("Run"),
            metadata.GetOrAddBlob(signature),
            body,
            default
        );
        metadata.AddTypeDefinition(
            default,
            default,
            metadata.GetOrAddString("<Module>"),
            default,
            MetadataTokens.FieldDefinitionHandle(1),
            run
        );
        metadata.AddTypeDefinition(
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            metadata.GetOrAddString("Cultured"),
            metadata.GetOrAddString("Tools"),
            objectType,
            MetadataTokens.FieldDefinitionHandle(1),
            run
        );
        var image = new BlobBuilder();
        new ManagedPEBuilder(
            PEHeaderBuilder.CreateLibraryHeader(),
            new MetadataRootBuilder(metadata),
            bodies
        ).Serialize(image);
        using FileStream file = File.Create(path);
        image.WriteContentTo(file);
    }

    private static bool IsAnswerTo(JsonElement message, int id) =>
        message.TryGetProperty("id", out JsonElement value) && value.GetInt32() == id;

    /// <summary>
    /// The real server with a client that writes messages in one go, so that the server reads them one right after the
    /// other: what an editor's fast typing is, without depending on how fast this machine answers.
    /// </summary>
    private sealed class RawServer : IAsyncDisposable
    {
        private readonly ServerProcess _process;
        private readonly PipeFrames _frames;

        private RawServer(ServerProcess process)
        {
            _process = process;
            _frames = new PipeFrames(process.Output);
        }

        public static RawServer Start() => Start(ScriptAppFiles.ServerCommand());

        public static RawServer Start((string FileName, string[] Arguments) command)
        {
            Assert.SkipUnless(ScriptServerFixture.HasServer, "This app has no C# script server next to it.");
            (string fileName, string[] arguments) = command;
            var startInfo = new ProcessStartInfo(fileName);
            foreach (string argument in arguments)
                startInfo.ArgumentList.Add(argument);
            return new RawServer(ServerProcess.Start(startInfo, standardError: null));
        }

        public async Task InitializeAsync()
        {
            await WriteAsync([Request(1, "initialize", "{}")]);
            await ReadUntilAsync(m => IsAnswerTo(m, 1));
        }

        public static string Open(string uri, string text, params string[] moreReferences)
        {
            ScriptEnvironmentData data = ScriptAppFiles
                .Read()
                .Describe(new CSharpScriptEnvironment<ScriptTestGlobals>());
            return Open(uri, text, data with { References = [.. data.References, .. moreReferences] });
        }

        public static string Open(string uri, string text, ScriptEnvironmentData data)
        {
            string environment = JsonSerializer.Serialize(data, ScriptProtocolJson.Default.ScriptEnvironmentData);
            string document =
                $"\"uri\":\"{uri}\",\"languageId\":\"csharp\",\"version\":0,\"text\":{Quoted(text)},\"data\":{environment}";
            return "{\"jsonrpc\":\"2.0\",\"method\":\"textDocument/didOpen\",\"params\":{\"textDocument\":{"
                + document
                + "}}}";
        }

        public static string Change(string uri, int version, string text) =>
            $$$"""
                {"jsonrpc":"2.0","method":"textDocument/didChange","params":{"textDocument":{"uri":"{{{uri}}}","version":{{{version}}}},"contentChanges":[{"text":{{{Quoted(
                    text
                )}}}}]}}
                """;

        public static string Request(int id, string method, string parameters) =>
            $$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"{{{method}}}","params":{{{parameters}}}}""";

        public static string Position(string uri, int line, int character) =>
            $$$"""{"textDocument":{"uri":"{{{uri}}}"},"position":{"line":{{{line}}},"character":{{{character}}}},"context":{"triggerKind":1}}""";

        private static string Quoted(string text) => JsonSerializer.Serialize(text, ScriptTestJson.Default.String);

        /// <summary>Writes <paramref name="messages"/> in one write.</summary>
        public async Task WriteAsync(IEnumerable<string> messages)
        {
            var frames = new StringBuilder();
            foreach (string message in messages)
                frames.Append($"Content-Length: {Encoding.UTF8.GetByteCount(message)}\r\n\r\n").Append(message);
            byte[] bytes = Encoding.UTF8.GetBytes(frames.ToString());
            await _process.Input.WriteAsync(bytes, TestContext.Current.CancellationToken);
            await _process.Input.FlushAsync(TestContext.Current.CancellationToken);
        }

        /// <summary>Reads messages, up to the first that <paramref name="last"/> holds for.</summary>
        public async Task<List<JsonElement>> ReadUntilAsync(Func<JsonElement, bool> last)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            var messages = new List<JsonElement>();
            while (true)
            {
                JsonElement message = await _frames.ReadAsync(timeout.Token);
                messages.Add(message);
                if (last(message))
                    return messages;
            }
        }

        public ValueTask DisposeAsync()
        {
            _process.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Reads the protocol's frames of a stream.</summary>
    private sealed class PipeFrames(Stream stream)
    {
        private readonly Stream _stream = stream;
        private readonly ArrayBufferWriter<byte> _buffer = new();

        public async Task<JsonElement> ReadAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                if (TryTake(out JsonElement message))
                    return message;
                Memory<byte> memory = _buffer.GetMemory(64 * 1024);
                int read = await _stream.ReadAsync(memory, cancellationToken);
                if (read == 0)
                    throw new EndOfStreamException();
                _buffer.Advance(read);
            }
        }

        private bool TryTake(out JsonElement message)
        {
            message = default;
            ReadOnlySpan<byte> written = _buffer.WrittenSpan;
            int headerEnd = written.IndexOf("\r\n\r\n"u8);
            if (headerEnd < 0)
                return false;
            string header = Encoding.ASCII.GetString(written[..headerEnd]);
            int length = int.Parse(
                header["Content-Length: ".Length..],
                System.Globalization.CultureInfo.InvariantCulture
            );
            int start = headerEnd + 4;
            if (written.Length < start + length)
                return false;
            message = JsonElement.Parse(written.Slice(start, length));
            byte[] rest = written[(start + length)..].ToArray();
            _buffer.ResetWrittenCount();
            _buffer.Write(rest);
            return true;
        }
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class ScriptTestJson : System.Text.Json.Serialization.JsonSerializerContext;
