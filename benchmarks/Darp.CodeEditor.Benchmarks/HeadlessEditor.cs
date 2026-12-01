using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit.Rendering;
using Darp.CodeEditor.Completion;

namespace Darp.CodeEditor.Benchmarks;

/// <summary>Editors in windows of a headless app that renders with Skia, on the benchmark's thread.</summary>
internal static class HeadlessEditor
{
    /// <summary>
    /// Sets up the app on this thread, which becomes its UI thread: Fluent and the editor's styles, as an app has them.
    /// </summary>
    public static void SetUpApp() =>
        AppBuilder
            .Configure<EditorApp>()
            .UseSkia()
            .UseHarfBuzz()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();

    /// <summary>
    /// Renders a frame, after the jobs and layout before it. The copy of the frame that the headless window hands back
    /// is disposed at once: it holds 1.9 MB.
    /// </summary>
    public static void Render(Window window) => window.CaptureRenderedFrame()?.Dispose();

    public static Window Show(CodeEditor editor)
    {
        var window = new Window
        {
            Width = 800,
            Height = 600,
            Content = editor,
        };
        window.Show();
        return window;
    }

    /// <summary>JSON's keys, in Light+.</summary>
    public static Expected JsonKey { get; } = Expect("\"key", Color.Parse("#0451A5"));

    public static Expected Expect(string text, Color color) => new(text, color);

    /// <summary>
    /// Renders frames until one shows every visible line that contains the expected text in the expected color; fails
    /// after 10 seconds.
    /// </summary>
    public static void RenderUntilColored(Window window, CodeEditor editor, Expected expected)
    {
        long start = Stopwatch.GetTimestamp();
        TextView textView = editor.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>().Single().TextArea.TextView;
        while (true)
        {
            Render(window);
            if (IsColored(textView, expected))
                return;
            if (Stopwatch.GetElapsedTime(start) > TimeSpan.FromSeconds(10))
                throw new InvalidOperationException("The editor does not show its visible lines in syntax colors.");
        }
    }

    public static string Json(int lines) =>
        "{\n"
        + string.Concat(Enumerable.Range(2, lines - 3).Select(i => $"  \"key{i}\": \"value {i}\",\n"))
        + "  \"end\": 0\n}";

    private static bool IsColored(TextView textView, Expected expected) =>
        textView.VisualLinesValid
        && textView.VisualLines.Count > 0
        && textView.VisualLines.All(line =>
            !textView.Document.GetText(line.FirstDocumentLine).Contains(expected.Text, StringComparison.Ordinal)
            || line.TextLines.SelectMany(text => text.TextRuns)
                .Any(run => run.Properties?.ForegroundBrush is ISolidColorBrush brush && brush.Color == expected.Color)
        );

    /// <summary>The list that a window showed last: an editor keeps its list, which shows again in the same window.</summary>
    private static readonly ConditionalWeakTable<Window, CompletionListBox> s_lists = new();

    /// <summary>
    /// The list that shows in <paramref name="window"/>; null while none does. Found once, as looking through the
    /// window's popups on each turn of a wait allocated more than the keystroke it waited for.
    /// </summary>
    public static CompletionListBox? CompletionList(Window window)
    {
        if (s_lists.TryGetValue(window, out CompletionListBox? known) && TopLevel.GetTopLevel(known) == window)
            return known;
        CompletionListBox? list = OverlayLayer
            .GetOverlayLayer(window)
            ?.GetVisualDescendants()
            .OfType<CompletionListBox>()
            .FirstOrDefault();
        if (list is not null)
            s_lists.AddOrUpdate(window, list);
        return list;
    }

    /// <summary>Runs the UI thread's jobs until <paramref name="condition"/> holds; fails after 10 seconds.</summary>
    public static void RunJobsUntil(Func<bool> condition, string failure)
    {
        long start = Stopwatch.GetTimestamp();
        while (!condition())
        {
            Dispatcher.UIThread.RunJobs();
            if (Stopwatch.GetElapsedTime(start) > TimeSpan.FromSeconds(10))
                throw new InvalidOperationException(failure);
        }
    }

    /// <summary>The color that a visible line containing <paramref name="Text"/> must show, once colored.</summary>
    public readonly record struct Expected(string Text, Color Color);

    private sealed class EditorApp : Application
    {
        public override void Initialize()
        {
            Styles.Add(new FluentTheme());
            Styles.Add(new CodeEditorStyles());
        }
    }
}
