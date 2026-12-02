using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using ScriptTests.Api;

namespace Darp.CodeEditor.CSharpScript.Tests;

/// <summary>
/// The analyzers that the test app marks with <c>CSharpScriptAnalyzer</c>: BannedApiAnalyzers, and a project of its own
/// whose analyzer warns at a marker and names the version of its dependency, whose suppressor suppresses a compiler
/// warning, and whose generator would break any compilation that ran it.
/// </summary>
[Collection(ScriptServerFixture.Collection)]
public sealed class ScriptAnalyzerTests(ScriptServerFixture fixture)
{
    private const string Marker = "int ScriptAnalyzerMarker = 1;";
    private const string MarkerId = "SCRIPTTEST01";
    private const string AnalyzerFile = "Darp.CodeEditor.CSharpScript.Tests.Analyzer.dll";
    private const string BannedCall = """var value = Environment.GetEnvironmentVariable("PATH");""";

    private static readonly CSharpScriptEnvironment<ScriptTestGlobals> s_banned = new()
    {
        CompilerArguments = ["-additionalfile:BannedSymbols.txt", "-warnaserror+:RS0030"],
    };

    private readonly ScriptServerFixture _fixture = fixture;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Where the build put the marked project's files, relative to the app.</summary>
    private const string MarkedFolder = "helpers/script-analyzers/Darp.CodeEditor.CSharpScript.Tests.Analyzer";

    /// <summary>Where the build put the marked project's analyzer, relative to the app.</summary>
    private const string MarkedAnalyzer = $"{MarkedFolder}/{AnalyzerFile}";

