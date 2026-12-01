using System.Text.Json.Nodes;

namespace Darp.CodeEditor.BundledServers.Tests;

/// <summary>
/// The first requests of a client that sends them right after <c>initialized</c> and leaves the server's questions for
/// settings unanswered: a server answers them with the app's schemas all the same.
/// </summary>
public sealed class FirstRequestTests
{
    private const string Schema = """
        { "properties": { "name": { "type": "string" }, "port": { "type": "integer", "description": "The listening port." } } }
        """;

    [Theory]
    [InlineData("json-server", "json", "{\"port\": 1, |}", "name", "The listening port")]
    [InlineData("yaml-server", "yaml", "port: 1\n|", "name", "The listening port")]
    public async Task Answer_with_the_schemas_while_the_settings_are_unanswered(
        string bundle,
        string language,
        string marked,
        string label,
        string description
    )
    {
        await using var server = new RawServer(bundle);
        string uri = new Uri(Path.Combine(Path.GetTempPath(), "first-request", "config." + language)).AbsoluteUri;
        (string text, int caret) = Editor.Parse(marked);
        await server.InitializeAsync(
            new JsonObject
            {
                ["uri"] = "https://example.com/config.schema.json",
                ["fileMatch"] = new JsonArray("config." + language),
                ["content"] = Schema,
            }
        );
        await server.OpenAsync(uri, language, text);

        JsonNode? completion = await server.RequestAsync("textDocument/completion", RawServer.At(uri, text, caret));
        JsonNode? hover = await server.RequestAsync(
            "textDocument/hover",
            RawServer.At(uri, text, text.IndexOf("port", StringComparison.Ordinal) + 1)
        );

        JsonArray items = completion as JsonArray ?? completion?["items"]?.AsArray() ?? [];
        items.Select(item => item?["label"]?.GetValue<string>()).ShouldContain(label);
        (hover?.ToJsonString() ?? "").ShouldContain(description);
    }
}
