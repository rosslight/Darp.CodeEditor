using System.Text.Json.Nodes;
using Darp.CodeEditor.BundledServers;

namespace Darp.CodeEditor.Json;

/// <summary>
/// The JSON language server that ships with the app: VS Code's JSON language service, with completion, hover and
/// diagnostics from the app's JSON schemas.
/// </summary>
/// <remarks>
/// <para>
/// The server runs in a process of its own on the QuickJS host in <c>helpers/quickjs/</c>, from its bundle in
/// <c>helpers/json-server/</c>, so the app's users need nothing installed. It is a <see cref="LanguageServer"/> like any
/// other: it starts with its first document, restarts after a crash, and stops when the app disposes it.
/// </para>
/// <para>
/// In documents of <see cref="CodeLanguage.Json"/>, comments and trailing commas are errors. In documents of
/// <see cref="CodeLanguage.Jsonc"/>, JSON with comments, comments are allowed and trailing commas are warnings, as in VS
/// Code. A schema can allow both with <c>allowComments</c> and <c>allowTrailingCommas</c>.
/// </para>
/// <para>
/// A document is checked against the schemas whose <see cref="JsonSchema.FileMatch"/> matches its path, and against
/// the schema its <c>$schema</c> property names. The server reads <c>file://</c> schemas when it needs them; after the
/// app changed one, <see cref="LanguageServer.NotifySettingsChanged"/> has it read them again and check the documents
/// again. Schemas on the web or on a network share don't load: register them with their
/// <see cref="JsonSchema.Content"/>.
/// </para>
/// </remarks>
public static class JsonLanguageServer
{
    /// <summary>Creates the server. Its process starts with its first document, or with <see cref="LanguageServer.StartAsync"/>.</summary>
    /// <param name="schemas">The app's schemas, including those that are only the targets of a <c>$ref</c>.</param>
    /// <param name="standardError">Receives what the server writes to standard error, as <see cref="LanguageServerOptions.StandardError"/>.</param>
    /// <returns>The server, which the caller owns and disposes.</returns>
    /// <exception cref="ArgumentException">
    /// A schema's URI is relative, has a fragment or comes twice, or a schema without its content is neither an
    /// <c>avares://</c> nor a <c>file://</c> URI.
    /// </exception>
    /// <exception cref="FileNotFoundException">An <c>avares://</c> schema is no resource of the app.</exception>
    public static LanguageServer Create(
        IEnumerable<JsonSchema>? schemas = null,
        Action<string>? standardError = null
    ) =>
        new(
            BundledServer.Options("json-server") with
            {
                InitializationOptions = new JsonObject
                {
                    ["schemas"] = JsonSchemaRegistrations.Of(schemas, nameof(schemas)),
                },
                StandardError = standardError,
            }
        );
}
