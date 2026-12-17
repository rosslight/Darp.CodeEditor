using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using AvaloniaEdit.Rendering;
using Darp.CodeEditor.Scrolling;
using Darp.CodeEditor.Search;
using static Darp.CodeEditor.Tests.CompletionTests;
using static Darp.CodeEditor.Tests.Searches;

namespace Darp.CodeEditor.Tests;

/// <summary>
/// The text's scroll bars, which the editor draws as VS Code does: their size, the marks under the vertical one's
/// slider, a press on its track, and that an app's styles don't reach them.
/// </summary>
[Collection(UiFixture.Collection)]
public sealed class ScrollBarTests(UiFixture ui)
{
    /// <summary>The colors of the test theme's scroll bars and marks.</summary>
    private static readonly Color s_slider = Color.Parse("#203040");

    /// <summary>The border's #C0C0C0 at half its opacity, as Monaco shows it, over Light+'s white background.</summary>
    private static readonly Color s_border = Color.Parse("#E0E0E0");
    private static readonly Color s_error = Color.Parse("#E00070");
    private static readonly Color s_warning = Color.Parse("#00B050");
    private static readonly Color s_information = Color.Parse("#3050F0");
    private static readonly Color s_findMatch = Color.Parse("#F0A000");
    private static readonly Color s_word = Color.Parse("#808000");

    /// <summary>The caret's color, at 70 % over Light+'s white background.</summary>
    private static readonly Color s_caret = Color.Parse("#FF4D4D");

    private readonly UiFixture _ui = ui;

    [Fact]
    public Task Errors_warnings_and_information_mark_the_right_lane_where_their_lines_are_and_hints_none() =>
        _ui.Run(async () =>
        {
            using CodeDocument document = CodeDocument.Create(CodeLanguage.PlainText, Lines(300));
            using EditorWindow window = await ShowAsync(document);
            TextSnapshot snapshot = document.CurrentSnapshot;
            document.SetDiagnostics([
                Diagnostic(snapshot, 120, DiagnosticSeverity.Error),
                Diagnostic(snapshot, 200, DiagnosticSeverity.Warning),
                Diagnostic(snapshot, 250, DiagnosticSeverity.Information),
                Diagnostic(snapshot, 60, DiagnosticSeverity.Hint),
            ]);
            TextScrollBar bar = VerticalBar(window);

            await Wait.UntilAsync(() => window.RenderAndFindRows(s_error, RightLane(bar)).Count > 0);
            ShouldMarkLine(window, bar, s_error, RightLane(bar), 120);
            ShouldMarkLine(window, bar, s_warning, RightLane(bar), 200);
            ShouldMarkLine(window, bar, s_information, RightLane(bar), 250);
            window.RenderAndFindRows(s_error, LeftLane(bar)).ShouldBeEmpty();
            // Light+'s background around the hint's line: nothing drawn there.
            double hint = MiddleOf(window, bar, 60);
            Rect around = RightLane(bar).WithY(Math.Floor(hint) - 4).WithHeight(8);
            window.RenderAndCountPixels(Colors.White, around, tolerance: 0).ShouldBe(7 * 8);
            // The line at the left edge, in editorOverviewRuler.border.
            window.RenderAndFindRows(s_border, BoundsInWindow(bar).WithWidth(1)).Count.ShouldBeGreaterThan(300);
        });

    [Fact]
    public Task Search_matches_mark_the_left_lane_until_the_search_closes() =>
        _ui.Run(async () =>
        {
            using CodeDocument document = CodeDocument.Create(
                CodeLanguage.PlainText,
                Lines(300, (50, "needle"), (150, "needle"), (250, "needle"))
            );
            using EditorWindow window = await ShowAsync(document);
            TextScrollBar bar = VerticalBar(window);

            // The search selects the first match and scrolls to it: the slider covers its mark.
            window.Editor.OpenSearch();
            window.Type("needle");
            // The marks of "needle", not of its first letters, which every line has.
            await WaitForSearchAsync(window.Editor.GetVisualDescendants().OfType<SearchBar>().Single(), "1 of 3");

            await Wait.UntilAsync(() => window.RenderAndFindRows(s_findMatch, LeftLane(bar)).Count > 0);
            ShouldMarkLine(window, bar, s_findMatch, LeftLane(bar), 150);
            ShouldMarkLine(window, bar, s_findMatch, LeftLane(bar), 250);
            window.RenderAndFindRows(s_findMatch, RightLane(bar)).ShouldBeEmpty();

            window.Press(Key.Escape);

            window.RenderAndFindRows(s_findMatch, BoundsInWindow(bar)).ShouldBeEmpty();
        });

