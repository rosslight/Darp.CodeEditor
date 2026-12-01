// Left out of the baseline's build while the target branch has no bundled servers: see NotInBaselineAttribute.
#if !BENCHMARK_BASELINE
using System.ComponentModel;
using System.Text;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using Darp.CodeEditor.BundledServers;
using Darp.CodeEditor.Json;
using Darp.CodeEditor.LanguageClient;
using Darp.CodeEditor.Lsp;
using Darp.CodeEditor.Yaml;

namespace Darp.CodeEditor.Benchmarks;

/// <summary>
/// The language servers that ship as JavaScript bundles, on the QuickJS host, through the client's path: their process,
/// the protocol and reading the answer. Each works on a document of 5,000 lines that its schema or language checks,
/// warm, and starts a new process for a small one. The diagnostics after a keystroke include the server's wait of 300 ms
/// for more keystrokes, as in VS Code.
/// </summary>
[NotInBaseline]
[InvocationCount(1)]
[WarmupCount(5)]
[IterationCount(20)]
[P95Column]
[ServerSizeColumns]
public class BundledServerBenchmarks
{
    private readonly ManualResetEventSlim _diagnosticsChanged = new();
    private ServerScenario? _scenario;
    private LanguageServer? _server;
    private CodeDocument? _document;
    private LanguageServer? _newServer;
    private CodeDocument? _newDocument;
    private bool _edited;

    [Params("json", "yaml")]
    public string Server { get; set; } = "";

    private ServerScenario Scenario => _scenario ?? throw new InvalidOperationException("Not set up.");

    private CodeDocument Document => _document ?? throw new InvalidOperationException("Not set up.");

    [GlobalSetup]
    public void SetUp()
    {
        _scenario = ServerScenario.Of(Server);
        _server = Scenario.CreateServer();
        _document = Scenario.Open(_server, Scenario.Text(5000));
        _document.PropertyChanged += OnDocumentChanged;
        WaitForDiagnostics();
    }

    /// <summary>A new process, until it completes in a small document: what the first completion of a session waits for.</summary>
    [Benchmark]
    [BenchmarkCategory("CI")]
    public int NewServerUntilTheFirstCompletion()
    {
        _newServer = Scenario.CreateServer();
        _newDocument = Scenario.Open(_newServer, Scenario.Text(0));
        return Scenario.Complete(_newDocument);
    }

    /// <summary>Ends the new process outside the measurement: killing a process tree scans every process.</summary>
    [IterationCleanup(Target = nameof(NewServerUntilTheFirstCompletion))]
    public void EndNewServer()
    {
        _newDocument?.Dispose();
        _newServer?.Dispose();
    }

    [Benchmark]
    [BenchmarkCategory("CI")]
    public int Completion() => Scenario.Complete(Document);

    [Benchmark]
    public int Hover()
    {
        TextSnapshot snapshot = Document.CurrentSnapshot;
        HoverInfo hover =
            Document
                .HoverAsync(snapshot, snapshot.GetPosition(Scenario.HoverOffset), CancellationToken.None)
                .GetAwaiter()
                .GetResult()
            ?? throw new InvalidOperationException("No hover.");
        return hover.Contents.Count;
    }

    [Benchmark]
    public void KeystrokeUntilDiagnostics()
    {
        (string from, string to) = _edited
            ? (Scenario.EditTo, Scenario.EditFrom)
            : (Scenario.EditFrom, Scenario.EditTo);
        Document.Replace(new TextRange(Scenario.EditOffset, from.Length), to);
        _edited = !_edited;
        WaitForDiagnostics();
    }

    [GlobalCleanup]
    public void Close()
    {
        _document?.Dispose();
        _server?.Dispose();
    }

    /// <summary>Waits until the diagnostics are those of the current text; every version of the text has some.</summary>
    private void WaitForDiagnostics()
    {
        TextSnapshot snapshot = Document.CurrentSnapshot;
        while (Document.Diagnostics is not [{ } first, ..] || first.Snapshot != snapshot)
        {
            if (!_diagnosticsChanged.Wait(TimeSpan.FromSeconds(30)))
                throw new InvalidOperationException("The diagnostics did not arrive.");
            _diagnosticsChanged.Reset();
        }
    }

    private void OnDocumentChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CodeDocument.Diagnostics))
            _diagnosticsChanged.Set();
    }
}