    [Fact]
    public async Task A_marked_package_reads_its_additional_file_and_its_error_keeps_the_script_from_compiling()
    {
        using var script = await _fixture.OpenAsync(BannedCall + "\n" + Script<ScriptTestGlobals>.EndMarker, s_banned);
        Diagnostic diagnostic = (await script.DiagnosticsAsync()).ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe("RS0030");
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
        diagnostic.Message.ShouldContain("Read settings through the session instead");

        script.Document.Text = BannedCall;
        CSharpScriptCompilation<ScriptTestGlobals> compilation = await script.Document.CompileAsync(Token);
        compilation.Diagnostics.ShouldHaveSingleItem().Code.ShouldBe("RS0030");
        compilation.Script.ShouldBeNull();

        CSharpScriptCompilation<ScriptTestGlobals> quiet = await _fixture.Server.CompileAsync(
            s_banned with
            {
                CompilerArguments = [.. s_banned.CompilerArguments, "-nowarn:RS0030"],
            },
            BannedCall,
            Token
        );
        quiet.Diagnostics.ShouldBeEmpty();
        quiet.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task Skipping_analyzers_lets_a_banned_call_compile()
    {
        CSharpScriptCompilation<ScriptTestGlobals> compilation = await _fixture.Server.CompileAsync(
            s_banned with
            {
                CompilerArguments = [.. s_banned.CompilerArguments, "-skipanalyzers+"],
            },
            BannedCall,
            Token
        );
        compilation.Diagnostics.ShouldBeEmpty();
        compilation.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task BannedApiAnalyzers_finds_a_banned_call_inside_a_method_but_not_in_a_top_level_statement()
    {
        const string statement = """Console.WriteLine("banned");""";
        using var script = await _fixture.OpenAsync(statement + "\n" + Script<ScriptTestGlobals>.EndMarker, s_banned);
        (await script.DiagnosticsAsync()).ShouldBeEmpty();

        script.Document.Text = $"void Print() {{ {statement} }}\nPrint();\n{Script<ScriptTestGlobals>.EndMarker}";
        Diagnostic diagnostic = (await script.DiagnosticsAsync()).ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe("RS0030");
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task A_marked_project_checks_every_script_without_running_its_generator()
    {
        using var script = await _fixture.OpenAsync(Marker + "\n" + Script<ScriptTestGlobals>.EndMarker);
        Diagnostic diagnostic = (await script.DiagnosticsAsync()).ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(MarkerId);
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Warning);

        script.Document.Text = Marker;
        (await script.Document.CompileAsync(Token)).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task A_dependency_that_the_app_copies_next_to_a_marked_projects_analyzer_loads_before_the_servers()
    {
        using var script = await _fixture.OpenAsync(
            "int ScriptAnalyzerDependency = 1;\n" + Script<ScriptTestGlobals>.EndMarker
        );
        Diagnostic diagnostic = (await script.DiagnosticsAsync()).ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe("SCRIPTTEST02");
        diagnostic.Message.ShouldBe("The analyzer's dependency is System.Composition.AttributedModel 8.0.0.0");
    }

    [Theory]
    [InlineData("")]
    [InlineData("-warnaserror+")]
    [InlineData("dotnet_diagnostic.CS0219.severity = error")]
    public async Task A_marked_suppressor_suppresses_a_compiler_warning_also_as_an_error(string setting)
    {
        const string suppressed = "void Suppressed() { int SuppressedByScriptAnalyzer = 1; }";
        string config = Path.Combine(AppContext.BaseDirectory, $"script-{Guid.NewGuid():N}.globalconfig");
        bool isArgument = setting.StartsWith('-');
        await File.WriteAllTextAsync(config, $"is_global = true\n{(isArgument ? "" : setting)}\n", Token);
        try
        {
            var environment = new CSharpScriptEnvironment<ScriptTestGlobals>
            {
                CompilerArguments = isArgument ? [setting] : ["-analyzerconfig:" + config],
            };
            using var script = await _fixture.OpenAsync(
                $"{suppressed}\nvoid Kept() {{ int kept = 1; }}\n{Script<ScriptTestGlobals>.EndMarker}",
                environment
            );
            Diagnostic kept = (await script.DiagnosticsAsync()).ShouldHaveSingleItem();
            kept.Code.ShouldBe("CS0219");
            kept.Start.ShouldBe(new TextPosition(2, 19));
            kept.Severity.ShouldBe(setting == "" ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error);

            script.Document.Text = suppressed;
            CSharpScriptCompilation<ScriptTestGlobals> compilation = await script.Document.CompileAsync(Token);
            compilation.Diagnostics.ShouldBeEmpty();
            compilation.Succeeded.ShouldBeTrue();
        }
        finally
        {
            File.Delete(config);
        }
    }

    [Theory]
    [InlineData("suggestion", DiagnosticSeverity.Information)]
    [InlineData("silent", DiagnosticSeverity.Hint)]
    [InlineData("error", DiagnosticSeverity.Error)]
    public async Task A_relative_global_config_sets_an_analyzers_severity(string setting, DiagnosticSeverity severity)
    {
        string name = $"script-{Guid.NewGuid():N}.globalconfig";
        string path = Path.Combine(AppContext.BaseDirectory, name);
        await File.WriteAllTextAsync(
            path,
            $"is_global = true\ndotnet_diagnostic.{MarkerId}.severity = {setting}\n",
            Token
        );
        try
        {
            using var script = await _fixture.OpenAsync(
                Marker + "\n" + Script<ScriptTestGlobals>.EndMarker,
                new() { CompilerArguments = ["-analyzerconfig:" + name] }
            );
            Diagnostic diagnostic = (await script.DiagnosticsAsync()).ShouldHaveSingleItem();
            diagnostic.Code.ShouldBe(MarkerId);
            diagnostic.Severity.ShouldBe(severity);

            script.Document.Text = Marker;
            (await script.Document.CompileAsync(Token)).Succeeded.ShouldBe(severity != DiagnosticSeverity.Error);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task An_analyzer_argument_is_relative_to_the_app_and_a_marked_file_runs_once()
    {
        byte[] marked = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, MarkedAnalyzer), Token);
        string copy = await CopyAsync(marked);
        try
        {
            string relative = Path.GetRelativePath(AppContext.BaseDirectory, copy);
            using var script = await _fixture.OpenAsync(
                Marker + "\n" + Script<ScriptTestGlobals>.EndMarker,
                new() { CompilerArguments = [$"-analyzer:{MarkedAnalyzer},{relative}"] }
            );
            IReadOnlyList<Diagnostic> diagnostics = await script.DiagnosticsAsync();
            diagnostics.Count.ShouldBe(2);
            diagnostics.ShouldAllBe(diagnostic => diagnostic.Code == MarkerId);
        }
        finally
        {
            TryDelete(copy);
        }
    }

    [Fact]
    public async Task An_analyzer_built_for_a_newer_Roslyn_is_an_error_at_the_start_of_the_script()
    {
        byte[] marked = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, MarkedAnalyzer), Token);
        string newer = await CopyAsync(ReferencingRoslyn(marked, 99));
        try
        {
            using var script = await _fixture.OpenAsync(
                Script<ScriptTestGlobals>.EndMarker,
                new() { CompilerArguments = [$"-analyzer:{newer}"] }
            );
            Diagnostic error = (await script.DiagnosticsAsync()).ShouldHaveSingleItem();
            error.Severity.ShouldBe(DiagnosticSeverity.Error);
            error.Start.ShouldBe(new TextPosition(1, 1));
            error.Message.ShouldContain(newer);
            error.Message.ShouldContain("Roslyn 99.");
        }
        finally
        {
            TryDelete(newer);
        }
    }

    [Fact]
    public async Task A_missing_analyzer_is_an_error_at_the_start_of_the_script()
    {
        using var script = await _fixture.OpenAsync(
            Script<ScriptTestGlobals>.EndMarker,
            new() { CompilerArguments = ["-analyzer:Missing.Analyzer.dll"] }
        );
        Diagnostic error = (await script.DiagnosticsAsync()).ShouldHaveSingleItem();
        error.Severity.ShouldBe(DiagnosticSeverity.Error);
        error.Start.ShouldBe(new TextPosition(1, 1));
        error.Message.ShouldContain(Path.Combine(AppContext.BaseDirectory, "Missing.Analyzer.dll"));
    }

    /// <summary>
    /// <paramref name="image"/> as the test analyzer's file in a new folder of the app's: the server loads the files of
    /// each folder together, so the copy loads apart from the marked analyzer.
    /// </summary>
    private static async Task<string> CopyAsync(byte[] image)
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "test-analyzers", $"{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, AnalyzerFile);
        await File.WriteAllBytesAsync(path, image, Token);
        return path;
    }

