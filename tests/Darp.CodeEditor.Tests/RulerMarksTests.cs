using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using Darp.CodeEditor.Diagnostics;
using Darp.CodeEditor.Highlighting;
using Darp.CodeEditor.LanguageClient;
using Darp.CodeEditor.Loading;
using Darp.CodeEditor.Scrolling;
using TextMateSharp.Internal.Themes;

namespace Darp.CodeEditor.Tests;

/// <summary>
/// Where the marks under the vertical scroll bar's slider go, as VS Code's overview ruler lays them out, and their
/// colors.
/// </summary>
public sealed class RulerMarksTests
{
    /// <summary>100 lines, 10 pixels high each.</summary>
    private const int LineCount = 100;

    private const double LineHeight = 10;

    private static readonly string s_text = string.Join("\n", Enumerable.Range(1, LineCount).Select(i => $"line {i}"));

    private readonly TextDocument _document = new(s_text);
    private readonly TextSnapshot _snapshot = TextSnapshot.FromString(s_text);

    [Fact]
    public void Diagnostics_take_the_right_lane_matches_and_occurrences_the_left_one_and_the_caret_both()
    {
        // A track of 14 by 200 pixels, over twice the document's height: a line is a pixel.
        RulerMarks ruler = Ruler(extent: 2000, height: 200);

        RulerMark[] marks = ruler.Lay(
            _document,
            [Error(41, 80)],
            [Match(41, 80)],
            [new Occurrence(Range(21, 30), OccurrenceKind.Write)]
        );

        // As Monaco splits 14 pixels: a 1-pixel border, a left lane of 6 and a right lane of 7.
        marks.ShouldBe([
            new RulerMark(MarkKind.Write, new Rect(1, 20, 6, 10)),
            new RulerMark(MarkKind.FindMatch, new Rect(1, 40, 6, 40)),
            new RulerMark(MarkKind.Error, new Rect(7, 40, 7, 40)),
        ]);
        ruler.Border.ShouldBe(new Rect(0, 0, 1, 200));
        ruler.Caret(51).ShouldBe(new Rect(1, 49, 13, 2));
    }

    [Fact]
    public void Lines_map_to_the_track_by_the_height_that_the_text_scrolls_over_with_the_room_below_the_document()
    {
        // The document is 1,000 pixels high and scrolls over 1,500: its lines take two thirds of the track.
        RulerMarks ruler = Ruler(extent: 1500, height: 300);

        RulerMark[] marks = ruler.Lay(_document, [Error(51, LineCount)], [], []);

        marks.ShouldBe([new RulerMark(MarkKind.Error, new Rect(7, 100, 7, 100))]);
    }

    [Fact]
    public void A_mark_is_at_least_6_pixels_high_around_its_lines_and_inside_the_track()
    {
        // A line is a pixel high.
        RulerMarks ruler = Ruler(extent: LineCount * LineHeight, height: 100);

        RulerMark[] marks = ruler.Lay(_document, [Error(1, 1), Error(51, 51), Error(LineCount, LineCount)], [], []);

        marks
            .Select(mark => mark.Bounds)
            .ShouldBe([new Rect(7, 0, 7, 6), new Rect(7, 47, 7, 6), new Rect(7, 94, 7, 6)]);
    }

    [Fact]
    public void Marks_of_a_kind_a_pixel_apart_merge_and_farther_ones_or_other_kinds_do_not()
    {
        RulerMarks ruler = Ruler(extent: 2000, height: 200);

        RulerMark[] marks = ruler.Lay(
            _document,
            [Error(51, 51), Warning(53, 53), Error(58, 58), Error(66, 66)],
            [],
            []
        );

        // Line 51 covers pixels 47 to 52, line 58 54 to 59, line 66 62 to 67.
        marks.ShouldBe([
            new RulerMark(MarkKind.Warning, new Rect(7, 49, 7, 6)),
            new RulerMark(MarkKind.Error, new Rect(7, 47, 7, 13)),
            new RulerMark(MarkKind.Error, new Rect(7, 62, 7, 6)),
        ]);
    }

