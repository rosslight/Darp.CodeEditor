using Darp.CodeEditor;
using Sample.Shell;

namespace Sample.Samples;

/// <summary>
/// The YAML server checks <c>Pipeline.yaml</c> against a JSON schema: the app's settings for the server map the schema to
/// the document's file name (<see cref="ServerSettings"/>). The schema is a file next to the app, because servers read
/// schemas by their URIs: the server reads it again when the user saves it.
/// </summary>
public sealed class SchemasSample : SampleBase
{
    private readonly AppServer _yaml;
    private readonly SampleDocument _schema;

    public SchemasSample(AppServer yaml, AppServer json)
        : base(
            strings => strings.SampleSchemas,
            strings => strings.SampleSchemasDescription,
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

        string path = ServerSettings.PipelineSchema;
        CodeDocument schema = json.CreateDocument(CodeLanguage.Json, File.ReadAllText(path), path);
        _schema = Add(new SampleDocument(Path.GetFileName(path), "JSON", schema) { Server = json, File = path });
    }

    /// <summary>Writes the schema, then has the YAML server read it again.</summary>
    public override async Task SaveAsync(SampleDocument document)
    {
        TextSnapshot snapshot = _schema.Document.CurrentSnapshot;
        await File.WriteAllTextAsync(ServerSettings.PipelineSchema, snapshot.GetText());
        _schema.Document.MarkUnmodified(snapshot);
        _yaml.Server?.NotifySettingsChanged();
    }
}
