using System.Reflection;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using Darp.CodeEditor.Benchmarks;

// A core run builds the target branch's version from Core/ alone, without a core case declared elsewhere.
MethodInfo? misplaced = typeof(Program)
    .Assembly.GetTypes()
    .SelectMany(type => type.GetMethods())
    .FirstOrDefault(method => method.GetCustomAttribute<CoreAttribute>() is { IsInCoreFolder: false });
if (misplaced is not null)
{
    Console.Error.WriteLine($"{misplaced.DeclaringType?.Name}.{misplaced.Name} is a core benchmark outside Core/.");
    return 1;
}

// --core: the core set, which every pull request compares with its target branch. --smoke: every benchmark once.
bool core = args.Contains("--core");
string[] switcherArgs = core
    ? [.. args.Where(arg => arg != "--core"), "--anyCategories", CoreAttribute.Category]
    : args;
Summary[] summaries = args.Contains("--smoke")
    ? Smoke.Run()
    : [.. BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(switcherArgs, BenchmarkConfig.Create(core))];

// Fails loudly: a benchmark that throws, or a run that measured nothing, makes the exit code 1. Only a baseline may
// fail: the target branch may lack what the benchmarks use, and the comparison says so. Listing the benchmarks
// measures nothing on purpose.
bool listed = args.Contains("--list");
bool failed =
    (summaries.Length == 0 && !listed)
    || summaries.Any(s =>
        s.HasCriticalValidationErrors
        || s.Reports.Length == 0
        || s.Reports.Any(r => !r.Success && !r.BenchmarkCase.Job.Meta.Baseline)
    );
if (failed)
    Console.Error.WriteLine("Benchmarks failed.");
return failed ? 1 : 0;
