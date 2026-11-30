using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Filters;
using BenchmarkDotNet.Jobs;

namespace Darp.CodeEditor.Benchmarks;

internal static class BenchmarkConfig
{
    /// <summary>
    /// Version of the baseline packages, packed into the benchmark-baseline source of nuget.config by
    /// benchmarks/compare.sh. When unset, only the working tree is benchmarked.
    /// </summary>
    private const string BaselineVersionVariable = "DARP_CODEEDITOR_BASELINE_VERSION";

    /// <param name="core">Whether the run is the core set's, whose baseline builds from Core/ alone.</param>
    public static IConfig Create(bool core)
    {
        IConfig config = DefaultConfig.Instance.AddExporter(new BudgetExporter());
        string? baselineVersion = Environment.GetEnvironmentVariable(BaselineVersionVariable);
        if (string.IsNullOrEmpty(baselineVersion))
            return config;

        string[] baselineArguments = core
            ? [$"/p:DarpCodeEditorBaselineVersion={baselineVersion}", "/p:DarpCodeEditorBenchmarkSet=Core"]
            : [$"/p:DarpCodeEditorBaselineVersion={baselineVersion}"];
        return config
            .AddDiagnoser(MemoryDiagnoser.Default)
            .AddJob(
                Job.Default.WithLaunchCount(3).WithMsBuildArguments(baselineArguments).WithId("Baseline").AsBaseline()
            )
            .AddJob(Job.Default.WithLaunchCount(3).WithId("Current"))
            .AddColumn(StatisticalTestColumn.CreateDefault())
            .AddExporter(new ComparisonExporter())
            .AddFilter(
                new SimpleFilter(benchmarkCase =>
                    !benchmarkCase.Job.Meta.Baseline
                    || !benchmarkCase.Descriptor.Type.IsDefined(typeof(NotInBaselineAttribute), inherit: false)
                )
            )
            .HideColumns(Column.Arguments)
            .WithOrderer(new PairedJobsOrderer());
    }
}