    [Fact]
    public Task The_occurrences_of_the_word_at_the_caret_mark_the_left_lane() =>
        _ui.Run(async () =>
        {
            using CodeDocument document = CodeDocument.Create(
                CodeLanguage.PlainText,
                Lines(300, (1, "needle"), (150, "needle"), (250, "needle"))
            );
            using EditorWindow window = await ShowAsync(document);
            TextScrollBar bar = VerticalBar(window);

            // Without a server: the word's whole-word matches, after the pause.
            window.Editor.Selection = new TextSelection(1);
            await Wait.UntilAsync(() => window.Editor.Occurrences.Count == 3);

            await Wait.UntilAsync(() => window.RenderAndFindRows(s_word, LeftLane(bar)).Count > 0);
            ShouldMarkLine(window, bar, s_word, LeftLane(bar), 150);
            ShouldMarkLine(window, bar, s_word, LeftLane(bar), 250);
        });

    [Fact]
    public Task The_caret_marks_both_lanes_across_two_pixels_at_its_line() =>
        _ui.Run(async () =>
        {
            // Its time stands still: the occurrences of the word at the caret, which would blend into the caret's mark,
            // never come.
            var time = new ManualTime();
            using CodeDocument document = new StandaloneDocument(CodeLanguage.PlainText, Lines(300), time);
            using EditorWindow window = await ShowAsync(document);
            TextScrollBar bar = VerticalBar(window);

            window.Editor.Selection = new TextSelection(document.CurrentSnapshot.GetOffset(new TextPosition(200, 1)));
            // The top in view, so that the slider is not over the caret's mark.
            window.Editor.ScrollTo(new TextRange(0, 0));

            Rect lanes = BoundsInWindow(bar).WithX(BoundsInWindow(bar).X + 1).WithWidth(13);
            await Wait.UntilAsync(() => window.RenderAndFindRows(s_caret, lanes).Count > 0);
            IReadOnlyList<int> rows = window.RenderAndFindRows(s_caret, lanes);
            rows.Count.ShouldBe(2);
            // Around the line's top, as in VS Code.
            double top =
                BoundsInWindow(bar).Top
                + Fraction(window, window.TextView.GetVisualTopByDocumentLine(200)) * bar.Bounds.Height;
            rows[0].ShouldBeInRange((int)top - 2, (int)top + 1);
            window.RenderAndCountPixels(s_caret, lanes, tolerance: 0).ShouldBe(2 * 13);
        });

    [Fact]
    public Task The_slider_is_drawn_over_the_marks() =>
        _ui.Run(async () =>
        {
            using CodeDocument document = CodeDocument.Create(CodeLanguage.PlainText, Lines(300));
            using EditorWindow window = await ShowAsync(document);
            TextSnapshot snapshot = document.CurrentSnapshot;
            // The view shows the top: the slider is over the first lines.
            document.SetDiagnostics([
                Diagnostic(snapshot, 3, DiagnosticSeverity.Error),
                Diagnostic(snapshot, 200, DiagnosticSeverity.Error),
            ]);
            TextScrollBar bar = VerticalBar(window);
            Rect slider = BoundsInWindow(bar.GetVisualDescendants().OfType<ScrollSlider>().Single());

            await Wait.UntilAsync(() => window.RenderAndFindRows(s_error, RightLane(bar)).Count > 0);
            ShouldMarkLine(window, bar, s_error, RightLane(bar), 200);
            window.RenderAndCountPixels(s_error, slider).ShouldBe(0);
            window.RenderAndCountPixels(s_slider, slider).ShouldBeGreaterThan(0);
        });

