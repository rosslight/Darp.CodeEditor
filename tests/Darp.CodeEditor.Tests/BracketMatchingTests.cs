using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using Darp.CodeEditor.Editing;
using Darp.CodeEditor.Loading;

namespace Darp.CodeEditor.Tests;

/// <summary>The bracket next to the caret and its match, boxed in the color theme's bracket match colors.</summary>
[Collection(UiFixture.Collection)]
public sealed class BracketMatchingTests(UiFixture ui)
{
    /// <summary><c>editorBracketMatch.background</c> of the tests' theme.</summary>
    private static readonly Color s_bracketMatch = Color.Parse("#FF00FF");

    /// <summary><c>editorBracketMatch.border</c> of the tests' theme.</summary>
    private static readonly Color s_border = Color.Parse("#408000");

    private readonly UiFixture _ui = ui;

    /// <summary>
    /// The bracket after the caret first, as in VS Code, then the one before; brackets in strings and comments don't
    /// count. The last offset is a bracket that shows no box.
    /// </summary>
    [Theory]
    [InlineData("|[1, [2]]", 0, 7, 4)]
    [InlineData("[1, [2]|]", 0, 7, 6)]
    [InlineData("[1, [2|]]", 4, 6, 0)]
    [InlineData("[\"]\", 1|]", 0, 7, 2)]
    [InlineData("[1, // ]\n2|]", 0, 10, 7)]
    public Task The_bracket_at_the_caret_and_its_match_show_in_the_themes_colors(
        string marked,
        int open,
        int close,
        int other
    ) =>
        _ui.Run(async () =>
        {
            using EditorWindow window = await ShowColored(marked);
            // What is a string or a comment: the tokens of every line.
            await window.TokensKnownAsync();

            window.RenderAndCountPixels(s_bracketMatch, new TextRange(open, 1)).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_bracketMatch, new TextRange(close, 1)).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_bracketMatch, new TextRange(other, 1)).ShouldBe(0);
        });

    [Fact]
    public Task Away_from_brackets_nothing_is_boxed() =>
        _ui.Run(async () =>
        {
            using EditorWindow window = await ShowColored("[1, 2|, 3]");

            window.RenderAndCountPixels(s_bracketMatch).ShouldBe(0);
        });

    [Fact]
    public Task Brackets_side_by_side_share_one_box() =>
        _ui.Run(async () =>
        {
            using EditorWindow window = await ShowColored("[1, |[]]");
            // From the middle of one bracket to the middle of the other, below the box's top border.
            Rect open = window.CharacterArea(4);
            Rect close = window.CharacterArea(5);
            var between = new Rect(new Point(open.Center.X, open.Top + 3), new Point(close.Center.X, open.Bottom - 3));

            window.RenderAndCountPixels(s_border).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_border, between).ShouldBe(0);
        });

    [Fact]
    public Task Brackets_that_a_wrapped_line_puts_on_two_rows_have_a_box_each() =>
        _ui.Run(async () =>
        {
            using EditorWindow window = await ShowColored("1\n|[]");
            window.Editor.WordWrap = true;
            CodeDocument document = window.Editor.Document.ShouldNotBeNull();
            // A word longer than the row, until the row ends between the brackets.
            int open = 2;
            do
            {
                document.Replace(new TextRange(2, 0), "a");
                open++;
                window.Layout();
            } while (window.CharacterArea(open).Top == window.CharacterArea(open + 1).Top && open < 500);
            window.Editor.Selection = new TextSelection(open);

            Rect box = window.CharacterArea(open);
            var after = new Rect(new Point(box.Right + 2, box.Top), new Point(window.Window.Width, box.Bottom - 2));
            window.RenderAndCountPixels(s_bracketMatch, box).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_bracketMatch, window.CharacterArea(open + 1)).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_border, after).ShouldBe(0);
        });

    /// <summary>The boxes would compete with the selection. It may end without the caret moving.</summary>
    [Fact]
    public Task A_selection_hides_the_boxes_until_it_ends() =>
        _ui.Run(async () =>
        {
            using EditorWindow window = await ShowColored("[1, 2|]");
            window.RenderAndCountPixels(s_bracketMatch).ShouldBeGreaterThan(0);

            window.Editor.Selection = new TextSelection(4, 5);
            window.RenderAndCountPixels(s_bracketMatch).ShouldBe(0);

            window.Editor.Selection = new TextSelection(5);
            window.RenderAndCountPixels(s_bracketMatch).ShouldBeGreaterThan(0);
        });

    /// <summary>The search for a match reads a bounded number of characters, so it can't stall the UI thread.</summary>
    [Theory]
    [InlineData(BracketMatcher.MaxDistance - 1, true)]
    [InlineData(BracketMatcher.MaxDistance, false)]
    public Task A_match_further_away_than_the_search_reads_shows_no_pair(int spaces, bool boxed) =>
        _ui.Run(async () =>
        {
            using EditorWindow window = await ShowColored("1\n[|" + new string(' ', spaces) + "]");

            (window.RenderAndCountPixels(s_bracketMatch, new TextRange(2, 1)) > 0).ShouldBe(boxed);
        });

    [Fact]
    public void Line_breaks_count_against_what_the_search_reads()
    {
        // Empty lines have no characters to read: each line break counts, and the search visits no line past it all.
        var document = new TextDocument("(" + new string('\n', 500_000) + ")");
        int lines = 0;

        BracketMatcher
            .FindPair(
                document,
                0,
                [new CharacterPair("(", ")")],
                _ =>
                {
                    lines++;
                    return null;
                }
            )
            .ShouldBeNull();

        lines.ShouldBeLessThanOrEqualTo(BracketMatcher.MaxDistance + 2);
    }

    [Fact]
    public Task A_pair_whose_match_becomes_a_comment_out_of_view_is_no_longer_boxed() =>
        _ui.Run(async () =>
        {
            // The closing brace below the view.
            using EditorWindow window = await ShowColored(
                "|{ \"a\": 1,\n// b\n" + string.Concat(Enumerable.Repeat("// padding\n", 50)) + "}"
            );
            window.RenderAndCountPixels(s_bracketMatch, new TextRange(0, 1)).ShouldBeGreaterThan(0);

            // A block comment from the second line on, to the end. The lines in view keep their tokens' colors and
            // types: comments.
            CodeDocument document = window.Editor.Document.ShouldNotBeNull();
            document.Replace(new TextRange(document.CurrentSnapshot.GetOffset(new TextPosition(2, 2)), 1), "*");

            await Wait.UntilAsync(() => window.RenderAndCountPixels(s_bracketMatch, new TextRange(0, 1)) == 0);
        });

    private static async Task<EditorWindow> ShowColored(string marked)
    {
        (string text, TextSelection selection) = MarkedText.Parse(marked);
        var editor = new CodeEditor
        {
            // On a test's clock the background takes as long as a line needs, however long its thread pauses: every
            // line gets the tokens that the tests wait for.
            GrammarClock = new ManualTime(),
            Document = CodeDocument.Create(CodeLanguage.Json, text),
            ColorTheme = new CodeEditorColorTheme
            {
                Source = new Uri("avares://Darp.CodeEditor.Tests/Themes/marks.json"),
            },
        };
        var window = new EditorWindow(editor);
        editor.Selection = selection;
        // The numbers in the theme's color: the grammar and the theme are loaded, and the lines in view tokenized.
        await Wait.UntilAsync(() => window.RenderAndCountPixels(Color.Parse("#098658")) > 0);
        return window;
    }
}
