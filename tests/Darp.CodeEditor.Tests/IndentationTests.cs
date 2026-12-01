using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Input;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Darp.CodeEditor.Editing;
using Darp.CodeEditor.Loading;

namespace Darp.CodeEditor.Tests;

/// <summary>Indentation in the editor: the document's setting, Tab and Shift+Tab, and new lines.</summary>
[Collection(UiFixture.Collection)]
public sealed class IndentationTests(UiFixture ui)
{
    private readonly UiFixture _ui = ui;

    [Fact]
    public Task Every_editor_of_a_document_indents_by_its_indentation_and_follows_a_change_at_once() =>
        _ui.Run(() =>
        {
            CodeDocument document = CodeDocument.Create(CodeLanguage.Json, "ab\n\tx");
            // Spaces, though the text indents with a tab.
            document.Indentation = Indentation.Spaces(4);
            var first = new CodeEditor { Document = document };
            var second = new CodeEditor { Document = document };
            using var window = new EditorWindow(first, new StackPanel { Children = { first, second } });
            first.Selection = new TextSelection(2);

            // Spaces to the next stop of 4.
            window.Press(Key.Tab);
            document.Text.ShouldBe("ab  \n\tx");
            TabWidth(second).ShouldBe(4);

            document.Indentation = Indentation.Tabs(8);
            window.Layout();
            second.Focus();
            second.Selection = new TextSelection(4);
            window.Press(Key.Tab);

            document.Text.ShouldBe("ab  \t\n\tx");
            TabWidth(first).ShouldBe(8);
            TabWidth(second).ShouldBe(8);
        });

    [Fact]
    public Task Tab_and_Shift_Tab_indent_and_outdent_the_selected_lines() =>
        _ui.Run(() =>
        {
            // The text indents with 2 spaces, and so does the document.
            using EditorWindow window = MarkedText.Show("«a\n  b»\nc", CodeLanguage.Json);

            window.Press(Key.Tab);
            MarkedText.Of(window).ShouldBe("«  a\n    b»\nc");

            window.Press(Key.Tab, KeyModifiers.Shift);
            window.Press(Key.Tab, KeyModifiers.Shift);
            MarkedText.Of(window).ShouldBe("«a\nb»\nc");
        });

    [Theory]
    [InlineData("{\n    \"a\": 1,|\n}", "{\n    \"a\": 1,\n    |\n}")]
    [InlineData("{\n    \"a\": [|\n}", "{\n    \"a\": [\n        |\n}")]
    [InlineData("{\n  \"a\": [|\n}", "{\n  \"a\": [\n    |\n}")]
    [InlineData("{\n    \"a\": {|}\n}", "{\n    \"a\": {\n        |\n    }\n}")]
    [InlineData("{\r\n    \"a\": {|}\r\n}", "{\r\n    \"a\": {\r\n        |\r\n    }\r\n}")]
    public Task Enter_keeps_the_indentation_and_indents_after_and_between_brackets(string marked, string expected) =>
        _ui.Run(async () =>
        {
            // One level more goes to the next stop of the document's indentation; line breaks stay the document's.
            await CodeLanguage.Json.Loaded;
            using EditorWindow window = MarkedText.Show(marked, CodeLanguage.Json);
            await window.TokensKnownAsync();

            window.Press(Key.Enter);

            MarkedText.Of(window).ShouldBe(expected);
            CodeDocument document = window.Editor.Document.ShouldNotBeNull();
            document.Undo();
            document.Text.ShouldBe(MarkedText.Parse(marked).Text);
        });

    [Theory]
    [InlineData("a|\nb\r\nc\r\nd", "a\r\n|\nb\r\nc\r\nd")]
    [InlineData("a|", "a\n|")]
    public Task Enter_inserts_the_documents_line_break_whatever_the_line_ends_with(string marked, string expected) =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show(marked, CodeLanguage.PlainText);

            window.Press(Key.Enter);

