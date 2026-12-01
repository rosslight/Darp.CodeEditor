using System.ComponentModel;
using BenchmarkDotNet.Attributes;
using Darp.CodeEditor.Benchmarks.ScriptApi;
using Darp.CodeEditor.CSharpScript;
using Darp.CodeEditor.LanguageClient;
using Darp.CodeEditor.Lsp;

namespace Darp.CodeEditor.Benchmarks;

/// <summary>
/// The real C# script server on a script of 5,000 lines, warm, through the client's path: its process, the protocol and
/// reading the answer. Each iteration follows an edit, so Roslyn works on a new version of the script while its
/// diagnostics run, as when a user types. Completion's budget is 50 ms at the 95th percentile (design, section 1.2).
/// </summary>
[InvocationCount(1)]
[WarmupCount(40)]
[IterationCount(30)]
[P95Column]
public class CSharpScriptBenchmarks
{
    private readonly ManualResetEventSlim _diagnosticsChanged = new();
    private CSharpScriptServer? _server;
    private CSharpScriptDocument<ScriptGlobals>? _document;
    private int _editedDigit;
    private int _memberCaret;
    private int _wordCaret;
    private int _firstVisibleLine;
    private int _edits;

    private CSharpScriptDocument<ScriptGlobals> Document =>
        _document ?? throw new InvalidOperationException("Not set up.");

    [GlobalSetup]
    public void SetUp()
    {
        string text = ScriptText.OfLines(5000);
        _server = new CSharpScriptServer();
        _document = _server.CreateDocument(new CSharpScriptEnvironment<ScriptGlobals>(), text);
        ScriptText.WaitUntilOpen(_document);
        _editedDigit = ScriptText.EditedDigitIn(text);
        _memberCaret =
            text.IndexOf(ScriptText.MemberLine, StringComparison.Ordinal)
            + ScriptText.MemberLine.Length
            - "Length;".Length;
        _wordCaret = text.IndexOf(ScriptText.MemberLine, StringComparison.Ordinal) + "var probe = ".Length;
        _firstVisibleLine = Document.CurrentSnapshot.GetPosition(_memberCaret).Line - 20;
        _document.PropertyChanged += OnDocumentChanged;
    }

    [IterationSetup(
        Targets = [
            nameof(CompletionOfAMemberList),
            nameof(CompletionWithoutAReceiver),
            nameof(CompletionOfATypedName),
            nameof(ColorsOfTheVisibleLines),
        ]
    )]
    public void Edit() => ScriptText.EditDigit(Document, _editedDigit, ++_edits);

    [Benchmark]
    [Budget(LatencyBudget.Completion)]
    public int CompletionOfAMemberList()
    {
        int items = Complete(new TextRange(_memberCaret, 0));
        return items is >= 100 and < 500
            ? items
            : throw new InvalidOperationException($"The member list has {items} items.");
    }

    [Benchmark]
    [Budget(LatencyBudget.Completion)]
    public int CompletionWithoutAReceiver()
    {
        int items = Complete(new TextRange(_wordCaret, 0));
        return items >= 500 ? items : throw new InvalidOperationException($"The list has {items} items.");
    }

    /// <summary>
    /// As typing the first letters of a name asks, with the best of the types and extension methods from namespaces
    /// that the script does not import that match them.
    /// </summary>
    [Benchmark]
    [Budget(LatencyBudget.Completion)]
    public int CompletionOfATypedName()
    {
        int items = Complete(new TextRange(_wordCaret, 2));
        return items >= 500 ? items : throw new InvalidOperationException($"The list has {items} items.");
    }

    [Benchmark]
    public void KeystrokeUntilDiagnostics()
    {
        Edit();
        TextSnapshot snapshot = Document.CurrentSnapshot;
        while (Document.Diagnostics is not [{ } first, ..] || first.Snapshot != snapshot)
        {
            if (!_diagnosticsChanged.Wait(TimeSpan.FromSeconds(30)))
                throw new InvalidOperationException("The diagnostics did not arrive.");
            _diagnosticsChanged.Reset();
        }
    }

    [Benchmark]
    public int ColorsOfTheVisibleLines()
    {
        SemanticTokenLines tokens =
            Document
                .SemanticTokensAsync(
                    new TextPosition(_firstVisibleLine, 1),
                    new TextPosition(_firstVisibleLine + 40, 1),
                    5000,
                    CancellationToken.None
                )
                .GetAwaiter()
                .GetResult()
            ?? throw new InvalidOperationException("No tokens.");
        int count = tokens.Lines.Sum(line => line.Length);
        return count > 0 ? count : throw new InvalidOperationException("The visible lines have no tokens.");
    }

    [GlobalCleanup]
    public void Close()
    {
        _document?.Dispose();
        _server?.Dispose();
    }

    private int Complete(TextRange word) => ScriptText.Complete(Document, word);

    private void OnDocumentChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CodeDocument.Diagnostics))
            _diagnosticsChanged.Set();
    }
}
