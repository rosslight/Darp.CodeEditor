namespace Darp.CodeEditor.Benchmarks;

/// <summary>
/// Marks a case that measures one of the latency budgets of design/design.md, section 1.2. The report shows what the
/// current version takes against the budget.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class BudgetAttribute(LatencyBudget budget) : Attribute
{
    public LatencyBudget Budget => budget;
}

/// <summary>The latency budgets of design/design.md, section 1.2.</summary>
internal enum LatencyBudget
{
    /// <summary>Highlighted text within 100 ms of creating an editor.</summary>
    HighlightedText,

    /// <summary>No language work on the UI thread over 16 ms.</summary>
    UiThread,

    /// <summary>C# ready within 1.5 s of a cold start.</summary>
    CSharpReady,

    /// <summary>Completion within 50 ms (p95) once warm, on scripts of 5,000 lines.</summary>
    Completion,
}
