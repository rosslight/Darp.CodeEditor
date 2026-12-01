using System.Text.Json.Nodes;

namespace Darp.CodeEditor.BundledServers.Tests;

/// <summary>
/// Documents and schemas at Windows paths, such as <c>file:///C:/Projects/service.json</c>, on any machine: a schema that
/// a document names relative to itself resolves to the drive's folder.
/// </summary>
public sealed class WindowsPathTests
{
    /// <summary>The schema of the document's folder, which the app registers with its text: no file is read.</summary>
    private static readonly JsonObject s_portSchema = new()
    {
        ["uri"] = "file:///C:/Projects/port.schema.json",
        ["content"] = """{ "properties": { "port": { "type": "integer", "description": "The listening port." } } }""",
    };

    [Theory]
    [InlineData("json-server", "json", "{ \"$schema\": \"./port.schema.json\", \"port\": \"80\" }")]
    [InlineData("yaml-server", "yaml", "# yaml-language-server: $schema=./port.schema.json\nport: \"80\"\n")]
    public async Task Resolve_a_relative_schema_against_a_drives_folder(string bundle, string language, string text)
    {
        await using var server = new RawServer(bundle);
        const string Uri = "file:///C:/Projects/service.";
        await server.InitializeAsync(s_portSchema.DeepClone().AsObject());
        await server.OpenAsync(Uri + language, language, text);

        string[] diagnostics = await server.DiagnosticsAsync(Uri + language);
        JsonNode? hover = await server.RequestAsync(
            "textDocument/hover",
            RawServer.At(Uri + language, text, text.LastIndexOf("port", StringComparison.Ordinal) + 1)
        );

        diagnostics.ShouldHaveSingleItem().ShouldContain("Expected \"integer\"");
        (hover?.ToJsonString() ?? "").ShouldContain("The listening port");
    }
}