    [Fact]
    public void Marks_of_a_kind_on_the_same_or_adjacent_lines_join_before_they_get_their_least_height()
    {
        RulerMarks ruler = Ruler(extent: 2000, height: 200);

        // As in Monaco, lines 60, 61 and 62 are one mark of lines 59 to 61's pixels, which grows to 6 around their
        // middle: not three marks of 6 that would merge into 9.
        RulerMark[] marks = ruler.Lay(_document, [Error(60, 60), Error(61, 61), Error(62, 62)], [], []);
        marks.ShouldBe([new RulerMark(MarkKind.Error, new Rect(7, 57, 7, 6))]);

        // A mark inside the lines of the one before it adds nothing.
        marks = ruler.Lay(_document, [Error(51, 60), Error(51, 51)], [], []);
        marks.ShouldBe([new RulerMark(MarkKind.Error, new Rect(7, 50, 7, 10))]);
    }

    [Fact]
    public void A_short_mark_that_grows_above_the_mark_before_it_widens_the_merged_mark_upward()
    {
        RulerMarks ruler = Ruler(extent: 2000, height: 200);

        // Lines 40 to 49 cover pixels 39 to 48; line 51 alone grows to 47 to 52, into them.
        RulerMark[] marks = ruler.Lay(_document, [Error(40, 49), Error(51, 51)], [], []);

        marks.ShouldBe([new RulerMark(MarkKind.Error, new Rect(7, 39, 7, 14))]);
    }

    [Fact]
    public void Hints_have_no_mark()
    {
        RulerMarks ruler = Ruler(extent: 2000, height: 200);

        RulerMark[] marks = ruler.Lay(_document, [Marker(DiagnosticSeverity.Hint, 51, 51)], [], []);

        marks.ShouldBeEmpty();
    }

    [Fact]
    public void The_caret_is_2_pixels_high_around_its_lines_top_and_inside_the_track()
    {
        RulerMarks ruler = Ruler(extent: LineCount * LineHeight, height: 100);

        ruler.Caret(51).ShouldBe(new Rect(1, 49, 13, 2));
        ruler.Caret(1).ShouldBe(new Rect(1, 0, 13, 2));
        ruler.Caret(LineCount + 1).ShouldBe(new Rect(1, 98, 13, 2));
    }

    [Fact]
    public void With_display_scaling_marks_cover_whole_device_pixels()
    {
        // 21 by 300 device pixels: lanes of 10 and 10 after the border.
        RulerMarks ruler = Ruler(extent: 2000, height: 200, scaling: 1.5);

        RulerMark[] marks = ruler.Lay(_document, [Error(51, 51)], [Match(41, 80)], []);

        marks.Select(mark => Scaled(mark.Bounds)).ShouldBe([new Rect(1, 60, 10, 60), new Rect(11, 71, 10, 9)]);
        Scaled(ruler.Caret(51).ShouldNotBeNull()).ShouldBe(new Rect(1, 74, 20, 3));

        // At 125 %, 6 pixels are 7.5 device pixels: a mark takes 8, not 7, so that it is no less than 6 pixels high.
        RulerMarks quarter = Ruler(extent: 2000, height: 200, scaling: 1.25);
        quarter.Lay(_document, [Error(51, 51)], [], []).Single().Bounds.Height.ShouldBe(8 / 1.25, tolerance: 1e-9);

        static Rect Scaled(Rect rect) =>
            new(
                Math.Round(rect.X * 1.5, 6),
                Math.Round(rect.Y * 1.5, 6),
                Math.Round(rect.Width * 1.5, 6),
                Math.Round(rect.Height * 1.5, 6)
            );
    }

    [Fact]
    public void Without_room_there_are_no_marks()
    {
        Ruler(extent: 0, height: 200).Lay(_document, [Error(1, 1)], [], []).ShouldBeEmpty();
        Ruler(extent: 2000, height: 0).Caret(1).ShouldBeNull();
    }

