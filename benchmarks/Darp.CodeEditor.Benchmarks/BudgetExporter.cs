using System.Reflection;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Helpers;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;

namespace Darp.CodeEditor.Benchmarks;

/// <summary>
/// Shows what the current version takes against the latency budgets of design/design.md, section 1.2, and how long a
/// core run took against the core set's soft budget. Meant to be read in a pull request, beside the comparison.
/// </summary>
internal sealed class BudgetExporter : ExporterBase
{
    protected override string FileExtension => "md";
    protected override string FileNameSuffix => "-budgets";

    public override async ValueTask ExportAsync(
        Summary summary,
        CancelableStreamWriter writer,
        CancellationToken cancellationToken
    )
    {
        BenchmarkCase[] budgeted =
        [
            .. summary
                .BenchmarksCases.Where(benchmarkCase =>
                    !summary.IsBaseline(benchmarkCase) && BudgetOf(benchmarkCase) is not null
                )
                .OrderBy(benchmarkCase => BudgetOf(benchmarkCase))
                .ThenBy(benchmarkCase => benchmarkCase.DisplayInfo, StringComparer.Ordinal),
        ];
        if (budgeted.Length > 0)
        {
            await writer.WriteLineAsync(
                "Latency budgets (design/design.md, section 1.2) against this version: the mean, or the 95th percentile where the budget names it.",
                cancellationToken
            );
            await writer.WriteLineAsync(cancellationToken);
            await writer.WriteLineAsync("| Budget | Benchmark | Measured | Target | Verdict |", cancellationToken);
            await writer.WriteLineAsync("| --- | --- | ---: | ---: | --- |", cancellationToken);
            foreach (BenchmarkCase benchmarkCase in budgeted)
                await writer.WriteLineAsync(Row(summary, benchmarkCase), cancellationToken);
            await writer.WriteLineAsync(cancellationToken);
        }

        // The core set's time, which a run of other cases doesn't tell.
        if (
            summary.BenchmarksCases.Length > 0
            && summary.BenchmarksCases.All(benchmarkCase =>
                benchmarkCase.Descriptor.HasCategory(CoreAttribute.Category)
            )
        )
        {
            TimeSpan time = summary.TotalTime;
            string verdict = time <= CoreAttribute.TimeBudget ? "within" : "over";
            await writer.WriteLineAsync(
                $"Benchmark execution took {Format(time)}, {verdict} the core set's soft budget of {Format(CoreAttribute.TimeBudget)} (benchmarks/README.md).",
                cancellationToken
            );
        }
    }

    private static string Row(Summary summary, BenchmarkCase benchmarkCase)
    {
        Budget budget = Budget.Of(BudgetOf(benchmarkCase)!.Value);
        string name = $"{benchmarkCase.Descriptor.Type.Name}.{benchmarkCase.Descriptor.WorkloadMethod.Name}";
        if (benchmarkCase.HasParameters)
            name += $" {benchmarkCase.Parameters.DisplayInfo}";
        if (summary[benchmarkCase]?.ResultStatistics is not { } statistics)
            return $"| {budget.Name} | {name} | – | {budget.Target} | not measured |";
        double nanoseconds = budget.IsP95 ? statistics.Percentiles.P95 : statistics.Mean;
        string measured = ComparisonExporter.FormatTime(nanoseconds) + (budget.IsP95 ? " (p95)" : " (mean)");
        string verdict = nanoseconds <= budget.Limit.TotalNanoseconds ? "🟢 within" : "🔴 over";
        return $"| {budget.Name} | {name} | {measured} | {budget.Target} | {verdict} |";
    }

    private static LatencyBudget? BudgetOf(BenchmarkCase benchmarkCase) =>
        benchmarkCase.Descriptor.WorkloadMethod.GetCustomAttribute<BudgetAttribute>()?.Budget;

    private static string Format(TimeSpan time) =>
        (time.TotalMinutes >= 1, time.Seconds) switch
        {
            (false, var seconds) => $"{seconds} s",
            (true, 0) => $"{(int)time.TotalMinutes} min",
            (true, var seconds) => $"{(int)time.TotalMinutes} min {seconds} s",
        };

    /// <summary>A budget's name and target as design/design.md words them, and its limit.</summary>
    private sealed record Budget(string Name, string Target, TimeSpan Limit, bool IsP95)
    {
        public static Budget Of(LatencyBudget budget) =>
            budget switch
            {
                LatencyBudget.HighlightedText => new(
                    "Highlighted text",
                    "100 ms",
                    TimeSpan.FromMilliseconds(100),
                    false
                ),
                LatencyBudget.UiThread => new("UI thread", "16 ms", TimeSpan.FromMilliseconds(16), false),
                LatencyBudget.CSharpReady => new("C# ready", "1.5 s", TimeSpan.FromSeconds(1.5), false),
                LatencyBudget.Completion => new("Completion", "50 ms (p95)", TimeSpan.FromMilliseconds(50), true),
                _ => throw new ArgumentOutOfRangeException(nameof(budget)),
            };
    }
}