    [Fact]
    public Task The_bars_keep_VS_Codes_size_at_rest_with_the_slider_across_the_whole_bar() =>
        _ui.Run(async () =>
        {
            using CodeDocument document = CodeDocument.Create(
                CodeLanguage.PlainText,
                Lines(300, (10, new string('x', 400)))
            );
            using EditorWindow window = await ShowAsync(document);

            // Shown, never under the pointer: Fluent's bars would be thin until hovered.
            TextScrollBar vertical = VerticalBar(window);
            vertical.Bounds.Width.ShouldBe(14);
            vertical.Bounds.Height.ShouldBe(window.Editor.Bounds.Height);
            Thumb slider = vertical.GetVisualDescendants().OfType<ScrollSlider>().Single();
            slider.Bounds.Width.ShouldBe(14);
            window
                .RenderAndCountPixels(s_slider, BoundsInWindow(slider), tolerance: 0)
                .ShouldBe((int)(slider.Bounds.Width * slider.Bounds.Height));
            TextScrollBar horizontal = HorizontalBar(window);
            horizontal.IsVisible.ShouldBeTrue();
            horizontal.Bounds.Height.ShouldBe(12);
            BoundsInWindow(horizontal).Right.ShouldBe(BoundsInWindow(vertical).Left);
            // As Monaco's, the horizontal bar starts where the text does, after the line numbers.
            BoundsInWindow(horizontal).Left.ShouldBeGreaterThan(0);
            BoundsInWindow(horizontal).Left.ShouldBe(BoundsInWindow(window.TextView).Left);

            // A text that fits keeps its vertical bar, for its marks, without a slider; no horizontal one.
            using CodeDocument fits = CodeDocument.Create(CodeLanguage.PlainText, "short");
            window.Editor.Document = fits;
            window.Layout();
            VerticalBar(window).IsVisible.ShouldBeTrue();
            VerticalBar(window).Bounds.Width.ShouldBe(14);
            VerticalBar(window).GetVisualDescendants().OfType<ScrollSlider>().Single().IsVisible.ShouldBeFalse();
            HorizontalBar(window).IsVisible.ShouldBeFalse();
        });

    [Fact]
    public Task A_press_on_the_track_scrolls_the_text_there_to_the_middle_of_the_view_and_follows_the_pointer() =>
        _ui.Run(async () =>
        {
            using CodeDocument document = CodeDocument.Create(CodeLanguage.PlainText, Lines(1000));
            using EditorWindow window = await ShowAsync(document);
            TextScrollBar bar = VerticalBar(window);
            Rect track = BoundsInWindow(bar);
            TextView view = window.TextView;

            var half = new Point(track.Center.X, track.Top + track.Height / 2);
            window.MoveMouse(half);
            window.Window.MouseDown(half, MouseButton.Left);
            window.Layout();
            ShouldShowInTheMiddle(0.5);

            // The left button stays down as the pointer moves.
            var threeQuarters = new Point(half.X, track.Top + track.Height * 3 / 4);
            window.Window.MouseMove(threeQuarters, RawInputModifiers.LeftMouseButton);
            window.Layout();
            ShouldShowInTheMiddle(0.75);
            window.Window.MouseUp(threeQuarters, MouseButton.Left);
            window.Layout();
            ShouldShowInTheMiddle(0.75);

            // The slider drags as usual.
            double before = view.ScrollOffset.Y;
            Point grip = BoundsInWindow(bar.GetVisualDescendants().OfType<ScrollSlider>().Single()).Center;
            window.MoveMouse(grip);
            window.Window.MouseDown(grip, MouseButton.Left);
            window.MoveMouse(grip + new Point(0, 20));
            window.Window.MouseUp(grip + new Point(0, 20), MouseButton.Left);
            window.Layout();
            view.ScrollOffset.Y.ShouldBeGreaterThan(before);

            // None of it took the keyboard from the text.
            EditorWindow.PartOf(window.Editor).TextArea.IsFocused.ShouldBeTrue();

            void ShouldShowInTheMiddle(double fraction)
            {
                double extent = ((IScrollable)view).Extent.Height;
                double viewport = ((IScrollable)view).Viewport.Height;
                view.ScrollOffset.Y.ShouldBe(fraction * extent - viewport / 2, tolerance: 1);
            }
        });

    [Fact]
    public Task A_press_on_the_horizontal_track_scrolls_the_text_there_to_the_middle_of_the_view() =>
        _ui.Run(async () =>
        {
            using CodeDocument document = CodeDocument.Create(CodeLanguage.PlainText, new string('x', 2000));
            using EditorWindow window = await ShowAsync(document);
            Rect track = BoundsInWindow(HorizontalBar(window));
            TextView view = window.TextView;

            var threeQuarters = new Point(track.Left + track.Width * 3 / 4, track.Center.Y);
            window.MoveMouse(threeQuarters);
            window.Window.MouseDown(threeQuarters, MouseButton.Left);
            window.Window.MouseUp(threeQuarters, MouseButton.Left);
            window.Layout();

            double extent = ((IScrollable)view).Extent.Width;
            double viewport = ((IScrollable)view).Viewport.Width;
            view.ScrollOffset.X.ShouldBe(0.75 * extent - viewport / 2, tolerance: 1);
        });

