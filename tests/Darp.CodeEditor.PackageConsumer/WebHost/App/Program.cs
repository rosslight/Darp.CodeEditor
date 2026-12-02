// An app that runs on ASP.NET Core too. A script uses a type of a marked package that the shared framework also has:
// it compiles and runs in a session on the assembly that the app uses, also where the script API alone is named, and
// the C# server completes its members as an editor asks. Exits with 0 if so.
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using ConsumerWebHost;
using Darp.CodeEditor.CSharpScript;
using Darp.CodeEditor.CSharpScript.Runner;

Console.WriteLine($"On {typeof(Microsoft.AspNetCore.Http.PathString).Assembly.GetName().Name}");
var environment = new CSharpScriptEnvironment<WebHostGlobals> { Imports = ["Microsoft.Extensions.Logging"] };
await using var server = new CSharpScriptServer();
CSharpScriptCompilation<WebHostGlobals> compiled = await server.CompileAsync(
    environment,
    """await ReportAsync($"{Threshold} {LogLevel.Error} {typeof(LogLevel).Assembly.GetName().Version}");"""
);
if (compiled.Script is not { } script)
{
    Console.Error.WriteLine(string.Join("; ", compiled.Diagnostics.Select(d => $"{d.Code} {d.Message}")));
    return 1;
}

// Named alone, the script API depends on the package privately: the compiler still reads it, from the framework.
CSharpScriptCompilation<WebHostGlobals> named = await server.CompileAsync(
    new CSharpScriptEnvironment<WebHostGlobals> { References = ["Api"] },
    "var threshold = Threshold.ToString();"
);
if (named.Script is null)
{
    Console.Error.WriteLine(string.Join("; ", named.Diagnostics.Select(d => $"{d.Code} {d.Message}")));
    return 1;
}
var app = new WebHostApp();
await using (
    CSharpScriptSession<IWebHostSession, WebHostSession> session = await CSharpScriptSession.StartAsync<
        IWebHostApp,
        IWebHostSession,
        WebHostSession
    >(app)
)
{
    CSharpScriptRun run = await session.StartScriptAsync(script);
    await run.Completion.WaitAsync(TimeSpan.FromSeconds(60));
}
if (app.Reported != $"Warning Error {typeof(Microsoft.Extensions.Logging.LogLevel).Assembly.GetName().Version}")
{
    Console.Error.WriteLine($"The script reported '{app.Reported}'.");
    return 1;
}

string[] labels = await CompleteAsync("var level = LogLevel.");
if (!labels.Contains("Warning"))
{
    Console.Error.WriteLine($"Completion of LogLevel's members gave: {string.Join(", ", labels)}");
    return 1;
}
Console.WriteLine("Passed.");
return 0;

// The labels that the published C# server completes at the end of text, in the environment above. A listed file of
// ASP.NET Core is in its folder.
static async Task<string[]> CompleteAsync(string text)
{
    string helpers = Path.Combine(AppContext.BaseDirectory, "helpers");
    string aspNetCore = Path.GetDirectoryName(typeof(Microsoft.AspNetCore.Http.PathString).Assembly.Location) ?? "";
    string host = Path.Combine(helpers, "csharp-server", "Darp.CodeEditor.CSharpScript.Server");
    ProcessStartInfo start = File.Exists(host + (OperatingSystem.IsWindows() ? ".exe" : ""))
        ? new(host + (OperatingSystem.IsWindows() ? ".exe" : ""))
        : new("dotnet", ["exec", host + ".dll"]);
    start.ArgumentList.Add(Path.Combine(helpers, "framework-docs"));
    start.RedirectStandardInput = true;
    start.RedirectStandardOutput = true;
    using Process process = Process.Start(start)!;
    string[] files =
    [
        .. File.ReadAllLines(Path.Combine(helpers, "script-references.txt"))
            .Select(file =>
                file.StartsWith("shared/", StringComparison.Ordinal)
                    ? Path.Combine(aspNetCore, Path.GetFileName(file))
                    : Path.Combine(AppContext.BaseDirectory, file)
            ),
    ];
    var data = new JsonObject
    {
        ["globalsType"] = typeof(WebHostGlobals).FullName,
        ["globalsAssembly"] = files.Single(file => Path.GetFileName(file) == "Api.dll"),
        ["references"] = new JsonArray([.. files.Select(file => (JsonNode)file)]),
        ["imports"] = new JsonArray("Microsoft.Extensions.Logging"),
        ["languageVersion"] = "latest",
        ["nullable"] = true,
        ["compilerArguments"] = new JsonArray(),
        ["appBaseDirectory"] = AppContext.BaseDirectory,
    };
    var document = new JsonObject { ["uri"] = "untitled:a" };
    Stream input = process.StandardInput.BaseStream;
    await SendAsync(
        input,
        new JsonObject
        {
            ["id"] = 1,
            ["method"] = "initialize",
            ["params"] = new JsonObject(),
        }
    );
    await SendAsync(
        input,
        new JsonObject
        {
            ["method"] = "textDocument/didOpen",
            ["params"] = new JsonObject
            {
                ["textDocument"] = new JsonObject
                {
                    ["uri"] = "untitled:a",
                    ["languageId"] = "csharp",
                    ["version"] = 0,
                    ["text"] = text,
                    ["data"] = data,
                },
            },
        }
    );
    await SendAsync(
        input,
        new JsonObject
        {
            ["id"] = 2,
            ["method"] = "textDocument/completion",
            ["params"] = new JsonObject
            {
                ["textDocument"] = document,
                ["position"] = new JsonObject { ["line"] = 0, ["character"] = text.Length },
                ["context"] = new JsonObject { ["triggerKind"] = 1 },
            },
        }
    );
    Stream output = process.StandardOutput.BaseStream;
    while (await ReadAsync(output) is { } message)
    {
        if (message["id"]?.GetValue<int>() == 2)
        {
            input.Close();
            return [.. message["result"]!["items"]!.AsArray().Select(item => item!["label"]!.GetValue<string>())];
        }
    }
    return [];
}

static async Task SendAsync(Stream input, JsonObject message)
{
    message["jsonrpc"] = "2.0";
    byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString());
    await input.WriteAsync(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
    await input.WriteAsync(body);
    await input.FlushAsync();
}

// One message of the server, framed by its Content-Length header; null when its output ends.
static async Task<JsonNode?> ReadAsync(Stream output)
{
    var header = new StringBuilder();
    while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
    {
        int next = output.ReadByte();
        if (next < 0)
            return null;
        header.Append((char)next);
    }
    int length = int.Parse(header.ToString().Split("Content-Length: ")[1].Split("\r\n")[0]);
    byte[] body = new byte[length];
    await output.ReadExactlyAsync(body);
    return JsonNode.Parse(body);
}

sealed class WebHostApp : IWebHostApp
{
    public string? Reported { get; private set; }

    public Task ReportAsync(string text, CancellationToken cancellationToken)
    {
        Reported = text;
        return Task.CompletedTask;
    }
}
