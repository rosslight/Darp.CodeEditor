using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;

namespace Darp.CodeEditor.Benchmarks;

/// <summary>
/// Every benchmark once, to prove that it still runs: one process, one call, without warmup, pilot or overhead runs.
/// Attributes of a class or method, such as [WarmupCount] or [ColdStart], change the jobs after a config's own, so the
/// job of each case is changed here instead.
/// </summary>
internal static class Smoke
{
    public static Summary[] Run()
    {
        IConfig config = DefaultConfig
            .Instance.AddJob(BenchmarkConfig.DefaultJob)
            .WithOptions(ConfigOptions.JoinSummary);
        BenchmarkRunInfo[] runs =
        [
            .. typeof(Smoke)
                .Assembly.GetTypes()
                .Where(type =>
                    type.GetMethods().Any(method => method.IsDefined(typeof(BenchmarkAttribute), inherit: false))
                )
                .Select(type => BenchmarkConverter.TypeToBenchmarks(type, config))
                .Select(run => run.WithBenchmarks([.. run.BenchmarksCases.Select(Once)])),
        ];
        return BenchmarkRunner.Run(runs);
    }

    private static BenchmarkCase Once(BenchmarkCase benchmarkCase)
    {
        Job job = benchmarkCase.Job.UnfreezeCopy();
        job.Run.RunStrategy = RunStrategy.ColdStart;
        job.Run.LaunchCount = 1;
        job.Run.WarmupCount = 0;
        job.Run.IterationCount = 1;
        job.Run.InvocationCount = 1;
        job.Run.UnrollFactor = 1;
        return BenchmarkCase.Create(
            benchmarkCase.Descriptor,
            job.Freeze(),
            benchmarkCase.Parameters,
            benchmarkCase.Config
        );
    }
}