    [Fact]
    public Task Marks_follow_their_lines_and_the_bar_draws_again_when_lines_wrap_anew_in_a_text_that_fits_the_view() =>
        _ui.Run(async () =>
        {
            using CodeDocument document = CodeDocument.Create(CodeLanguage.PlainText, Lines(5));
            using EditorWindow window = await ShowAsync(document);
            window.Editor.WordWrap = true;
            window.Layout();
            document.SetDiagnostics([Diagnostic(document.CurrentSnapshot, 3, DiagnosticSeverity.Error)]);
            TextScrollBar bar = VerticalBar(window);
            await Wait.UntilAsync(() => window.RenderAndFindRows(s_error, RightLane(bar)).Count > 0);
            // The headless capture draws the whole window, so the bar's own requests to draw again are counted.
            ScrollBarMarks marks = window.Editor.GetValue(TextScrollBar.MarksProperty).ShouldNotBeNull();
            int drawn = 0;
            marks.Changed += () => drawn++;
            double before = MiddleOf(window, bar, 3);

            // The text still fits, so the scroll bar's range stays as it was, but line 1 now wraps.
            document.Replace(new TextRange(0, 0), string.Join(" ", Enumerable.Repeat("word", 200)));
            window.Layout();

            drawn.ShouldBeGreaterThan(0);
            double wrapped = MiddleOf(window, bar, 3);
            wrapped.ShouldBeGreaterThan(before + 10);
            int[] rows = [.. window.RenderAndFindRows(s_error, RightLane(bar))];
            wrapped.ShouldBeInRange(rows[0], rows[^1] + 1);

            // A narrower window wraps line 1 into more rows, without an edit, and with the track as it was. (The
            // text now scrolls, and the slider covers the mark.)
            drawn = 0;
            window.Window.Width -= 200;
            window.Layout();

            drawn.ShouldBeGreaterThan(0);
        });

    [Fact]
    public Task App_styles_for_scroll_viewers_bars_thumbs_and_buttons_do_not_reach_the_text_scroll_bars() =>
        _ui.Run(async () =>
        {
            using CodeDocument document = CodeDocument.Create(
                CodeLanguage.PlainText,
                Lines(300, (10, new string('x', 400)))
            );
            using EditorWindow window = await ShowAsync(document);
            AddHostileStyles(window.Window);
            window.Layout();

            TextScrollBar vertical = VerticalBar(window);
            TextScrollBar horizontal = HorizontalBar(window);
            vertical.Bounds.Width.ShouldBe(14);
            horizontal.Bounds.Height.ShouldBe(12);
            window.Editor.GetVisualDescendants().OfType<TextScrollViewer>().Single().Padding.ShouldBe(default);
            window.RenderAndCountPixels(Colors.Red, BoundsInWindow(vertical)).ShouldBe(0);
            window.RenderAndCountPixels(Colors.Red, BoundsInWindow(horizontal)).ShouldBe(0);
            window.RenderAndCountPixels(s_slider, BoundsInWindow(vertical)).ShouldBeGreaterThan(0);
        });

    /// <summary>Shows <paramref name="document"/> in the test theme, once the vertical bar draws in its colors.</summary>
    private static async Task<EditorWindow> ShowAsync(CodeDocument document)
    {
        var window = new EditorWindow(
            new CodeEditor
            {
                Document = document,
                ColorTheme = new CodeEditorColorTheme
                {
                    Source = new Uri("avares://Darp.CodeEditor.Tests/Themes/scroll-bars.json"),
                },
            }
        );
        await Wait.UntilAsync(() => window.RenderAndCountPixels(s_border, BoundsInWindow(VerticalBar(window))) > 0);
        return window;
    }

    /// <summary><paramref name="count"/> lines, with some lines' text in place of their number.</summary>
    private static string Lines(int count, params (int Line, string Text)[] lines) =>
        string.Join(
            "\n",
            Enumerable.Range(1, count).Select(line => lines.FirstOrDefault(l => l.Line == line).Text ?? $"line {line}")
        );

