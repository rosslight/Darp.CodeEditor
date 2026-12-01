using BenchmarkDotNet.Attributes;
using Darp.CodeEditor.Benchmarks.ScriptApi;
using Darp.CodeEditor.CSharpScript;

namespace Darp.CodeEditor.Benchmarks;

/// <summary>
/// "C# ready" from a cold start, in a new process each time: from creating the server until the first completion answers
/// in a script of 5,000 lines. Its budget is 1.5 s (design, section 1.2).
/// </summary>
[ColdStart]
public class CSharpScriptColdStartBenchmarks
{
    private readonly string _text = ScriptText.OfLines(5000);
    private CSharpScriptServer? _server;
    private CSharpScriptDocument<ScriptGlobals>? _document;

    [Benchmark]
    [Core]
    [Budget(LatencyBudget.CSharpReady)]
    public int NewServerUntilTheFirstCompletion()
    {
        var server = new CSharpScriptServer();
        _server = server;
        CSharpScriptDocument<ScriptGlobals> document = server.CreateDocument(
            new CSharpScriptEnvironment<ScriptGlobals>(),
            _text
        );
        _document = document;
        ScriptText.WaitUntilOpen(document);
        int caret =
            _text.IndexOf(ScriptText.MemberLine, StringComparison.Ordinal)
            + ScriptText.MemberLine.Length
            - "Length;".Length;
        int items = ScriptText.Complete(document, new TextRange(caret, 0));
        return items is >= 100 and < 500
            ? items
            : throw new InvalidOperationException($"The member list has {items} items.");
    }

    /// <summary>Ends the server outside the measurement: "C# ready" ends with the first completion.</summary>
    [IterationCleanup]
    public void EndTheServer()
    {
        _document?.Dispose();
        _server?.Dispose();
        (_document, _server) = (null, null);
    }
}
