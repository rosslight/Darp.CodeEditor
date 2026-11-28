using Darp.CodeEditor;
using Sample.Shell;

namespace Sample.Samples;

/// <summary>
/// The YAML server checks <c>Pipeline.yaml</c> against a JSON schema, which the document names in its first line, relative
/// to its own path. The schema is a file next to the app, because servers read schemas by their URIs: the server reads
/// it again when the user saves it.
/// </summary>
/// <remarks>
/// The YAML server's <c>yaml.schemas</c> setting could map the schema to the document instead, by a glob of its file
/// name; but this version of the server matches no file in a folder whose name starts with a dot, such as
/// <c>~/.cache</c>, while the first line works wherever the app is.
/// </remarks>
public sealed class SchemasSample : SampleBase
{
    /// <summary>The file of the schema, next to the app.</summary>
    private static readonly string s_schemaPath = Path.Combine(
        AppContext.BaseDirectory,
        "Schemas",
        "Pipeline.schema.json"
    );

    private readonly AppServer _yaml;
    private readonly SampleDocument _schema;

    public SchemasSample(AppServer yaml, AppServer json)
        : base(
            "Schemas",
            "The YAML server checks Pipeline.yaml against the JSON schema next to it.",
            "SchemasSample.cs",
            "Schemas.cs.txt",
            SamplePanels.Problems
        )
    {
        _yaml = yaml;
        CodeDocument pipeline = yaml.CreateDocument(
            CodeLanguage.Yaml,
            ReadText("Pipeline.yaml"),
            ExamplePath("Pipeline.yaml")
        );
        Add(new SampleDocument("Pipeline.yaml", "YAML", pipeline) { Server = yaml });

        CodeDocument schema = json.CreateDocument(CodeLanguage.Json, File.ReadAllText(s_schemaPath), s_schemaPath);
        _schema = Add(
            new SampleDocument(Path.GetFileName(s_schemaPath), "JSON", schema) { Server = json, File = s_schemaPath }
        );
    }

    /// <summary>Writes the schema, then has the YAML server read it again.</summary>
    public override async Task SaveAsync(SampleDocument document)
    {
        TextSnapshot snapshot = _schema.Document.CurrentSnapshot;
        await File.WriteAllTextAsync(s_schemaPath, snapshot.GetText());
        _schema.Document.MarkUnmodified(snapshot);
        _yaml.Server?.NotifySettingsChanged();
    }
}
