using System.Text.Json.Nodes;

namespace Darp.CodeEditor.BundledServers.Tests;

/// <summary>
/// A check that is still running when its document changes, or closes and opens again, as the JSON and YAML servers
/// publish theirs: here one of a server whose checks wait for the client. The old text's problems would cover the new
/// text.
/// </summary>
public sealed class LateCheckTests
{
    private readonly string _uri = new Uri(Path.Combine(Path.GetTempPath(), "late-check", "held.json")).AbsoluteUri;

    [Fact]
    public async Task Shows_nothing_of_the_text_before_the_document_opened_again()
    {
        await using var server = new RawServer("held-server");
        await server.InitializeAsync();
        await server.OpenAsync(_uri, "json", "old");
        JsonObject oldCheck = await server.ServerRequestAsync("test/check");
        await server.CloseAsync(_uri);
        (await server.DiagnosticsAsync(_uri)).ShouldBeEmpty();
        await server.OpenAsync(_uri, "json", "new");

        await ShowsNothingOfTheOldCheckAsync(server, oldCheck);
    }

    /// <summary>The document is the same, and only its version tells the old text from the new.</summary>
    [Fact]
    public async Task Shows_nothing_of_the_version_before_the_document_changed()
    {
        await using var server = new RawServer("held-server");
        await server.InitializeAsync();
        await server.OpenAsync(_uri, "json", "old");
        JsonObject oldCheck = await server.ServerRequestAsync("test/check");
        await server.ChangeAsync(_uri, 1, "new");

        await ShowsNothingOfTheOldCheckAsync(server, oldCheck);
    }

    /// <summary>Answers the new text's check, then the old's with a problem, which the server must not publish.</summary>
    private async Task ShowsNothingOfTheOldCheckAsync(RawServer server, JsonObject oldCheck)
    {
        JsonObject newCheck = await server.ServerRequestAsync("test/check");
        await server.AnswerAsync(newCheck, new JsonArray());
        (await server.DiagnosticsAsync(_uri)).ShouldBeEmpty();

        await server.AnswerAsync(oldCheck, new JsonArray(Problem("A problem of the old text")));
        await server.RequestAsync("test/flush", new JsonObject());

        server.PublishedSoFar(_uri).ShouldBeEmpty();
    }

    private static JsonObject Problem(string message) =>
        new()
        {
            ["range"] = new JsonObject
            {
                ["start"] = new JsonObject { ["line"] = 0, ["character"] = 0 },
                ["end"] = new JsonObject { ["line"] = 0, ["character"] = 3 },
            },
            ["message"] = message,
        };
}
