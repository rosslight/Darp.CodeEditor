namespace Darp.CodeEditor.Benchmarks;

/// <summary>The tests' fake language server, which the benchmarks of language features start with the dotnet host.</summary>
internal static class FakeLanguageServer
{
    /// <summary>
    /// Its entry assembly. A baseline build keeps it in a folder of its own, with this working tree's LSP assembly, so
    /// that the benchmarks' folder keeps the one of the target branch's package.
    /// </summary>
    public static string Path { get; } =
#if BENCHMARK_BASELINE
        System.IO.Path.Combine(AppContext.BaseDirectory, "fake-server", "Darp.CodeEditor.Tests.FakeServer.dll");
#else
        System.IO.Path.Combine(AppContext.BaseDirectory, "Darp.CodeEditor.Tests.FakeServer.dll");
#endif
}
