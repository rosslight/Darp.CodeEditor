using System.Text;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using Darp.CodeEditor.LanguageClient;
using Darp.CodeEditor.Lsp;

namespace Darp.CodeEditor.Benchmarks;

/// <summary>A script of ordinary code, with lines that the benchmarks work on in its middle.</summary>
internal static class ScriptText
{
    private const string EditedLine = "int edited = 0;";
    public const string MemberLine = "var probe = Greeting.Length;";

    public static int EditedDigitIn(string text) =>
        text.IndexOf(EditedLine, StringComparison.Ordinal) + EditedLine.Length - 2;

    public static void EditDigit(CodeDocument document, int digit, int edit) =>
        document.Replace(
            new TextRange(digit, 1),
            (edit % 10).ToString(System.Globalization.CultureInfo.InvariantCulture)
        );

    /// <summary>A text of <paramref name="lines"/> lines, with one error, so that every version has diagnostics.</summary>
    public static string OfLines(int lines)
    {
        var text = new StringBuilder();
        const int LinesPerFunction = 10;
        for (int function = 0; function < lines / LinesPerFunction; function++)
        {
            if (function == lines / LinesPerFunction / 2)
                text.Append(EditedLine).Append('\n').Append(MemberLine).Append('\n');
            text.Append($"int Compute{function}(int value)\n{{\n")
                .Append("    var text = Greeting + value;\n")
                .Append("    var numbers = Enumerable.Range(0, value).Where(n => n % 2 == 0).ToList();\n")
                .Append("    int sum = Add(numbers.Count, text.Length);\n")
                .Append("    foreach (int number in numbers)\n")
                .Append("        sum = Add(sum, number);\n")
                .Append("    return sum;\n}\n\n");
        }
        return text.Append("undefinedName;\n").ToString();
    }

    /// <summary>Editors ask only once the document is open in the server's process.</summary>
    public static void WaitUntilOpen(CodeDocument document)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (document.Features is null)
        {
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start) > TimeSpan.FromSeconds(60))
                throw new InvalidOperationException("The document did not open in the server.");
            Thread.Sleep(1);
        }
    }

    /// <summary>Asks for completion at the end of <paramref name="word"/> and returns how many items came.</summary>
    public static int Complete(CodeDocument document, TextRange word) =>
        (
            document
                .CompletionAsync(
                    document.CurrentSnapshot,
                    word,
                    new CompletionTrigger(CompletionTriggerKind.Invoked),
                    CancellationToken.None
                )
                .GetAwaiter()
                .GetResult()
            ?? throw new InvalidOperationException("No completion list.")
        )
            .Items
            .Count;
}

/// <summary>Adds the 95th percentile, which the completion budget is about.</summary>
[AttributeUsage(AttributeTargets.Class)]
internal sealed class P95ColumnAttribute() : ColumnConfigBaseAttribute(StatisticColumn.P95);
