using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;

namespace Darp.CodeEditor.Benchmarks;

/// <summary>
/// Puts a case in the core set, which every pull request compares with its target branch (benchmarks/README.md). Its
/// class lives in Core/: a core run builds the target branch's version from that folder and the shared files alone.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class CoreAttribute([CallerFilePath] string file = "") : BenchmarkCategoryAttribute(Category)
{
    public const string Category = "Core";

    /// <summary>
    /// What a core run may take to execute its benchmarks. Soft: the report shows the run against it, and a run over it
    /// is a reason to discuss moving a case out of the core set, not a failure.
    /// </summary>
    public static readonly TimeSpan TimeBudget = TimeSpan.FromMinutes(6);

    /// <summary>Whether the case is declared in a file in Core/.</summary>
    public bool IsInCoreFolder { get; } = Path.GetFileName(Path.GetDirectoryName(file)) == "Core";
}
