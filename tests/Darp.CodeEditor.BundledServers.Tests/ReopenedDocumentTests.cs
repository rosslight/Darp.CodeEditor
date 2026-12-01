using System.Text.Json.Nodes;

namespace Darp.CodeEditor.BundledServers.Tests;

/// <summary>
/// A document that closes and opens again with other text at the same version, as the editor's client opens it.
/// </summary>
public sealed class ReopenedDocumentTests
{
    private static readonly JsonObject s_portSchema = new()
    {
        ["uri"] = "https://example.com/port.schema.json",
        ["content"] = """{ "properties": { "port": { "type": "integer" } } }""",
    };

    /// <summary>From a client that leaves the server's questions for settings unanswered.</summary>
    [Theory]
    [InlineData("json-server", "json", "{ \"port\": \"80\" }", "{ \"port\": 80 }")]
    [InlineData("yaml-server", "yaml", "port: \"80\"\n", "port: 80\n")]
    public async Task Get_the_diagnostics_of_their_new_text(string bundle, string language, string before, string after)
    {
        await using var server = new RawServer(bundle);
        string uri = new Uri(Path.Combine(Path.GetTempPath(), "reopened", "service." + language)).AbsoluteUri;
        JsonObject schema = s_portSchema.DeepClone().AsObject();
        schema["fileMatch"] = new JsonArray("service." + language);
        await server.InitializeAsync(schema);
        await server.OpenAsync(uri, language, before);
        (await server.DiagnosticsAsync(uri)).ShouldHaveSingleItem().ShouldContain("Expected \"integer\"");
        await server.CloseAsync(uri);
        (await server.DiagnosticsAsync(uri)).ShouldBeEmpty();

        await server.OpenAsync(uri, language, after);

        (await server.DiagnosticsAsync(uri)).ShouldBeEmpty();
    }
}
