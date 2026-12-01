using System.Text.Json.Nodes;
using Avalonia.Platform;

namespace Darp.CodeEditor.BundledServers;

/// <summary>
/// A JSON schema for the JSON and YAML language servers, and the files it applies to. The server finds it by its URI,
/// also when a document or another schema names it.
/// </summary>
/// <param name="Uri">
/// The absolute schema URI, without a fragment. Relative references, such as a <c>$ref</c>, resolve from it, or from the
/// schema's <c>$id</c>.
/// </param>
public sealed record JsonSchema(Uri Uri)
{
    /// <summary>
    /// The names or glob patterns of the files whose documents the schema checks, such as <c>config.json</c> or
    /// <c>*.app.yaml</c>. A pattern without a <c>/</c> matches in any folder. Empty: the schema only serves documents
    /// and schemas that name it, as the target of a <c>$ref</c>.
    /// </summary>
    public IReadOnlyList<string> FileMatch { get; init; } = [];

    /// <summary>
    /// The schema's text, such as one the app generates. Without it, an <c>avares://</c> URI is read from the app's
    /// resources when the server is created, and a <c>file://</c> URI is read by the server when it needs the schema.
    /// </summary>
    public string? Content { get; init; }
}

/// <summary>The schemas as the bundled servers take them in their initialization options.</summary>
internal static class JsonSchemaRegistrations
{
    private static readonly StandardAssetLoader s_assets = new();

    /// <summary>
    /// Each schema as <c>{ uri, fileMatch, content }</c>, with the text of resources and inline schemas. Files go
    /// without: the server reads them when it needs them, and again after <see cref="LanguageServer.NotifySettingsChanged"/>.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// A URI is relative, has a fragment or comes twice, or a schema without <see cref="JsonSchema.Content"/> has a URI
    /// that is neither <c>avares://</c> nor <c>file://</c>.
    /// </exception>
    /// <exception cref="FileNotFoundException">An <c>avares://</c> schema is no resource of the app.</exception>
    public static JsonArray Of(IEnumerable<JsonSchema>? schemas, string parameterName)
    {
        var registrations = new JsonArray();
        var uris = new HashSet<Uri>();
        foreach (JsonSchema schema in schemas ?? [])
        {
            Uri uri = schema.Uri;
            if (!uri.IsAbsoluteUri || uri.Fragment.Length != 0)
                throw new ArgumentException($"A schema's URI is absolute and has no fragment: '{uri}'.", parameterName);
            if (!uris.Add(uri))
                throw new ArgumentException($"The schema '{uri}' comes twice.", parameterName);
            string? content =
                schema.Content
                ?? uri.Scheme switch
                {
                    "avares" => Read(uri),
                    "file" => null,
                    _ => throw new ArgumentException(
                        $"The schema '{uri}' needs its Content: only avares:// and file:// schemas are read by their URI.",
                        parameterName
                    ),
                };
            JsonNode registration = new JsonObject
            {
                ["uri"] = uri.AbsoluteUri,
                ["fileMatch"] = new JsonArray([.. schema.FileMatch.Select(pattern => JsonValue.Create(pattern))]),
            };
            if (content is not null)
                registration["content"] = content;
            registrations.Add(registration);
        }
        return registrations;
    }

    private static string Read(Uri uri)
    {
        using var reader = new StreamReader(s_assets.Open(uri));
        return reader.ReadToEnd();
    }
}
