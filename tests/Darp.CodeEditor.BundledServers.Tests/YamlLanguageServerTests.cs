using Darp.CodeEditor.LanguageClient;
using Darp.CodeEditor.Yaml;

namespace Darp.CodeEditor.BundledServers.Tests;

public sealed class YamlLanguageServerTests : IDisposable
{
    private const string Schemas = "avares://Darp.CodeEditor.BundledServers.Tests/JsonFixtures/";

    /// <summary>The folder of the documents' paths, which also holds the schema files that tests write.</summary>
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("yaml-server-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Theory]
    [InlineData("project.yaml")]
    [InlineData(".config/app/project.yaml")]
    [InlineData("nested/folders/project.yaml")]
    public async Task Applies_a_schema_to_the_files_its_pattern_matches(string path)
    {
        await using LanguageServer server = CreateServer();
        using CodeDocument matching = Open(server, "name: Sample\n", path);
        using CodeDocument other = Open(server, "name: Sample\n", "other.yaml");

        (await Editor.LabelsAsync(matching, matching.Text.Length)).ShouldContain("port");
        (await Editor.LabelsAsync(other, other.Text.Length)).ShouldNotContain("port");
    }

    [Fact]
    public async Task Completes_enum_values_with_their_descriptions()
    {
        await using LanguageServer server = CreateServer();
        using CodeDocument document = Open(server, "name: Sample\nmode: ");

        IReadOnlyList<CompletionItem> items = await Editor.CompleteAsync(document, document.Text.Length);

        items.ShouldContain(item =>
            item.Label == "development" && item.Documentation!.Value.Text == "Local debugging."
        );
        items.ShouldContain(item => item.Label == "production" && item.Documentation!.Value.Text == "Live traffic.");
    }

    [Fact]
    public async Task Completes_the_values_of_a_schema_that_a_ref_names()
    {
        await using LanguageServer server = CreateServer();
        (string text, int caret) = Editor.Parse("name: Sample\nconnection:\n  protocol: |\n");
        using CodeDocument document = Open(server, text);

        string[] labels = await Editor.LabelsAsync(document, caret);

        labels.ShouldContain("http");
        labels.ShouldContain("https");
    }

    [Fact]
    public async Task Shows_the_description_from_the_schema_on_hover()
    {
        await using LanguageServer server = CreateServer();
        using CodeDocument document = Open(server, "name: Sample\nport: 8080\n");

        (await Editor.HoverAsync(document, "name: Sample\npo".Length)).ShouldContain("The **listening** port.");
    }

    [Fact]
    public async Task Reports_what_breaks_the_schema_until_it_is_fixed()
    {
        await using LanguageServer server = CreateServer();
        using CodeDocument document = Open(server, "port: false\nunexpected: true\n");

        IReadOnlyList<Diagnostic> diagnostics = await Editor.DiagnosticsAsync(document, d => d.Count == 3);

        diagnostics.ShouldContain(d => d.Message.Contains("Incorrect type. Expected \"integer\""));
        diagnostics.ShouldContain(d => d.Message.Contains("Missing property \"name\""));
        diagnostics.ShouldContain(d => d.Message.Contains("Property unexpected is not allowed"));
        document.Text = "name: Sample\nport: 8080\n";
        await Editor.DiagnosticsAsync(document, d => d.Count == 0);
    }

    [Fact]
    public async Task Reports_a_syntax_error_without_a_schema()
    {
        await using LanguageServer server = YamlLanguageServer.Create();
        using CodeDocument document = Open(server, "broken: [one, two");

        (await Editor.DiagnosticsAsync(document, d => d.Count > 0)).ShouldContain(d =>
            d.Severity == DiagnosticSeverity.Error && d.Message.Contains("Flow sequence")
        );
    }

    [Fact]
    public async Task Uses_a_schema_given_as_text()
    {
        await using LanguageServer server = YamlLanguageServer.Create([
            new JsonSchema(new Uri("https://example.com/limits.schema.json"))
            {
                FileMatch = ["*.limits.yaml"],
                Content = """{ "properties": { "maximum": { "type": "number" } } }""",
            },
        ]);
        using CodeDocument document = Open(server, "", "upload.limits.yaml");

        (await Editor.LabelsAsync(document, 0)).ShouldContain("maximum");
    }

    [Fact]
    public async Task Reads_the_schema_file_that_a_comment_names()
    {
        File.WriteAllText(Path.Combine(_folder.FullName, "port.schema.json"), PortSchema("integer"));
        await using LanguageServer server = YamlLanguageServer.Create();
        using CodeDocument document = Open(
            server,
            "# yaml-language-server: $schema=./port.schema.json\nport: \"80\"\n",
            "service.yaml"
        );

        (await Editor.DiagnosticsAsync(document, d => d.Count > 0)).ShouldContain(d =>
            d.Message.Contains("Incorrect type. Expected \"integer\"")
        );
    }

    [Fact]
    public async Task Reads_a_changed_schema_file_again_after_NotifySettingsChanged()
    {
        string schema = Path.Combine(_folder.FullName, "port.schema.json");
        File.WriteAllText(schema, PortSchema("integer"));
        await using LanguageServer server = YamlLanguageServer.Create([
            new JsonSchema(new Uri(schema)) { FileMatch = ["service.yaml"] },
        ]);
        using CodeDocument document = Open(server, "port: \"80\"\n", "service.yaml");
        await Editor.DiagnosticsAsync(document, d => d.Any(d => d.Message.Contains("Expected \"integer\"")));

        File.WriteAllText(schema, PortSchema("string"));
        server.NotifySettingsChanged();

        await Editor.DiagnosticsAsync(document, d => d.Count == 0);
    }

    /// <summary>
    /// A $ref resolves as a URI reference: an absolute one as it is, a relative one against the schema's absolute $id,
    /// which may differ from where the schema came from.
    /// </summary>
    [Theory]
    [InlineData("""{ "properties": { "port": { "$ref": "https://schemas.example.org/root/port.json" } } }""")]
    [InlineData(
        """{ "$id": "https://schemas.example.org/root/service.json", "properties": { "port": { "$ref": "port.json" } } }"""
    )]
    public async Task Resolves_a_reference_as_a_uri(string schema)
    {
        await using LanguageServer server = YamlLanguageServer.Create([
            new JsonSchema(new Uri("https://app.example.com/registered/service.schema.json"))
            {
                FileMatch = ["service.yaml"],
                Content = schema,
            },
            new JsonSchema(new Uri("https://schemas.example.org/root/port.json"))
            {
                Content = """{ "type": "integer" }""",
            },
        ]);
        using CodeDocument document = Open(server, "port: \"80\"\n", "service.yaml");

        (await Editor.DiagnosticsAsync(document, d => d.Count > 0))
            .ShouldHaveSingleItem()
            .Message.ShouldContain("Expected \"integer\"");
    }

    private static LanguageServer CreateServer() =>
        YamlLanguageServer.Create([
            new JsonSchema(new Uri(Schemas + "config.schema.json")) { FileMatch = ["project.yaml"] },
            new JsonSchema(new Uri(Schemas + "connection.schema.json")),
        ]);

    private CodeDocument Open(LanguageServer server, string text, string path = "project.yaml") =>
        server.CreateDocument(CodeLanguage.Yaml, text, Path.Combine(_folder.FullName, path));

    private static string PortSchema(string type) => $$"""{ "properties": { "port": { "type": "{{type}}" } } }""";
}
