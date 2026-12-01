namespace Darp.CodeEditor.Benchmarks.ScriptApi;

/// <summary>The globals of the benchmarks' scripts.</summary>
public class ScriptGlobals
{
    /// <summary>The greeting that scripts read.</summary>
    public string Greeting => "hello";

    /// <summary>Adds two numbers.</summary>
    /// <param name="left">The first number.</param>
    /// <param name="right">The second number.</param>
    public int Add(int left, int right) => left + right;
}
