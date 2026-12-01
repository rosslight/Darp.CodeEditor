using Darp.CodeEditor.LanguageClient;
using Darp.CodeEditor.Lsp;

namespace Darp.CodeEditor.BundledServers.Tests;

/// <summary>What an editor asks a document's server, as the tests ask it.</summary>
internal static class Editor
{
    /// <summary>A text with the caret at its <c>|</c>.</summary>
    public static (string Text, int Caret) Parse(string marked)
    {
        int caret = marked.IndexOf('|');
        return caret < 0 ? (marked, marked.Length) : (marked.Remove(caret, 1), caret);
    }

    /// <summary>
    /// The items at <paramref name="caret"/>, asked for by the user once the document is open in the server; none when
    /// the server has no list there.
    /// </summary>
    public static async Task<IReadOnlyList<CompletionItem>> CompleteAsync(CodeDocument document, int caret)
    {
        await Wait.UntilAsync(() => document.Features is not null);
        CompletionList? list = await Wait.ForAsync(
            document.CompletionAsync(
                new TextRange(caret, 0),
                new CompletionTrigger(CompletionTriggerKind.Invoked),
                TestContext.Current.CancellationToken
            )
        );
        return list?.Items ?? [];
    }

    /// <summary>The labels of the list at <paramref name="caret"/>.</summary>
    public static async Task<string[]> LabelsAsync(CodeDocument document, int caret) =>
        [.. (await CompleteAsync(document, caret)).Select(item => item.Label)];

    /// <summary>The hover's text at <paramref name="offset"/>; empty for none.</summary>
    public static async Task<string> HoverAsync(CodeDocument document, int offset)
    {
        await Wait.UntilAsync(() => document.Features is not null);
        TextSnapshot snapshot = document.CurrentSnapshot;
        HoverInfo? hover = await Wait.ForAsync(
            document.HoverAsync(snapshot, snapshot.GetPosition(offset), TestContext.Current.CancellationToken)
        );
        return hover is null ? "" : string.Join("\n", hover.Contents.Select(part => part.Text));
    }

    /// <summary>The diagnostics of the current text, once they satisfy <paramref name="condition"/>.</summary>
    public static async Task<IReadOnlyList<Diagnostic>> DiagnosticsAsync(
        CodeDocument document,
        Func<IReadOnlyList<Diagnostic>, bool> condition
    )
    {
        await Wait.UntilAsync(() =>
            document.Diagnostics is var diagnostics
            && diagnostics.All(d => d.Snapshot == document.CurrentSnapshot)
            && condition(diagnostics)
        );
        return document.Diagnostics;
    }
}

internal static class Wait
{
    /// <summary>Polls <paramref name="condition"/> until it holds, for 30 seconds at most.</summary>
    public static async Task UntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (!condition())
            await Task.Delay(10, timeout.Token);
    }

    /// <summary>
    /// Waits for <paramref name="task"/> for 30 seconds at most: a cap, not a latency, so that a task that never ends
    /// fails the test instead of hanging it.
    /// </summary>
    public static Task<T> ForAsync<T>(Task<T> task) =>
        task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
}