    private static Diagnostic Diagnostic(TextSnapshot snapshot, int line, DiagnosticSeverity severity) =>
        new(snapshot, new TextRange(snapshot.GetOffset(new TextPosition(line, 1)), 4), severity, null, "A problem.");

    private static TextScrollBar VerticalBar(EditorWindow window) =>
        window
            .Editor.GetVisualDescendants()
            .OfType<TextScrollBar>()
            .Single(bar => bar.Orientation == Orientation.Vertical);

    private static TextScrollBar HorizontalBar(EditorWindow window) =>
        window
            .Editor.GetVisualDescendants()
            .OfType<TextScrollBar>()
            .Single(bar => bar.Orientation == Orientation.Horizontal);

    /// <summary>Monaco's right lane of a 14-pixel bar: its last 7 pixels.</summary>
    private static Rect RightLane(TextScrollBar bar) =>
        BoundsInWindow(bar).WithX(BoundsInWindow(bar).X + 7).WithWidth(7);

    /// <summary>Monaco's left lane of a 14-pixel bar: 6 pixels, after the border.</summary>
    private static Rect LeftLane(TextScrollBar bar) =>
        BoundsInWindow(bar).WithX(BoundsInWindow(bar).X + 1).WithWidth(6);

    /// <summary>
    /// Where a visual top in the text is in the track, as a fraction of the height that the text scrolls over, the room
    /// above the first line that the open search bar leaves included.
    /// </summary>
    private static double Fraction(EditorWindow window, double visualTop)
    {
        TextAreaWithRoom area = window.Editor.GetVisualDescendants().OfType<TextAreaWithRoom>().Single();
        return (area.Room + visualTop) / ((IScrollable)area).Extent.Height;
    }

    /// <summary>Where the middle of <paramref name="line"/> is in the track, in the window.</summary>
    private static double MiddleOf(EditorWindow window, TextScrollBar bar, int line)
    {
        TextView view = window.TextView;
        double middle = (view.GetVisualTopByDocumentLine(line) + view.GetVisualTopByDocumentLine(line + 1)) / 2;
        return BoundsInWindow(bar).Top + Fraction(window, middle) * bar.Bounds.Height;
    }

    /// <summary>
    /// Checks that a mark of <paramref name="color"/> in <paramref name="lane"/> covers the middle of
    /// <paramref name="line"/>, 6 pixels high, as it is shorter than VS Code's least mark.
    /// </summary>
    private static void ShouldMarkLine(EditorWindow window, TextScrollBar bar, Color color, Rect lane, int line)
    {
        double middle = MiddleOf(window, bar, line);
        int[] rows = [.. window.RenderAndFindRows(color, lane.WithY(middle - 8).WithHeight(16))];
        rows.ShouldNotBeEmpty($"line {line}");
        (rows[^1] - rows[0] + 1).ShouldBe(6, $"line {line}");
        middle.ShouldBeInRange(rows[0], rows[^1] + 1, $"line {line}");
    }

    /// <summary>Styles of an app on the stock controls that the text's scroll bars must not take.</summary>
    private static void AddHostileStyles(Window window)
    {
        Add<ScrollViewer>(
            new Setter(TemplatedControl.BackgroundProperty, Brushes.Red),
            new Setter(TemplatedControl.PaddingProperty, new Thickness(30))
        );
        Add<ScrollBar>(
            new Setter(TemplatedControl.BackgroundProperty, Brushes.Red),
            new Setter(Layoutable.WidthProperty, 40.0),
            new Setter(Layoutable.HeightProperty, 40.0),
            new Setter(ScrollBar.AllowAutoHideProperty, true)
        );
        Add<Thumb>(new Setter(TemplatedControl.BackgroundProperty, Brushes.Red));
        Add<RepeatButton>(new Setter(TemplatedControl.BackgroundProperty, Brushes.Red));
        Add<Track>(new Setter(Track.IsDirectionReversedProperty, false));

        void Add<T>(params Setter[] setters)
            where T : StyledElement
        {
            var style = new Style(x => x.OfType<T>());
            foreach (Setter setter in setters)
                style.Setters.Add(setter);
            window.Styles.Add(style);
        }
    }
}