    [Fact]
    public void Colors_the_theme_leaves_out_are_VS_Codes_through_the_keys_that_VS_Code_falls_back_on()
    {
        ScrollBarColors light = Colors(new() { ["editor.background"] = Avalonia.Media.Colors.White });
        ColorOf(light.Error).ShouldBe(Color.Parse("#B3FF1212"));
        ColorOf(light.Warning).ShouldBe(Color.Parse("#BF8803"));
        ColorOf(light.Information).ShouldBe(Color.Parse("#0063D3"));
        ColorOf(light.FindMatch).ShouldBe(Color.Parse("#7ED18616"));
        ColorOf(light.WordHighlight).ShouldBe(Color.Parse("#CCA0A0A0"));
        ColorOf(light.WordHighlightStrong).ShouldBe(Color.Parse("#CCC0A0C0"));
        ColorOf(light.WordHighlightText).ShouldBe(Color.Parse("#CCA0A0A0"));
        ColorOf(light.Border).ShouldBe(Color.Parse("#4D7F7F7F"));
        ColorOf(light.Caret).ShouldBe(Color.Parse("#000000"));
        ColorOf(light.Slider.Normal).ShouldBe(Color.Parse("#66646464"));

        ScrollBarColors dark = Colors(new() { ["editor.background"] = Color.Parse("#1E1E1E") });
        ColorOf(dark.Warning).ShouldBe(Color.Parse("#CCA700"));
        ColorOf(dark.Information).ShouldBe(Color.Parse("#59A4F9"));
        ColorOf(dark.Slider.Normal).ShouldBe(Color.Parse("#66797979"));

        // The editor's colors of warnings and information, and the selection's highlight, come next.
        ScrollBarColors fallen = Colors(
            new()
            {
                ["editorWarning.foreground"] = Color.Parse("#112233"),
                ["editorInfo.foreground"] = Color.Parse("#445566"),
                ["editorOverviewRuler.selectionHighlightForeground"] = Color.Parse("#778899"),
            }
        );
        ColorOf(fallen.Warning).ShouldBe(Color.Parse("#112233"));
        ColorOf(fallen.Information).ShouldBe(Color.Parse("#445566"));
        ColorOf(fallen.WordHighlightText).ShouldBe(Color.Parse("#778899"));

        ScrollBarColors own = Colors(
            new()
            {
                ["editorWarning.foreground"] = Color.Parse("#112233"),
                ["editorOverviewRuler.warningForeground"] = Color.Parse("#AABBCC"),
            }
        );
        ColorOf(own.Warning).ShouldBe(Color.Parse("#AABBCC"));
    }

    private static RulerMarks Ruler(double extent, double height, double scaling = 1) =>
        new(line => (Math.Min(line, LineCount + 1) - 1) * LineHeight, extent, new Size(14, height), scaling);

    private TextRange Range(int firstLine, int lastLine)
    {
        int start = _snapshot.GetOffset(new TextPosition(firstLine, 1));
        int end = _snapshot.GetOffset(new TextPosition(lastLine, 5));
        return TextRange.FromBounds(start, end);
    }

    private DiagnosticMarker Error(int firstLine, int lastLine) =>
        Marker(DiagnosticSeverity.Error, firstLine, lastLine);

    private DiagnosticMarker Warning(int firstLine, int lastLine) =>
        Marker(DiagnosticSeverity.Warning, firstLine, lastLine);

    private DiagnosticMarker Marker(DiagnosticSeverity severity, int firstLine, int lastLine)
    {
        TextRange range = Range(firstLine, lastLine);
        return new DiagnosticMarker(new Diagnostic(_snapshot, range, severity, null, "A problem."), 0)
        {
            StartOffset = range.Start,
            Length = range.Length,
        };
    }

    private TextSegment Match(int firstLine, int lastLine)
    {
        TextRange range = Range(firstLine, lastLine);
        return new TextSegment { StartOffset = range.Start, Length = range.Length };
    }

    private static ScrollBarColors Colors(Dictionary<string, Color> colors)
    {
        var theme = new ColorThemeFile(new ThemeRaw(), [], colors, new Dictionary<string, SemanticTokenStyle>());
        return ScrollBarColors.From(theme, TextAreaColors.From(theme));
    }

    private static Color ColorOf(IBrush brush) => brush.ShouldBeAssignableTo<ISolidColorBrush>()!.Color;
}
