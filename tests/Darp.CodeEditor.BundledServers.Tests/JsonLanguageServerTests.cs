using Darp.CodeEditor.Json;
using Darp.CodeEditor.LanguageClient;

namespace Darp.CodeEditor.BundledServers.Tests;

public sealed class JsonLanguageServerTests : IDisposable
{
    private static readonly string s_fixtures = Path.Combine(AppContext.BaseDirectory, "JsonFixtures");

    /// <summary>The folder of the documents' paths, which also holds the schema files that tests write.</summary>
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("json-server-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Theory]
    [InlineData("empty.json.txt", new[] { "name", "port" }, new string[0])]
    [InlineData("after-comma.json.txt", new[] { "mode", "port" }, new[] { "name" })]
    [InlineData("relative-reference.json.txt", new[] { "\"http\"", "\"https\"" }, new string[0])]
    [InlineData("one-of.json.txt", new[] { "path", "url" }, new string[0])]
    public async Task Completes_the_properties_and_values_of_the_schema(
        string fixture,
        string[] expected,
        string[] absent
    )
    {
        await using LanguageServer server = CreateServer();
        (string text, int caret) = Editor.Parse(Read(fixture));
        using CodeDocument document = Open(server, text);

        string[] labels = await Editor.LabelsAsync(document, caret);

        foreach (string label in expected)
            labels.ShouldContain(label);
        foreach (string label in absent)
            labels.ShouldNotContain(label);
    }

    [Fact]
    public async Task Completes_enum_values_with_their_descriptions()
    {
        await using LanguageServer server = CreateServer();
        (string text, int caret) = Editor.Parse(Read("enum.json.txt"));
        using CodeDocument document = Open(server, text);

        IReadOnlyList<CompletionItem> items = await Editor.CompleteAsync(document, caret);

        items.ShouldContain(item =>
            item.Label == "\"development\"" && item.Documentation!.Value.Text == "Local debugging."
        );
        items.ShouldContain(item =>
            item.Label == "\"production\"" && item.Documentation!.Value.Text == "Live traffic."
        );
    }

    [Fact]
    public async Task Completes_a_default_snippet_with_its_tab_stop()
    {
        await using LanguageServer server = CreateServer();
        (string text, int caret) = Editor.Parse(Read("snippet.json.txt"));
        using CodeDocument document = Open(server, text);

        CompletionItem snippet = (await Editor.CompleteAsync(document, caret)).Single(i =>
            i.Label == "Standard profile"
        );

        snippet.Snippet.ShouldNotBeNull();
        snippet.Edit.NewText.ShouldContain("${1:default}");
    }

    [Theory]
    [InlineData("hover-description.json.txt", @"Display name\.")]
    [InlineData("hover-markdown.json.txt", "The **listening** port.")]
    public async Task Shows_the_description_from_the_schema_on_hover(string fixture, string description)
    {
        await using LanguageServer server = CreateServer();
        (string text, int caret) = Editor.Parse(Read(fixture));
        using CodeDocument document = Open(server, text);

        (await Editor.HoverAsync(document, caret)).ShouldContain(description);
    }

    [Fact]
    public async Task Reports_what_breaks_the_schema_until_it_is_fixed()
    {
        await using LanguageServer server = CreateServer();
        using CodeDocument document = Open(server, Read("invalid.schema.txt"));

        IReadOnlyList<Diagnostic> diagnostics = await Editor.DiagnosticsAsync(document, d => d.Count == 3);

        diagnostics.ShouldContain(d => d.Message.Contains("Expected \"integer\""));
        diagnostics.ShouldContain(d => d.Message.Contains("Missing property \"name\""));
        diagnostics.ShouldContain(d => d.Message.Contains("Property unexpected is not allowed"));
        document.Text = """{"name": "Sample", "port": 8080}""";
        await Editor.DiagnosticsAsync(document, d => d.Count == 0);
    }

    [Fact]
    public async Task Reports_a_syntax_error()
    {
        await using LanguageServer server = CreateServer();
        using CodeDocument document = Open(server, Read("invalid.syntax.txt"));

        IReadOnlyList<Diagnostic> diagnostics = await Editor.DiagnosticsAsync(document, d => d.Count > 0);

        diagnostics.ShouldContain(d =>
            d.Severity == DiagnosticSeverity.Error && d.Code == "514" && d.Message.Contains("Expected comma")
        );
    }

    [Fact]
    public async Task Allows_comments_and_warns_for_trailing_commas_only_in_json_with_comments()
    {
        await using LanguageServer server = CreateServer();
        string text = Read("comments.jsonc");
        using CodeDocument jsonc = server.CreateDocument(
            CodeLanguage.Jsonc,
            text,
            Path.Combine(_folder.FullName, "a.json")
        );
        // The language decides, not the file's extension.
        using CodeDocument json = Open(server, text, "Config.jsonc");

        Diagnostic warning = (await Editor.DiagnosticsAsync(jsonc, d => d.Count > 0)).ShouldHaveSingleItem();
        warning.Severity.ShouldBe(DiagnosticSeverity.Warning);
        warning.Message.ShouldContain("Trailing comma");
        IReadOnlyList<Diagnostic> errors = await Editor.DiagnosticsAsync(json, d => d.Count >= 2);
        errors.ShouldContain(d => d.Severity == DiagnosticSeverity.Error && d.Message.Contains("Comments"));
        errors.ShouldContain(d => d.Severity == DiagnosticSeverity.Error && d.Message.Contains("Trailing comma"));
    }

    [Theory]
    [InlineData("Config.json")]
    [InlineData(".config/app/Config.json")]
    [InlineData("nested/folders/Config.json")]
    public async Task Applies_a_schema_to_the_files_its_pattern_matches(string path)
    {
        await using LanguageServer server = CreateServer();
        using CodeDocument matching = Open(server, "{}", path);
        using CodeDocument other = Open(server, "{}", "Other.json");

        (await Editor.LabelsAsync(matching, 1)).ShouldContain("port");
        (await Editor.LabelsAsync(other, 1)).ShouldNotContain("port");
    }

    [Fact]
    public async Task Uses_a_schema_given_as_text()
    {
        await using LanguageServer server = JsonLanguageServer.Create([
            new JsonSchema(new Uri("https://example.com/limits.schema.json"))
            {
                FileMatch = ["*.limits.json"],
                Content = """{ "properties": { "maximum": { "type": "number" } } }""",
            },
        ]);
        using CodeDocument document = Open(server, "{}", "upload.limits.json");

        (await Editor.LabelsAsync(document, 1)).ShouldContain("maximum");
    }

    [Fact]
    public async Task Reads_a_schema_file_when_a_document_names_it()
    {
        File.WriteAllText(Path.Combine(_folder.FullName, "port.schema.json"), PortSchema("integer"));
        await using LanguageServer server = JsonLanguageServer.Create();
        using CodeDocument document = Open(server, """{"$schema": "./port.schema.json", "port": "80"}""", "a.json");

        (await Editor.DiagnosticsAsync(document, d => d.Count > 0)).ShouldContain(d =>
            d.Message.Contains("Expected \"integer\"")
        );
    }

    [Fact]
    public async Task Reads_a_changed_schema_file_again_after_NotifySettingsChanged()
    {
        string schema = Path.Combine(_folder.FullName, "port.schema.json");
        File.WriteAllText(schema, PortSchema("integer"));
        await using LanguageServer server = JsonLanguageServer.Create([
            new JsonSchema(new Uri(schema)) { FileMatch = ["service.json"] },
        ]);
        using CodeDocument document = Open(server, """{"port": "80"}""", "service.json");
        await Editor.DiagnosticsAsync(document, d => d.Any(d => d.Message.Contains("Expected \"integer\"")));

        File.WriteAllText(schema, PortSchema("string"));
        server.NotifySettingsChanged();

        await Editor.DiagnosticsAsync(document, d => d.Count == 0);
    }

    [Fact]
    public async Task Warns_that_a_schema_on_the_web_does_not_load()
    {
        await using LanguageServer server = JsonLanguageServer.Create();
        using CodeDocument document = Open(server, """{"$schema": "https://example.com/missing.json"}""", "web.json");

        (await Editor.DiagnosticsAsync(document, d => d.Count > 0)).ShouldContain(d =>
            d.Severity == DiagnosticSeverity.Warning && d.Message.Contains("https://example.com/missing.json")
        );
    }

    /// <summary>A document must not make the server reach a share on the network, on Windows over SMB.</summary>
    [Theory]
    [InlineData("file://server/share/port.schema.json")]
    [InlineData("//server/share/port.schema.json")]
    [InlineData("file:////server/share/port.schema.json")]
    [InlineData("file:///%5C%5Cserver/share/port.schema.json")]
    [InlineData("file:///%5C%5C%3F%5CUNC%5Cserver%5Cshare%5Cport.schema.json")]
    public async Task Warns_that_a_schema_on_a_network_share_does_not_load(string schema)
    {
        await using LanguageServer server = JsonLanguageServer.Create();
        using CodeDocument document = Open(server, $$"""{"$schema": "{{schema}}"}""", "share.json");

        (await Editor.DiagnosticsAsync(document, d => d.Count > 0)).ShouldContain(d =>
            d.Severity == DiagnosticSeverity.Warning && d.Message.Contains("Schemas on a network share don't load")
        );
    }

    /// <summary>A relative $ref resolves against the schema's absolute $id, which may differ from where it came from.</summary>
    [Fact]
    public async Task Resolves_a_reference_against_the_schemas_id()
    {
        await using LanguageServer server = JsonLanguageServer.Create([
            new JsonSchema(new Uri("https://app.example.com/registered/service.schema.json"))
            {
                FileMatch = ["service.json"],
                Content = """
                { "$id": "https://schemas.example.org/root/service.json",
                  "properties": { "port": { "$ref": "port.json" } } }
                """,
            },
            new JsonSchema(new Uri("https://schemas.example.org/root/port.json"))
            {
                Content = """{ "type": "integer" }""",
            },
        ]);
        using CodeDocument document = Open(server, """{"port": "80"}""", "service.json");

        (await Editor.DiagnosticsAsync(document, d => d.Count > 0))
            .ShouldHaveSingleItem()
            .Message.ShouldContain("Expected \"integer\"");
    }

    [Theory]
    [InlineData("schemas/relative.json")]
    [InlineData("avares://Darp.CodeEditor.BundledServers.Tests/JsonFixtures/config.schema.json#/properties")]
    [InlineData("https://example.com/needs-content.json")]
    public void Rejects_a_schema_whose_uri_it_cannot_load(string uri) =>
        Should.Throw<ArgumentException>(() =>
            JsonLanguageServer.Create([new JsonSchema(new Uri(uri, UriKind.RelativeOrAbsolute))])
        );

    [Fact]
    public void Rejects_a_schema_that_comes_twice()
    {
        var schema = new JsonSchema(new Uri("https://example.com/twice.json")) { Content = "{}" };
        Should.Throw<ArgumentException>(() => JsonLanguageServer.Create([schema, schema with { FileMatch = ["a"] }]));
    }

    [Fact]
    public void Throws_for_a_schema_that_is_no_resource_of_the_app() =>
        Should.Throw<FileNotFoundException>(() =>
            JsonLanguageServer.Create([
                new JsonSchema(new Uri("avares://Darp.CodeEditor.BundledServers.Tests/JsonFixtures/missing.json")),
            ])
        );

    private static LanguageServer CreateServer() =>
        JsonLanguageServer.Create([
            new JsonSchema(new Uri("avares://Darp.CodeEditor.BundledServers.Tests/JsonFixtures/config.schema.json"))
            {
                FileMatch = ["Config.json", "Config.jsonc"],
            },
            new JsonSchema(
                new Uri("avares://Darp.CodeEditor.BundledServers.Tests/JsonFixtures/connection.schema.json")
            ),
        ]);

    private CodeDocument Open(LanguageServer server, string text, string path = "Config.json") =>
        server.CreateDocument(CodeLanguage.Json, text, Path.Combine(_folder.FullName, path));

    private static string Read(string fixture) => File.ReadAllText(Path.Combine(s_fixtures, fixture));

    private static string PortSchema(string type) => $$"""{ "properties": { "port": { "type": "{{type}}" } } }""";
}