/// <summary>
/// A server and its documents: a header with an error that the keystroke keeps, lines of items, and a footer.
/// Completion asks where a value of the header goes, and hover asks on a key with a description.
/// </summary>
internal sealed record ServerScenario(
    string Bundle,
    Func<LanguageServer> CreateServer,
    CodeLanguage Language,
    string FileName,
    string Header,
    Func<int, string> Item,
    string Footer,
    string CompletionAfter,
    string ExpectedLabel,
    string HoverOn,
    string EditFrom,
    string EditTo
)
{
    public int CompletionOffset => Header.IndexOf(CompletionAfter, StringComparison.Ordinal) + CompletionAfter.Length;

    public int HoverOffset => Header.IndexOf(HoverOn, StringComparison.Ordinal) + 1;

    public int EditOffset => Header.IndexOf(EditFrom, StringComparison.Ordinal);

    public static ServerScenario Of(string server) =>
        server switch
        {
            "json" => new ServerScenario(
                "json-server",
                () =>
                    JsonLanguageServer.Create([
                        new JsonSchema(new Uri("https://example.com/benchmark.schema.json"))
                        {
                            FileMatch = ["benchmark.json"],
                            Content = Schema,
                        },
                    ]),
                CodeLanguage.Json,
                "benchmark.json",
                "{\n  \"name\": \"Benchmark\",\n  \"mode\": \"development\",\n  \"port\": \"80\",\n  \"items\": [\n",
                index => $"    {{ \"name\": \"item {index}\", \"value\": {index} }},\n",
                "    { \"name\": \"last\" }\n  ]\n}\n",
                CompletionAfter: "\"mode\": ",
                ExpectedLabel: "\"production\"",
                HoverOn: "\"port\"",
                EditFrom: "80",
                EditTo: "81"
            ),
            "yaml" => new ServerScenario(
                "yaml-server",
                () =>
                    YamlLanguageServer.Create([
                        new JsonSchema(new Uri("https://example.com/benchmark.schema.json"))
                        {
                            FileMatch = ["benchmark.yaml"],
                            Content = Schema,
                        },
                    ]),
                CodeLanguage.Yaml,
                "benchmark.yaml",
                "name: Benchmark\nmode: development\nport: \"80\"\nitems:\n",
                index => $"  - {{ name: item {index}, value: {index} }}\n",
                "",
                CompletionAfter: "mode: ",
                ExpectedLabel: "production",
                HoverOn: "port",
                EditFrom: "80",
                EditTo: "81"
            ),
            _ => throw new ArgumentException($"No scenario for '{server}'.", nameof(server)),
        };

    /// <summary>The document's text with <paramref name="lines"/> lines of items.</summary>
    public string Text(int lines)
    {
        var text = new StringBuilder(Header);
        for (int index = 0; index < lines; index++)
            text.Append(Item(index));
        return text.Append(Footer).ToString();
    }

    public CodeDocument Open(LanguageServer server, string text) =>
        server.CreateDocument(Language, text, Path.Combine(Path.GetTempPath(), "bundled-server-benchmarks", FileName));

    /// <summary>The number of items where the header's value goes, once the document is open in the server.</summary>
    public int Complete(CodeDocument document)
    {
        if (!SpinWait.SpinUntil(() => document.Features is not null, TimeSpan.FromSeconds(30)))
            throw new InvalidOperationException("The document did not open in the server.");
        CompletionList list =
            document
                .CompletionAsync(
                    new TextRange(CompletionOffset, 0),
                    new CompletionTrigger(CompletionTriggerKind.Invoked),
                    CancellationToken.None
                )
                .GetAwaiter()
                .GetResult()
            ?? throw new InvalidOperationException("No completion.");
        return list.Items.Any(item => item.Label == ExpectedLabel)
            ? list.Items.Count
            : throw new InvalidOperationException($"The list lacks {ExpectedLabel}.");
    }

    private const string Schema = """
        {
          "type": "object",
          "required": ["name"],
          "properties": {
            "name": { "type": "string" },
            "mode": { "enum": ["development", "production"] },
            "port": { "type": "integer", "description": "The listening port." },
            "items": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": { "name": { "type": "string" }, "value": { "type": "integer" } }
              }
            }
          }
        }
        """;
}

/// <summary>Adds the size of each benchmark's bundle, and of the QuickJS host that runs it, to the summary.</summary>
internal sealed class ServerSizeColumnsAttribute()
    : ColumnConfigBaseAttribute(new ServerSizeColumn("Bundle"), new ServerSizeColumn("Host"));

internal sealed class ServerSizeColumn(string what) : IColumn
{
    public string Id => $"{nameof(ServerSizeColumn)}.{what}";

    public string ColumnName => $"{what} size";

    public bool AlwaysShow => true;

    public ColumnCategory Category => ColumnCategory.Custom;

    public int PriorityInCategory => 0;

    public bool IsNumeric => true;

    public UnitType UnitType => UnitType.Size;

    public string Legend =>
        what == "Bundle"
            ? "The size of the server's bundle, server.js"
            : "The size of the QuickJS host for this machine";

    public string GetValue(Summary summary, BenchmarkCase benchmarkCase) =>
        GetValue(summary, benchmarkCase, SummaryStyle.Default);

    public string GetValue(Summary summary, BenchmarkCase benchmarkCase, SummaryStyle style)
    {
        string path =
            what == "Bundle"
                ? Path.Combine(
                    AppContext.BaseDirectory,
                    "helpers",
                    ServerScenario.Of((string)benchmarkCase.Parameters["Server"]).Bundle,
                    "server.js"
                )
                : BundledServer.HostPath();
        return File.Exists(path) ? $"{new FileInfo(path).Length / 1024.0:N0} KB" : "?";
    }

    public bool IsDefault(Summary summary, BenchmarkCase benchmarkCase) => false;

    public bool IsAvailable(Summary summary) => true;
}
#endif