            MarkedText.Of(window).ShouldBe(NewLines.In(expected, start: marked));
        });

    [Theory]
    [InlineData("key:|\n", "yaml", "key:\n  |\n")]
    [InlineData("  - item|\n", "yaml", "  - item\n  |\n")]
    [InlineData("BEGIN|\n", "pascal", "BEGIN\n    |\n")]
    [InlineData("begin\n    x|", "pascal", "begin\n    x\n    |")]
    public Task Enter_indents_one_level_more_after_a_line_that_matches_the_increase_pattern(
        string marked,
        string language,
        string expected
    ) =>
        _ui.Run(async () =>
        {
            CodeLanguage codeLanguage = language == "yaml" ? YamlByIndentationRules : Pascal;
            await codeLanguage.Loaded;
            using EditorWindow window = MarkedText.Show(marked, codeLanguage);
            await window.TokensKnownAsync();

            window.Press(Key.Enter);

            MarkedText.Of(window).ShouldBe(expected);
        });

    [Fact]
    public Task Typing_a_line_that_matches_the_decrease_pattern_outdents_it_in_the_same_undo_step() =>
        _ui.Run(async () =>
        {
            await CodeLanguage.Json.Loaded;
            using EditorWindow window = MarkedText.Show("{\n    \"a\": 1,\n    |\n}", CodeLanguage.Json);
            await window.TokensKnownAsync();
            CodeDocument document = window.Editor.Document.ShouldNotBeNull();

            window.Type("}");
            MarkedText.Of(window).ShouldBe("{\n    \"a\": 1,\n}|\n}");

            document.Undo();
            document.Text.ShouldBe("{\n    \"a\": 1,\n    \n}");
        });

    [Fact]
    public Task The_decrease_pattern_applies_with_its_flags() =>
        _ui.Run(async () =>
        {
            await Pascal.Loaded;
            using EditorWindow window = MarkedText.Show("begin\n    x\n    En|", Pascal);

            window.Type("d");

            MarkedText.Of(window).ShouldBe("begin\n    x\nEnd|");
        });

    [Fact]
    public Task Indentation_that_runs_out_of_time_leaves_the_line_as_typed() =>
        _ui.Run(() =>
        {
            // The rules that a language loads limit the time of each match. The increase pattern backtracks on every
            // line above, and matching gives up as a whole, not line by line: here at once, as its limit is a
            // millisecond.
            LanguageConfiguration rules = LanguageConfiguration.Read(
                new Uri("avares://Darp.CodeEditor.Tests/Languages/backtracking.language-configuration.json")
            );
            IndentationRules indentation = rules.IndentationRules.ShouldNotBeNull();
            Regex increase = indentation.IncreaseIndentPattern;
            increase.MatchTimeout.ShouldBe(LanguageConfiguration.PatternTimeout);
            var language = new CodeLanguage("backtracking")
            {
                Loaded = Task.FromResult(
                    new LoadedLanguage(
                        null,
                        rules with
                        {
                            IndentationRules = indentation with
                            {
                                IncreaseIndentPattern = new Regex(
                                    increase.ToString(),
                                    increase.Options,
                                    TimeSpan.FromMilliseconds(1)
                                ),
                            },
                        }
                    )
                ),
            };
            string above = string.Concat(Enumerable.Repeat(new string('a', 29) + "!\n", 100));
            using EditorWindow window = MarkedText.Show(above + "    en|", language);

            window.Type("d");

            window.Editor.Document.ShouldNotBeNull().Text.ShouldBe(above + "    end");
        });

    [Theory]
    // In the indentation, back to the tab stop before the caret.
    [InlineData("    |alpha", "  |alpha")]
    [InlineData("   |alpha", "  |alpha")]
    [InlineData("  |  alpha", "|  alpha")]
    [InlineData("      |", "    |")]
    [InlineData("\t  |alpha", "\t|alpha")]
    [InlineData("\t\t|alpha", "\t|alpha")]
    // After it, one character.
    [InlineData("  a|lpha", "  |lpha")]
    [InlineData("  alpha  |", "  alpha |")]
    [InlineData("alpha\n|", "alpha|")]
    public Task Backspace_in_a_lines_indentation_deletes_back_to_the_tab_stop_before(string before, string after) =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show(before, CodeLanguage.PlainText);
            CodeDocument document = window.Editor.Document.ShouldNotBeNull();
            document.Indentation = before.Contains('\t') ? Indentation.Tabs(4) : Indentation.Spaces(2);

            window.Press(Key.Back);

            MarkedText.Of(window).ShouldBe(after);
        });

    [Fact]
    public Task Backspaces_in_the_indentation_are_one_undo_step() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show("    |alpha", CodeLanguage.PlainText);
            CodeDocument document = window.Editor.Document.ShouldNotBeNull();
            document.Indentation = Indentation.Spaces(2);

            window.Press(Key.Back);
            window.Press(Key.Back, KeyModifiers.Shift);
            MarkedText.Of(window).ShouldBe("|alpha");

            document.Undo();
            MarkedText.Of(window).ShouldBe("    |alpha");
        });

    [Fact]
    public Task Tab_with_a_whole_line_selected_indents_it_and_keeps_it_selected() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show("«alpha»\nbeta", CodeLanguage.PlainText);
            window.Editor.Document.ShouldNotBeNull().Indentation = Indentation.Spaces(2);

            window.Press(Key.Tab);
            MarkedText.Of(window).ShouldBe("«  alpha»\nbeta");

            window.Press(Key.Tab, KeyModifiers.Shift);
            MarkedText.Of(window).ShouldBe("«alpha»\nbeta");
        });

    [Theory]
    // Whitespace to the next tab stop from the selection's start.
    [InlineData("a«lph»a", "a |a")]
    [InlineData("«alph»a", "  |a")]
    [InlineData("al«pha»", "al  |")]
    public Task Tab_with_part_of_a_line_selected_replaces_it(string marked, string expected) =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show(marked, CodeLanguage.PlainText);
            window.Editor.Document.ShouldNotBeNull().Indentation = Indentation.Spaces(2);

            window.Press(Key.Tab);

            MarkedText.Of(window).ShouldBe(expected);
        });

    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Tab)]
    public Task Enter_and_Tab_change_nothing_in_a_long_lines_hidden_tail(Key key) =>
        _ui.Run(() =>
        {
            string line = new('a', VisibleText.LineLimit + 5);
            using EditorWindow window = MarkedText.Show(
                line.Insert(VisibleText.LineLimit + 2, "|"),
                CodeLanguage.PlainText
            );

            window.Press(key);

            window.Editor.Document.ShouldNotBeNull().Text.ShouldBe(line);
        });

    [Theory]
    [InlineData("«\nb»cd", "\ncd")]
    [InlineData("«\n»bcd", "\nbcd")]
    public Task Enter_replaces_a_selection_whose_lines_join_into_a_long_one(string marked, string expected) =>
        _ui.Run(() =>
        {
            string line = new('a', VisibleText.LineLimit);
            using EditorWindow window = MarkedText.Show(line + marked, CodeLanguage.PlainText);

            window.Press(Key.Enter);

            window.Editor.Document.ShouldNotBeNull().Text.ShouldBe(line + expected);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Enter_keeps_a_rectangle_selection_that_reaches_a_hidden_tail(bool caretOnTop) =>
        _ui.Run(() =>
        {
            string text = new string('a', VisibleText.LineLimit) + "\n" + new string('b', VisibleText.LineLimit + 10);
            using EditorWindow window = MarkedText.Show("|" + text, CodeLanguage.PlainText);
            TextArea textArea = EditorWindow.PartOf(window.Editor).TextArea;
            var top = new TextViewPosition(1, VisibleText.LineLimit + 1);
            var bottom = new TextViewPosition(2, VisibleText.LineLimit + 3);
            textArea.Caret.Position = caretOnTop ? top : bottom;
            textArea.Selection = caretOnTop
                ? new RectangleSelection(textArea, bottom, top)
                : new RectangleSelection(textArea, top, bottom);

            window.Press(Key.Enter);

            window.Editor.Document.ShouldNotBeNull().Text.ShouldBe(text);
        });

    [Fact]
    public Task Enter_keeps_a_rectangle_selection_with_a_hidden_tail_above_its_caret() =>
        _ui.Run(() =>
        {
            string text = new string('a', VisibleText.LineLimit + 10) + "\nbbb";
            using EditorWindow window = MarkedText.Show("|" + text, CodeLanguage.PlainText);
            TextArea textArea = EditorWindow.PartOf(window.Editor).TextArea;
            var caret = new TextViewPosition(2, 4, VisibleText.LineLimit + 4);
            textArea.Caret.Position = caret;
            textArea.Selection = new RectangleSelection(
                textArea,
                new TextViewPosition(1, VisibleText.LineLimit + 3),
                caret
            );

            window.Press(Key.Enter);

            window.Editor.Document.ShouldNotBeNull().Text.ShouldBe(text);
        });

    [Fact]
    public Task Enter_puts_no_new_line_into_read_only_text_after_a_rectangle_selection() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show(
                "abcd|efgh\n\tABCDEFGHIJKLMNOPQRSTUVWXYZ",
                CodeLanguage.PlainText
            );
            TextArea textArea = EditorWindow.PartOf(window.Editor).TextArea;
            var readOnly = new TextSegmentReadOnlySectionProvider<TextSegment>(textArea.Document);
            readOnly.Segments.Add(new TextSegment { StartOffset = 12, Length = 7 });
            textArea.ReadOnlySectionProvider = readOnly;
            window.Press(Key.Right, KeyModifiers.Alt | KeyModifiers.Shift);
            window.Press(Key.Down, KeyModifiers.Alt | KeyModifiers.Shift);

            window.Press(Key.Enter);

            window.Editor.Document.ShouldNotBeNull().Text.ShouldContain("CDEFGHI");
        });

    [Fact]
    public Task Enter_replaces_a_selection_around_read_only_text_and_keeps_that_text() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show("ab«cdefg»h\nz", CodeLanguage.PlainText);
            TextArea textArea = EditorWindow.PartOf(window.Editor).TextArea;
            var readOnly = new TextSegmentReadOnlySectionProvider<TextSegment>(textArea.Document);
            readOnly.Segments.Add(new TextSegment { StartOffset = 4, Length = 2 });
            textArea.ReadOnlySectionProvider = readOnly;

            window.Press(Key.Enter);

            window.Editor.Document.ShouldNotBeNull().Text.ShouldBe("ab\nefh\nz");
        });

    [Fact]
    public Task Enter_keeps_a_selection_in_a_long_lines_hidden_tail() =>
        _ui.Run(() =>
        {
            string line = new('a', VisibleText.LineLimit + 5);
            using EditorWindow window = MarkedText.Show(
                line.Insert(VisibleText.LineLimit + 3, "»").Insert(VisibleText.LineLimit + 1, "«"),
                CodeLanguage.PlainText
            );

            window.Press(Key.Enter);

            window.Editor.Document.ShouldNotBeNull().Text.ShouldBe(line);
        });

    [Theory]
    // To the next or the previous stop.
    [InlineData("«   a»", "«    a»", "«  a»")]
    // The selection follows the text, and its start stays where it was in the indentation.
    [InlineData("  «a\n  b»", "  «  a\n    b»", "«a\nb»")]
    public Task Tab_and_Shift_Tab_shift_selected_lines_by_tab_stops(
        string marked,
        string afterTab,
        string afterShiftTab
    ) =>
        _ui.Run(() =>
        {
            foreach (
                (Key key, KeyModifiers modifiers, string expected) in new[]
                {
                    (Key.Tab, KeyModifiers.None, afterTab),
                    (Key.Tab, KeyModifiers.Shift, afterShiftTab),
                }
            )
            {
                using EditorWindow window = MarkedText.Show(marked, CodeLanguage.PlainText);
                window.Editor.Document.ShouldNotBeNull().Indentation = Indentation.Spaces(2);

                window.Press(key, modifiers);

                MarkedText.Of(window).ShouldBe(expected);
            }
        });

    [Fact]
    public Task Tab_leaves_empty_lines_among_the_selected_ones_as_they_are() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show("«a\n\nb»", CodeLanguage.PlainText);
            window.Editor.Document.ShouldNotBeNull().Indentation = Indentation.Spaces(2);

            window.Press(Key.Tab);

            MarkedText.Of(window).ShouldBe("«  a\n\n  b»");
        });

    [Fact]
    public Task Tab_and_Shift_Tab_change_nothing_in_a_read_only_editor() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show("«  a\n  b»\nc", CodeLanguage.PlainText);
            window.Editor.IsReadOnly = true;

            window.Press(Key.Tab);
            window.Press(Key.Tab, KeyModifiers.Shift);

            MarkedText.Of(window).ShouldBe("«  a\n  b»\nc");
        });

    [Theory]
    [InlineData("    |alpha", "  |alpha")]
    [InlineData("   |alpha", "  |alpha")]
    [InlineData("   al|pha", "  al|pha")]
    [InlineData("al|pha", "al|pha")]
    public Task Shift_Tab_outdents_the_carets_line_to_the_tab_stop_before(string marked, string expected) =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show(marked, CodeLanguage.PlainText);
            window.Editor.Document.ShouldNotBeNull().Indentation = Indentation.Spaces(2);

            window.Press(Key.Tab, KeyModifiers.Shift);

            MarkedText.Of(window).ShouldBe(expected);
        });

    /// <summary>YAML with its indentation rules, which the built-in language leaves off, as VS Code's YAML extension does.</summary>
    private static CodeLanguage YamlByIndentationRules { get; } =
        new("yaml", CodeLanguage.Yaml.Grammar, CodeLanguage.Yaml.Configuration) { AutoIndent = AutoIndent.Full };

    /// <summary>A language with word brackets, and indentation patterns that ignore case.</summary>
    private static CodeLanguage Pascal { get; } =
        new(
            "pascal",
            configuration: new Uri("avares://Darp.CodeEditor.Tests/Languages/pascal.language-configuration.json")
        );

    /// <summary>How many spaces wide the editor draws the tab at the start of the document's second line.</summary>
    private static double TabWidth(CodeEditor editor)
    {
        TextView textView = EditorWindow.TextViewOf(editor);
        textView.EnsureVisualLines();
        double x = textView.GetVisualPosition(new TextViewPosition(2, 2), VisualYPosition.LineTop).X;
        return Math.Round(x / textView.WideSpaceWidth, 2);
    }
}
