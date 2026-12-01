// Proves the bundled language servers from a customer's point of view, the JSON and YAML servers and one of the app's
// own, which its BundledServer item ships: each starts from where the build put it and checks a document, before
// Avalonia is set up. Exits with 0 when every check passes.
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Darp.CodeEditor;
using Darp.CodeEditor.BundledServers;
using Darp.CodeEditor.Json;
using Darp.CodeEditor.Yaml;

var errors = new List<string>();
string helpers = Path.Combine(AppContext.BaseDirectory, "helpers");
string folder = Directory.CreateTempSubdirectory("language-servers-").FullName;

string executable = OperatingSystem.IsWindows() ? "darp-quickjs.exe" : "darp-quickjs";
string rid =
    (
        OperatingSystem.IsWindows() ? "win"
        : OperatingSystem.IsMacOS() ? "osx"
        : "linux"
    ) + (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "-arm64" : "-x64");
string host = Path.Combine(helpers, "quickjs", rid, executable);
Check(File.Exists(host), $"The host is not at {host}.");
Check(File.Exists(Path.Combine(helpers, "quickjs", "LICENSE.md")), "The host has no license next to it.");
foreach (string server in new[] { "json-server", "yaml-server" })
{
    Check(File.Exists(Path.Combine(helpers, server, "server.js")), $"helpers/{server}/server.js is missing.");
    Check(File.Exists(Path.Combine(helpers, server, "THIRD-PARTY-NOTICES.txt")), $"{server} has no notices.");
    Check(File.Exists(Path.Combine(helpers, server, "LICENSE")), $"{server} has no license.");
}

try
{
    await using (
        LanguageServer json = JsonLanguageServer.Create(
            [
                new JsonSchema(new Uri("avares://LanguageServers/Schemas/settings.schema.json"))
                {
                    FileMatch = ["settings.json"],
                },
            ],
            Console.Error.WriteLine
        )
    )
    {
        using CodeDocument document = json.CreateDocument(
            CodeLanguage.Json,
            """{ "fontSize": "large" }""",
            Path.Combine(folder, "settings.json")
        );
        await UntilAsync(
            () => document.Diagnostics.Any(d => d.Message.Contains("Expected \"integer\"")),
            "The JSON server did not check the document against the app's schema."
        );
    }
    await using (
        LanguageServer yaml = YamlLanguageServer.Create(
            [
                new JsonSchema(new Uri("avares://LanguageServers/Schemas/settings.schema.json"))
                {
                    FileMatch = ["settings.yaml"],
                },
            ],
            Console.Error.WriteLine
        )
    )
    {
        using CodeDocument document = yaml.CreateDocument(
            CodeLanguage.Yaml,
            "fontSize: large\n",
            Path.Combine(folder, "settings.yaml")
        );
        await UntilAsync(
            () => document.Diagnostics.Any(d => d.Message.Contains("Expected \"integer\"")),
            "The YAML server did not check the document against the app's schema."
        );
    }
    await using (
        var greeting = new LanguageServer(
            BundledServer.Options("greeting-server") with
            {
                InitializationOptions = new JsonObject { ["greeting"] = "Hello from the app" },
                StandardError = Console.Error.WriteLine,
            }
        )
    )
    {
        using CodeDocument document = greeting.CreateDocument(CodeLanguage.PlainText, "Text");
        await UntilAsync(
            () => document.Diagnostics.Any(d => d.Message == "Hello from the app"),
            "The app's own server did not greet."
        );
    }
}
finally
{
    Directory.Delete(folder, recursive: true);
}

foreach (string error in errors)
    Console.Error.WriteLine(error);
Console.WriteLine(errors.Count == 0 ? "Passed." : "Failed.");
return errors.Count == 0 ? 0 : 1;

void Check(bool condition, string error)
{
    if (!condition)
        errors.Add(error);
}

async Task UntilAsync(Func<bool> condition, string error)
{
    for (int i = 0; i < 3000 && !condition(); i++)
        await Task.Delay(10);
    Check(condition(), error);
}
