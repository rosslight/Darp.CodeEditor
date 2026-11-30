// Left out of the baseline's build while the target branch has no scroll bar marks: see NotInBaselineAttribute.
#if !BENCHMARK_BASELINE
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BenchmarkDotNet.Attributes;
using Darp.CodeEditor.Diagnostics;
using Darp.CodeEditor.Scrolling;
using Darp.CodeEditor.Search;

namespace Darp.CodeEditor.Benchmarks;

/// <summary>
/// The marks under the vertical scroll bar's slider in their worst case: the most diagnostics that editors show
/// (<see cref="DiagnosticsBatch.MaxShown"/>), an error and a warning on each of 5,000 lines, and the most matches that a
/// search keeps (<see cref="TextSearch.MaxMatches"/>), two on each of those lines, in a window of a 4K screen. Laying them out
/// again is the UI thread's work when what they show changes; a caret move draws the marks laid out before. A frame on
/// the headless platform also rasterizes it, which an app does on its render thread.
/// </summary>
[NotInBaseline]
[WarmupCount(2)]
[IterationCount(10)]
public class ScrollBarMarkBenchmarks
{
    /// <summary>Enough lines of JSON for two matches and two diagnostics on each of 5,000 of them.</summary>
    private const int Lines = 5010;

    private Window? _window;
    private CodeEditor? _editor;
    private ScrollBarMarks? _marks;
    private TextScrollBar? _bar;

    /// <summary>Where the caret goes next: it moves between two lines, as an arrow key would.</summary>
    private int _caret;

    private int _otherCaret;

    [GlobalSetup]
    public void SetUp()
    {
        HeadlessEditor.SetUpApp();
        // Plain text: the frames measure the marks, not highlighting.
        var document = CodeDocument.Create(CodeLanguage.PlainText, HeadlessEditor.Json(Lines));
        var editor = new CodeEditor { Document = document };
        _editor = editor;
        _window = new Window
        {
            Width = 3840,
            Height = 2160,
            Content = editor,
        };
        _window.Show();
        HeadlessEditor.Render(_window);
        document.SetDiagnostics(Diagnostics(document.CurrentSnapshot));
        // "e" is in each line's key and in its value.
        editor.OpenSearch();
        SearchBar search = editor.GetVisualDescendants().OfType<SearchBar>().Single();
        search.FindBox.Text = "e";
        CompletionBenchmarks.RunJobsUntil(
            () =>
                search.Matches?.Count == TextSearch.MaxMatches
                && document.ShownDiagnostics.Count == DiagnosticsBatch.MaxShown,
            "The editor did not take the diagnostics or find the matches."
        );
        _marks = editor.GetValue(TextScrollBar.MarksProperty) ?? throw new InvalidOperationException("No marks.");
        _bar = editor
            .GetVisualDescendants()
            .OfType<TextScrollBar>()
            .Single(bar => bar.Orientation == Orientation.Vertical);
        // The theme's colors load in the background: until then the bar draws no marks.
        CompletionBenchmarks.RunJobsUntil(
            () =>
            {
                HeadlessEditor.Render(_window);
                return Draw(_bar) > 2;
            },
            "The bar draws no marks."
        );
        _caret = document.CurrentSnapshot.GetOffset(new TextPosition(1000, 1));
        _otherCaret = document.CurrentSnapshot.GetOffset(new TextPosition(1001, 1));
        HeadlessEditor.Render(_window);
    }

    /// <summary>On the UI thread: laying out the marks again, as when the diagnostics or the matches change, and drawing them.</summary>
    [Benchmark]
    public int LayOutAndDrawTheMarks()
    {
        (_marks ?? throw new InvalidOperationException("Not set up.")).OnSearchMatchesChanged();
        return Draw(_bar ?? throw new InvalidOperationException("Not set up."));
    }

    /// <summary>On the UI thread: drawing the marks laid out before, as after a caret move.</summary>
    [Benchmark]
    public int DrawTheMarks() => Draw(_bar ?? throw new InvalidOperationException("Not set up."));

    /// <summary>A frame after what the marks show changed: the text as it was, the bar laid out and drawn again.</summary>
    [Benchmark]
    public void DrawAFrameWithNewMarks()
    {
        (_marks ?? throw new InvalidOperationException("Not set up.")).OnSearchMatchesChanged();
        HeadlessEditor.Render(_window ?? throw new InvalidOperationException("Not set up."));
    }

    /// <summary>A frame after a caret move: the caret, its line and the bar drawn again, with the marks laid out before.</summary>
    [Benchmark]
    public void DrawAFrameAfterACaretMove()
    {
        CodeEditor editor = _editor ?? throw new InvalidOperationException("Not set up.");
        (_caret, _otherCaret) = (_otherCaret, _caret);
        editor.Selection = new TextSelection(_caret);
        HeadlessEditor.Render(_window ?? throw new InvalidOperationException("Not set up."));
    }

    [GlobalCleanup]
    public void Close()
    {
        _window?.Close();
        _editor?.Document?.Dispose();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Draws the bar on its own, its slider aside; the shapes that it drew.</summary>
    private static int Draw(TextScrollBar bar)
    {
        var drawing = new DrawingGroup();
        using (DrawingContext context = drawing.Open())
            bar.Render(context);
        return drawing.Children.Count;
    }

    /// <summary>An error at each line's key and a warning at its value, but on the first and last lines.</summary>
    private static Diagnostic[] Diagnostics(TextSnapshot snapshot) =>
        [
            .. Enumerable
                .Range(2, Lines - 2)
                .SelectMany(line =>
                {
                    int start = snapshot.GetOffset(new TextPosition(line, 3));
                    return new[]
                    {
                        new Diagnostic(snapshot, new TextRange(start, 3), DiagnosticSeverity.Error, null, "An error."),
                        new Diagnostic(
                            snapshot,
                            new TextRange(start + 10, 5),
                            DiagnosticSeverity.Warning,
                            null,
                            "A warning."
                        ),
                    };
                })
                .Take(DiagnosticsBatch.MaxShown),
        ];
}
#endif
