using System.Text.Json.Nodes;
using Darp.CodeEditor;

namespace Sample.Shell;

/// <summary>
/// The app's settings for its language servers, in sections as VS Code's settings are: VS Code's JSON server checks
/// documents only when a setting says so.
/// </summary>
/// <remarks>
/// VS Code's JSON server reads its settings only when the client sends all of them. Other sections, such as the YAML
/// server's <c>yaml</c> and Pyright's <c>python</c>, have no settings: the servers' defaults apply.
/// </remarks>
internal static class ServerSettings
{
    /// <summary>The settings of <paramref name="request"/>'s section, or all of them; called on any thread.</summary>
    public static JsonNode? Get(LanguageServerSettingsRequest request) =>
        request.Section switch
        {
            null => new JsonObject { ["json"] = Json() },
            "json" => Json(),
            _ => null,
        };

    private static JsonObject Json() => new() { ["validate"] = new JsonObject { ["enable"] = true } };
}
