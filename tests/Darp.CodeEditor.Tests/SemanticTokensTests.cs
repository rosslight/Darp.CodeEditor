using System.Text.Json;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Darp.CodeEditor.Editing;
using Darp.CodeEditor.Highlighting;
using Darp.CodeEditor.LanguageClient;
using Darp.CodeEditor.Loading;

namespace Darp.CodeEditor.Tests;

/// <summary>
/// A server's semantic tokens: in the theme's colors over the TextMate colors, asked for by the editors that show a
/// document, again after edits, and never on text that changed since they came.
/// </summary>
[Collection(UiFixture.Collection)]
public sealed class SemanticTokensTests(UiFixture ui)
{
    /// <summary>Light+'s own semantic color of the type "stringLiteral".</summary>
    private static readonly Color s_stringLiteral = Color.Parse("#A31515");

    /// <summary>Light+'s color of the scope "entity.name.type", which VS Code maps classes to.</summary>
    private static readonly Color s_class = Color.Parse("#267F99");

    /// <summary>Light+'s color of the scope "variable.other.constant", which VS Code maps read-only variables to.</summary>
    private static readonly Color s_readonlyVariable = Color.Parse("#0070C1");

    /// <summary>Light+'s color of the scope "variable", which VS Code maps variables to.</summary>
    private static readonly Color s_variable = Color.Parse("#001080");

    /// <summary>Light+'s text without a color of its own.</summary>
    private static readonly Color s_text = Color.Parse("#000000");

    /// <summary>One for all answers of a test, as a server has: another one drops the tokens before.</summary>
    private static readonly SemanticTokensLegend s_classLegend = new(["class"], []);

    /// <summary>The pause after the view shows lines without current tokens, before it asks for them.</summary>
    private static readonly TimeSpan s_afterScroll = TimeSpan.FromMilliseconds(100);

    /// <summary>The pause after the last edit, before the tokens are asked for again.</summary>
    private static readonly TimeSpan s_afterEdit = TimeSpan.FromMilliseconds(300);

    private readonly UiFixture _ui = ui;

    /// <summary>The semantic tokens a server offers: for ranges and the whole text, or the whole text only.</summary>
    public static TheoryData<string> Offers => ["range", "full"];