    /// <summary>Deletes the folder of a copy, unless the server that loaded it holds it, as on Windows.</summary>
    private static void TryDelete(string copy)
    {
        try
        {
            Directory.Delete(Path.GetDirectoryName(copy)!, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// <paramref name="image"/> as if it were built against Roslyn <paramref name="major"/>.0: the major version of its
    /// reference to <c>Microsoft.CodeAnalysis</c>, the first two bytes of the reference's row, changed in place.
    /// </summary>
    private static byte[] ReferencingRoslyn(byte[] image, ushort major)
    {
        using var pe = new PEReader(new MemoryStream(image));
        MetadataReader metadata = pe.GetMetadataReader();
        AssemblyReferenceHandle roslyn = metadata.AssemblyReferences.Single(handle =>
            metadata.StringComparer.Equals(metadata.GetAssemblyReference(handle).Name, "Microsoft.CodeAnalysis")
        );
        int row =
            pe.PEHeaders.MetadataStartOffset
            + metadata.GetTableMetadataOffset(TableIndex.AssemblyRef)
            + (MetadataTokens.GetRowNumber(roslyn) - 1) * metadata.GetTableRowSize(TableIndex.AssemblyRef);
        byte[] patched = [.. image];
        BinaryPrimitives.WriteUInt16LittleEndian(patched.AsSpan(row), major);
        return patched;
    }
}
