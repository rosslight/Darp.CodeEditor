using Darp.CodeEditor.Json;
using Darp.CodeEditor.Yaml;

namespace Darp.CodeEditor.BundledServers.Tests;

/// <summary>
/// A $ref resolves as a URI reference, as RFC 3986 has it, against the URI of its schema or against the schema's $id:
/// in the documents of each server, a port that the referenced schema makes an integer is wrong as text.
/// </summary>
public sealed class SchemaReferenceTests : IDisposable
{
    private const string Integer = """{ "type": "integer" }""";

    /// <summary>The folder of the documents' paths, which also holds the schema files that tests write.</summary>
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("schema-references-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Theory]
    [InlineData("json")]
    [InlineData("yaml")]
    public async Task Keeps_the_query_of_a_reference(string language)
    {
        await using LanguageServer server = Create(
            language,
            Schema("https://example.com/schemas/service.json", Service("port.json?v=2"), "service." + language),
            Schema("https://example.com/schemas/port.json?v=2", Integer)
        );
        using CodeDocument document = Open(server, language);

        await Editor.DiagnosticsAsync(document, d => d.Any(IsIntegerExpected));
    }

    [Theory]
    [InlineData("json")]
    [InlineData("yaml")]
    public async Task Resolves_against_a_relative_id(string language)
    {
        await using LanguageServer server = Create(
            language,
            Schema(
                "https://example.com/registered/service.json",
                Service("port.json", "v2/service.json"),
                "service." + language
            ),
            Schema("https://example.com/registered/v2/port.json", Integer),
            Schema("https://example.com/registered/port.json", """{ "type": "string" }""")
        );
        using CodeDocument document = Open(server, language);

        await Editor.DiagnosticsAsync(document, d => d.Any(IsIntegerExpected));
    }

    /// <summary>A schema file read again after a change loses the base of the $id it no longer has.</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("yaml")]
    public async Task Forgets_an_id_that_a_schema_file_no_longer_has(string language)
    {
        string file = Path.Combine(_folder.FullName, "service.schema.json");
        File.WriteAllText(file, Service("port.json", "https://example.com/v2/service.json"));
        await using LanguageServer server = Create(
            language,
            new JsonSchema(new Uri(file)) { FileMatch = ["service." + language] },
            Schema("https://example.com/v2/port.json", Integer)
        );
        using CodeDocument document = Open(server, language);
        await Editor.DiagnosticsAsync(document, d => d.Any(IsIntegerExpected));

        File.WriteAllText(file, Service("port.json"));
        server.NotifySettingsChanged();

        await Editor.DiagnosticsAsync(document, d => d.Count > 0 && !d.Any(IsIntegerExpected));
    }

    private static LanguageServer Create(string language, params JsonSchema[] schemas) =>
        language switch
        {
            "json" => JsonLanguageServer.Create(schemas),
            "yaml" => YamlLanguageServer.Create(schemas),
            _ => throw new ArgumentOutOfRangeException(nameof(language)),
        };

    private CodeDocument Open(LanguageServer server, string language) =>
        language switch
        {
            "json" => server.CreateDocument(
                CodeLanguage.Json,
                """{ "port": "80" }""",
                Path.Combine(_folder.FullName, "service.json")
            ),
            "yaml" => server.CreateDocument(
                CodeLanguage.Yaml,
                "port: \"80\"\n",
                Path.Combine(_folder.FullName, "service.yaml")
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(language)),
        };

    private static JsonSchema Schema(string uri, string content, params string[] fileMatch) =>
        new(new Uri(uri)) { Content = content, FileMatch = fileMatch };

    /// <summary>A schema whose port is what <paramref name="reference"/> names, with <paramref name="id"/> if any.</summary>
    private static string Service(string reference, string? id = null) =>
        $$"""{ {{(id is null ? "" : $"\"$id\": \"{id}\", ")}}"properties": { "port": { "$ref": "{{reference}}" } } }""";

    private static bool IsIntegerExpected(Diagnostic diagnostic) => diagnostic.Message.Contains("Expected \"integer\"");
}