    [Theory]
    [MemberData(nameof(Offers))]
    public Task Tokens_color_text_by_the_themes_semantic_colors_and_its_colors_of_VS_Codes_scopes(string offer) =>
        _ui.Run(async () =>
        {
            var time = new ManualTime();
            var fake = new FakeServer("--semantic-tokens", offer);
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            string path = Path.Combine(AppContext.BaseDirectory, $"tokens-{offer}.txt");
            // Long words, so that each shows enough pixels of its color: the server names a token's type and modifiers.
            const string text = "stringLiteral_static class_deprecated variable_readonly variable_static plain_words";
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, text, path);
            using var window = await ShowServedAsync(document, time);

            (string Word, Color Color)[] words =
            [
                ("stringLiteral_static", s_stringLiteral),
                ("class_deprecated", s_class),
                ("variable_readonly", s_readonlyVariable),
                ("variable_static", s_variable),
                ("plain_words", s_text),
            ];
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return words.All(w => window.ColorAt(text.IndexOf(w.Word, StringComparison.Ordinal)) == w.Color);
            });
            foreach ((string word, Color color) in words)
            {
                var range = new TextRange(text.IndexOf(word, StringComparison.Ordinal), word.Length);
                window.RenderAndCountPixels(color, range).ShouldBeGreaterThan(10, word);
            }
            string uri = new Uri(path).AbsoluteUri;
            fake.LinesStartingWith("semanticTokens/")
                .ShouldAllBe(line =>
                    line == (offer == "range" ? $"semanticTokens/range {uri} 0-0" : $"semanticTokens/full {uri} all")
                );
        });

    [Fact]
    public Task Tokens_follow_typing_without_coloring_changed_text_and_are_asked_for_again() =>
        _ui.Run(async () =>
        {
            var time = new ManualTime();
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "class one\nclass two");
            using var window = await ShowServedAsync(document, time);
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorAt(0) == s_class && window.ColorAt(10) == s_class;
            });
            int requests = fake.LinesStartingWith("semanticTokens/").Count;
            using CodeDocument hold = server.CreateDocument(FakeServer.Commands, "hold-semantic-tokens");
            await fake.WaitForAsync("holding semantic tokens");

            // Inside the token on the first line; before the token on the second, a line break and a space.
            window.Editor.Selection = new TextSelection(2);
            window.Type("x");
            window.Editor.Selection = new TextSelection(11);
            window.Press(Key.Enter);
            window.Type(" ");
            window.Render();

            // "clxass one\n\n class two": the changed token goes, the moved one keeps its color.
            document.Text.ShouldBe("clxass one\n\n class two");
            window.ColorAt(0).ShouldBe(s_text);
            window.ColorAt(2).ShouldBe(s_text);
            window.ColorAt(12).ShouldBe(s_text);
            window.ColorAt(13).ShouldBe(s_class);
            window.ColorAt(17).ShouldBe(s_class);
            // The tokens are asked for again once the user pauses, and not before.
            Hovers.Pass(window, time, s_afterEdit - TimeSpan.FromMilliseconds(1));
            await CompletionTests.BarrierAsync(server, fake);
            fake.LinesStartingWith("semanticTokens/").Count.ShouldBe(requests);
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(1));
            await fake.WaitForAsync("semanticTokens/", requests + 1);

            // An edit outdates the request under way.
            window.Type("y");
            await fake.WaitForAsync("cancel ");
            Hovers.Pass(window, time, s_afterEdit);
            await fake.WaitForAsync("semanticTokens/", requests + 2);
        });

    [Fact]
    public Task A_document_shown_again_has_its_tokens_colors_before_the_server_answers_unless_its_text_changed() =>
        _ui.Run(async () =>
        {
            var time = new ManualTime();
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument first = server.CreateDocument(CodeLanguage.PlainText, "class one");
            using CodeDocument second = server.CreateDocument(CodeLanguage.PlainText, "class two");
            using var window = await ShowServedAsync(first, time);
            CodeEditor editor = window.Editor;
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorAt(0) == s_class;
            });
            using CodeDocument hold = server.CreateDocument(FakeServer.Commands, "hold-semantic-tokens");
            await fake.WaitForAsync("holding semantic tokens");

            // Back to the first document, as a tab control switches back to a tab, while the server answers nothing.
            editor.Document = second;
            window.Render();
            editor.Document = first;
            window.Render();
            window.ColorAt(0).ShouldBe(s_class);

            // Changed while another document shows: the tokens are about another text.
            editor.Document = second;
            window.Render();
            first.Text = "one class";
            editor.Document = first;
            window.Render();
            window.ColorAt(4).ShouldBe(s_text);
        });

    [Fact]
    public Task Scrolling_to_lines_without_tokens_asks_for_them() =>
        _ui.Run(async () =>
        {
            var time = new ManualTime();
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            string text = string.Concat(Enumerable.Range(0, 300).Select(i => $"class{i} class_static\n"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, text);
            using var window = await ShowServedAsync(document, time);
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorAt(text.IndexOf("class_static", StringComparison.Ordinal)) == s_class;
            });
            int last = text.LastIndexOf("class_static", StringComparison.Ordinal);
            window.ColorAt(last).ShouldBeNull();

            // The view shows the lines once laid out, and asks for their tokens after a pause, and not before.
            window.Editor.ScrollTo(new TextRange(last, 0));
            window.Layout();
            Hovers.Pass(window, time, s_afterScroll - TimeSpan.FromMilliseconds(1));
            await CompletionTests.BarrierAsync(server, fake);
            fake.LinesStartingWith("semanticTokens/range").ShouldNotContain(line => line.EndsWith("-300"));
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(1));

            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorAt(last) == s_class;
            });
            // The lines in view, which end with the last line of text and the empty one after it.
            fake.LinesStartingWith("semanticTokens/range").ShouldContain(line => line.EndsWith("-300"));
        });

    [Fact]
    public void A_line_keeps_at_most_one_token_per_character_of_its_shown_part()
    {
        var legend = new SemanticTokensLegend(["variable"], []);
        // Line 0: 100,000 tokens on its first character. Line 1: a token on each of its first 10,000 characters, most of
        // them in the hidden tail of a long line.
        IEnumerable<int> overlapping = Enumerable.Range(0, 100_000).SelectMany(_ => (int[])[0, 0, 1, 0, 0]);
        IEnumerable<int> wide = Enumerable
            .Range(0, 10_000)
            .SelectMany(i => (int[])[i == 0 ? 1 : 0, i == 0 ? 0 : 1, 1, 0, 0]);
        string json = $"{{ \"data\": [{string.Join(",", overlapping.Concat(wide))}] }}";

        SemanticTokenLines tokens = SemanticTokenLines.Read(JsonElement.Parse(json), legend, 0, 1);

        (tokens.Lines[0].Length / SemanticTokenLines.Stride).ShouldBe(1);
        (tokens.Lines[1].Length / SemanticTokenLines.Stride).ShouldBe(VisibleText.LineLimit);
    }

    [Fact]
    public Task Lines_that_join_keep_at_most_one_token_per_character_of_their_shown_part() =>
        _ui.Run(() =>
        {
            // 30 lines as long as the shown part, a token on each character.
            const int count = 30;
            const int width = VisibleText.LineLimit;
            string text = string.Join("\n", Enumerable.Repeat(new string('x', width), count));
            CodeDocument document = CodeDocument.Create(CodeLanguage.PlainText, text);
            var editor = new CodeEditor { Document = document };
            using var window = new EditorWindow(editor);
            SemanticHighlighter highlighter =
                editor.SemanticHighlighter ?? throw new InvalidOperationException("The editor shows no document.");
            int[] line = [.. Enumerable.Range(0, width).SelectMany(column => (int[])[column, 1, 0, 0])];
            var legend = new SemanticTokensLegend(["variable"], []);
            highlighter.Show(
                SemanticHighlighter.Prepare(new SemanticTokenLines(legend, 0, [.. Enumerable.Repeat(line, count)]), 0)
            );

            // Each line joins the first, as Delete at its end does.
            for (int i = 1; i < count; i++)
                document.Replace(new TextRange(i * width, 1), "");

            // Moved past the shown part, the tokens of the joined lines went.
            IReadOnlyList<int> kept = highlighter.TokensOf(0);
            kept.Count.ShouldBe(line.Length);
            kept.Where((_, i) => i % SemanticTokenLines.Stride == 0).Max().ShouldBe(width - 1);
        });

    [Fact]
    public Task A_line_draws_at_most_250_tokens_in_their_colors() =>
        _ui.Run(() =>
        {
            // A token on each character, of two types in two colors that take turns: a run of text each.
            const int width = VisibleText.LineLimit;
            CodeDocument document = CodeDocument.Create(CodeLanguage.PlainText, new string('x', width));
            var editor = new CodeEditor { Document = document };
            using var window = new EditorWindow(editor);
            SemanticHighlighter highlighter =
                editor.SemanticHighlighter ?? throw new InvalidOperationException("The editor shows no document.");
            int[] line = [.. Enumerable.Range(0, width).SelectMany(column => (int[])[column, 1, column % 2, 0])];
            var legend = new SemanticTokensLegend(["class", "variable"], []);

            highlighter.Show(SemanticHighlighter.Prepare(new SemanticTokenLines(legend, 0, [line]), 0));
            window.Render();

            // The colored tokens, and the rest of the line in its TextMate color: each run costs the layout.
            int runs = window.TextView.VisualLines[0].TextLines.Sum(row => row.TextRuns.Count);
            runs.ShouldBeGreaterThanOrEqualTo(SemanticHighlighter.MaxColoredTokens);
            runs.ShouldBeLessThanOrEqualTo(SemanticHighlighter.MaxColoredTokens + 3);
        });

    [Fact]
    public async Task Token_colors_cost_nothing_for_modifiers_no_selector_names_or_types_past_the_first_1000()
    {
        ColorThemeFile theme = (await CodeEditorColorTheme.LightPlus.Loaded).ShouldNotBeNull();
        // Modifiers that no selector names, and more types than are colored, as a server may choose them.
        string[] types = [.. Enumerable.Range(0, 100_000).Select(i => i == 0 ? "variable" : $"type{i}")];
        string[] modifiers = ["readonly", .. Enumerable.Range(1, 31).Select(i => $"modifier{i}")];
        var styles = new SemanticTokenStyles(theme, "plaintext", new SemanticTokensLegend(types, modifiers));
        IBrush? readOnly = styles.Foreground(0, 1);

        int others = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 1; i < 100_000; i++)
        {
            if (styles.Foreground(0, 1 | (i << 1)) != readOnly)
                others++;
            if (styles.Foreground(SemanticTokenStyles.MaxTypes + i, 0) is not null)
                others++;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // A color looked up for each combination took about 100 bytes each.
        allocated.ShouldBeLessThan(100_000);
        others.ShouldBe(0);
        readOnly.ShouldNotBeNull();
    }

    [Fact]
    public void Removed_text_is_read_back_to_its_last_line_break_within_the_shown_part()
    {
        // A line break and a hidden tail of ten million characters, as when they are deleted.
        var removed = new StringTextSource("ab\n" + new string('x', 10_000_000));

        SemanticHighlighter.ShownLastLineLength(removed).ShouldBe(VisibleText.LineLimit);
        SemanticHighlighter.ShownLastLineLength(new StringTextSource("ab\ncd")).ShouldBe(2);
        SemanticHighlighter.ShownLastLineLength(new StringTextSource("ab\r\n")).ShouldBe(0);
        SemanticHighlighter.ShownLastLineLength(new StringTextSource("abc")).ShouldBe(3);
    }

    [Fact]
    public Task Only_editors_that_show_a_document_ask_for_its_tokens_and_hover() =>
        _ui.Run(async () =>
        {
            var time = new ManualTime();
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            string hiddenPath = Path.Combine(AppContext.BaseDirectory, "hidden.txt");
            string shownPath = Path.Combine(AppContext.BaseDirectory, "shown.txt");
            using CodeDocument hidden = server.CreateDocument(CodeLanguage.PlainText, "class hidden", hiddenPath);
            using CodeDocument withoutWindow = server.CreateDocument(CodeLanguage.PlainText, "class alone");
            using CodeDocument shown = server.CreateDocument(CodeLanguage.PlainText, "class shown", shownPath);
            Task served = ServedAsync(shown);
            await Wait.UntilAsync(() => hidden.Diagnostics.Count == 1 && withoutWindow.Diagnostics.Count == 1);
            // An editor out of the visual tree shows nothing.
            var detached = new CodeEditor { Document = withoutWindow };
            await served;

            using var window = new EditorWindow(new CodeEditor { Document = shown });
            Hovers.Pass(window, time, s_afterScroll);

            await fake.WaitForAsync("semanticTokens/");
            // The server reads in order: a request about another document, sent before, would be in the log by now.
            fake.LinesStartingWith("semanticTokens/")
                .ShouldAllBe(line => line.Contains(new Uri(shownPath).AbsoluteUri));
            fake.LinesStartingWith("hover ").ShouldBeEmpty();
            GC.KeepAlive(detached);
        });

    [Fact]
    public Task A_server_that_starts_and_its_first_answer_build_only_the_lines_whose_colors_change() =>
        _ui.Run(async () =>
        {
            var time = new ManualTime();
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            // Without a color for "plain": its line has tokens that change nothing.
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "plain\n\nclass one\nplain");
            Task served = ServedAsync(document);
            using var window = new EditorWindow(new CodeEditor { Document = document });
            VisualLine[] shown = [.. window.TextView.VisualLines];

            await served;
            await EditorWindow.RunPostedJobsAsync();
            window.Layout();
            window.TextView.VisualLines.ShouldBe(shown);

            Hovers.Pass(window, time, s_afterScroll);
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorAt(7) == s_class;
            });
            window.TextView.VisualLines.Select((line, i) => line == shown[i]).ShouldBe([true, true, false, true]);
        });

    [Fact]
    public Task An_answer_that_comes_while_a_line_waits_for_the_next_layout_colors_the_others_too() =>
        _ui.Run(() =>
        {
            CodeDocument document = CodeDocument.Create(CodeLanguage.PlainText, "class one\nclass two\nclass six");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            window.TextView.Redraw(window.TextView.VisualLines[0]);
            window.TextView.VisualLinesValid.ShouldBeFalse();

            int[] line = [0, 5, 0, 0];
            Show(window, s_classLegend, line, line, line);

            window.ColorAt(0).ShouldBe(s_class);
            window.ColorAt(10).ShouldBe(s_class);
            window.ColorAt(20).ShouldBe(s_class);
        });

    [Fact]
    public Task Tokens_build_a_line_again_only_when_one_has_another_color_than_the_grammar_gave_its_text() =>
        _ui.Run(async () =>
        {
            CodeDocument document = CodeDocument.Create(
                CodeLanguage.Json,
                "[\"x\", \"y\", true,\n\"x\", \"y\", true,\n\"x\", \"y\",\n\"long text\"]"
            );
            // A clock that stands still: no line runs out of time and gets its colors later.
            using var window = new EditorWindow(
                new CodeEditor { GrammarClock = new ManualTime(), Document = document }
            );
            await Wait.UntilAsync(() =>
            {
                window.Layout();
                return window.ColorAt(1) is { } color && color != s_text;
            });
            int constant = document.Text.LastIndexOf("true", StringComparison.Ordinal);
            window.ColorAt(constant).ShouldNotBe(window.ColorAt(1));
            VisualLine[] shown = [.. window.TextView.VisualLines];

            // On the strings; then on the constant too; then two in one string; then two there, the second of a class.
            Show(
                window,
                new SemanticTokensLegend(["string", "class"], []),
                [1, 3, 0, 0, 6, 3, 0, 0],
                [0, 3, 0, 0, 5, 3, 0, 0, 10, 4, 0, 0],
                [0, 2, 0, 0, 2, 1, 0, 0, 5, 3, 0, 0],
                [1, 3, 0, 0, 4, 3, 1, 0]
            );

            window.TextView.VisualLines.Select((line, i) => line == shown[i]).ShouldBe([true, false, true, false]);
            window.ColorAt(document.Text.IndexOf("long", StringComparison.Ordinal) + 3).ShouldBe(s_class);
            window.ColorAt(constant).ShouldBe(window.ColorAt(1));
        });

    [Fact]
    public Task Tokens_that_go_take_their_colors_along() =>
        _ui.Run(() =>
        {
            CodeDocument document = CodeDocument.Create(CodeLanguage.PlainText, "class one");
            using var window = new EditorWindow(new CodeEditor { Document = document });

            Show(window, s_classLegend, [0, 5, 0, 0]);
            window.ColorAt(0).ShouldBe(s_class);
            int[] none = [];
            Show(window, s_classLegend, none);

            window.ColorAt(0).ShouldBe(s_text);
        });

    [Fact]
    public Task An_answer_of_another_server_takes_the_colors_of_the_old_one_also_from_lines_it_does_not_cover() =>
        _ui.Run(() =>
        {
            CodeDocument document = CodeDocument.Create(CodeLanguage.PlainText, "class one\nclass two");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            int[] line = [0, 5, 0, 0];
            Show(window, s_classLegend, line, line);
            window.ColorAt(10).ShouldBe(s_class);

            Show(window, new SemanticTokensLegend(["variable"], []), line);

            window.ColorAt(0).ShouldBe(s_variable);
            window.ColorAt(10).ShouldBe(s_text);
        });

    [Fact]
    public Task An_answer_before_the_layout_of_a_scroll_colors_the_line_scrolled_to() =>
        _ui.Run(() =>
        {
            string text = string.Join('\n', Enumerable.Repeat("class", 300));
            CodeDocument document = CodeDocument.Create(CodeLanguage.PlainText, text);
            using var window = new EditorWindow(new CodeEditor { Document = document });
            int[] line = [0, 5, 0, 0];
            int[] none = [];

            // Both for the first answer and for one that follows, the scroll builds its target before the layout.
            foreach (
                (int target, int[] tokens, Color color) in ((int, int[], Color)[])
                    [(200, line, s_class), (100, none, s_text)]
            )
            {
                window.Editor.ScrollTo(new TextRange(target * 6, 0));
                Show(window, s_classLegend, [.. Enumerable.Repeat(tokens, 300)]);

                window.TextView.GetVisualLine(target + 1).ShouldNotBeNull();
                window
                    .TextView.VisualLines.Select(shown => window.ColorAt(shown.StartOffset))
                    .ShouldAllBe(c => c == color);
            }
        });

    /// <summary>Shows an answer with tokens of <paramref name="legend"/> for each line, and lays out.</summary>
    private static void Show(EditorWindow window, SemanticTokensLegend legend, params int[][] lines)
    {
        window.Editor.SemanticHighlighter!.Show(
            SemanticHighlighter.Prepare(new SemanticTokenLines(legend, 0, lines), 0)
        );
        window.Layout();
    }

    /// <summary>
    /// Shows <paramref name="document"/> once its server serves it, and lets the pause pass after which the view asks
    /// for the tokens of its lines.
    /// </summary>
    private static async Task<EditorWindow> ShowServedAsync(CodeDocument document, ManualTime time)
    {
        await ServedAsync(document);
        var window = new EditorWindow(new CodeEditor { Document = document });
        Hovers.Pass(window, time, s_afterScroll);
        return window;
    }

    /// <summary>
    /// Completes once the editors have heard that the server serves <paramref name="document"/>, which it opens after
    /// its start: from then on, the views ask it for tokens. To be called before it does.
    /// </summary>
    private static Task ServedAsync(CodeDocument document)
    {
        var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        document.LanguageFeaturesChanged += (_, _) => told.TrySetResult();
        return Wait.ForAsync(told.Task);
    }
}
