using Avalonia.Media;
using AvaloniaEdit.Rendering;
using Darp.CodeEditor.Highlighting;
using Darp.CodeEditor.Loading;
using TextMateSharp.Internal.Grammars;
using TextMateSharp.Internal.Types;

namespace Darp.CodeEditor.Tests;

/// <summary>Background TextMate highlighting: the lessons of the prototype, and colors in the frames that show text.</summary>
[Collection(UiFixture.Collection)]
public sealed class HighlightingTests(UiFixture ui)
{
    /// <summary>Light+ colors of JSON, and of the test grammar's keywords.</summary>
    private static readonly Color s_comment = Color.Parse("#008000");
    private static readonly Color s_string = Color.Parse("#A31515");
    private static readonly Color s_propertyName = Color.Parse("#0451A5");
    private static readonly Color s_number = Color.Parse("#098658");
    private static readonly Color s_keyword = Color.Parse("#0000FF");

    /// <summary>The Light+ color of text that the grammar finds invalid.</summary>
    private static readonly Color s_invalid = Color.Parse("#CD3131");

    /// <summary>The Light+ color of XML's tag names and YAML's keys.</summary>
    private static readonly Color s_tag = Color.Parse("#800000");

    /// <summary>The Dark+ color of JSON's property names.</summary>
    private static readonly Color s_darkPropertyName = Color.Parse("#9CDCFE");

    private readonly UiFixture _ui = ui;

    [Fact]
    public Task Tokens_that_come_for_lines_below_the_view_leave_the_visible_lines_as_they_are() =>
        _ui.Run(async () =>
        {
            CodeDocument document = CodeDocument.Create(CodeLanguage.Json, Texts.Json(500));
            var editor = new CodeEditor { GrammarClock = new ManualTime(), Document = document };
            using var window = new EditorWindow(editor);
            BackgroundTextMateHighlighter highlighter = window
                .TextView.LineTransformers.OfType<BackgroundTextMateHighlighter>()
                .Single();
            await Wait.UntilAsync(() => highlighter.Grammar is not null);
            await EditorWindow.RunPostedJobsAsync();
            window.Editor.Document = CodeDocument.Create(CodeLanguage.Json, Texts.Json(400));
            highlighter = window.TextView.LineTransformers.OfType<BackgroundTextMateHighlighter>().Single();
            // A clock that stands still: the first layout colors every line in view.
            highlighter.FrameClock = new ManualTime();
            window.Window.UpdateLayout();
            VisualLine[] first = [.. window.TextView.VisualLines];
            int below = first[^1].LastDocumentLine.LineNumber + 1;
            highlighter.TokensOf(below).ShouldBeNull();

            await Wait.UntilAsync(() => highlighter.TokensOf(below) is not null);
            window.Layout();

            window.TextView.VisualLines.ShouldBe(first);
        });

    [Fact]
    public async Task Tokenizing_stops_once_the_text_changed()
    {
        TextMateGrammar grammar = await JsonGrammar();
        using var changed = new CancellationTokenSource();
        changed.Cancel();

        LineResult[] done = BackgroundTextMateHighlighter.Tokenize(
            grammar,
            null,
            ["{", "  \"a\": 1", "}"],
            changed.Token
        );

        // Not covered: a change in the middle of a run, which would need a test that depends on timing.
        done.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_line_that_runs_out_of_time_stays_uncolored_and_the_next_starts_from_the_start_of_the_grammar()
    {
        TextMateGrammar grammar = await JsonGrammar();

        LineResult[] lines = BackgroundTextMateHighlighter.Tokenize(
            grammar,
            null,
            ["{", SlowLine, "  \"after\": 2"],
            TestContext.Current.CancellationToken
        );

        lines[1].ShouldBe(new LineResult(null, null));
        // In the object, the key would be a property name; from the start of the grammar, it is a string.
        HashSet<Color> after = Colors(grammar, lines[2]);
        after.ShouldContain(s_string);
        after.ShouldContain(s_number);
        after.ShouldNotContain(s_propertyName);
    }

    [Fact]
    public Task A_long_line_that_tokenizes_in_time_passes_its_state_on() =>
        _ui.Run(async () =>
        {
            CodeDocument document = CodeDocument.Create(
                CodeLanguage.Json,
                $"{{\n  \"before\": 1,\n{LongStringLine},\n  \"after\": 2\n}}"
            );
            // The background's clock stands still: every line tokenizes in time, however slow the machine.
            using var window = new EditorWindow(
                new CodeEditor { GrammarClock = new ManualTime(), Document = document }
            );

            // The UI thread leaves the long line to the background, and colors the next one from a guess first.
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(4).Contains(s_propertyName);
            });

            window.ColorsOfLine(3).ShouldContain(s_propertyName);
            window.ColorsOfLine(3).ShouldContain(s_string);
        });

    [Fact]
    public Task A_cold_grammar_whose_first_lines_run_out_of_time_still_colors_them() =>
        _ui.Run(async () =>
        {
            CodeDocument document = CodeDocument.Create(CodeLanguage.Json, "{ \"first\": 1,\n  \"second\": 2\n}");
            // The background's first lines each take a second, as warming up a grammar can on a slow machine.
            using var window = new EditorWindow(
                new CodeEditor { GrammarClock = new SlowStartClock(readings: 10), Document = document }
            );

            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(1).Contains(s_propertyName)
                    && window.ColorsOfLine(2).Contains(s_propertyName);
            });
        });

    /// <summary>The languages of a new editor's first frames.</summary>
    public static TheoryData<string> FirstFrameLanguages => ["json", "yaml"];

    [Theory]
    [MemberData(nameof(FirstFrameLanguages))]
    public Task A_new_editor_of_5000_lines_shows_syntax_colors_in_its_pixels(string language) =>
        _ui.Run(async () =>
        {
            (CodeLanguage codeLanguage, string text, string key, Color syntax) =
                language == "json"
                    ? (CodeLanguage.Json, Texts.Json(5000), "\"key", s_propertyName)
                    : (CodeLanguage.Yaml, Texts.Yaml(5000), "key", s_tag);
            using var window = new EditorWindow(new CodeEditor { Document = CodeDocument.Create(codeLanguage, text) });

            // Every visible line with a key shows it in the key's color, and the frame has it in its pixels: some
            // glyphs' worth, as anti-aliasing blends the edges of the rest.
            await Wait.UntilAsync(() => window.RenderAndCountPixels(syntax) > 100 && EveryLineShows(key, syntax));

            bool EveryLineShows(string part, Color color) =>
                window.TextView.VisualLines.All(line =>
                    !window.TextView.Document.GetText(line.FirstDocumentLine).Contains(part, StringComparison.Ordinal)
                    || window.ColorsOfLine(line.FirstDocumentLine.LineNumber).Contains(color)
                );
        });

    /// <summary>
    /// Lines of 20,000 characters: a JSON string, which tokenizes in about a millisecond, and an array, which takes
    /// seconds and runs out of the background's time.
    /// </summary>
    public static TheoryData<string> LongValues => ["string", "array"];

    [Theory]
    [MemberData(nameof(LongValues))]
    public Task Typing_on_a_line_of_20000_characters_edits_it_and_colors_it_by_its_time(string kind) =>
        _ui.Run(async () =>
        {
            string value =
                kind == "string"
                    ? "\"" + new string('x', 20_000) + "\""
                    : "[" + string.Concat(Enumerable.Repeat("1, ", 6_666)) + "1]";
            CodeDocument document = CodeDocument.Create(
                CodeLanguage.Json,
                $"{{\n  \"long\": {value},\n  \"after\": 1\n}}"
            );
            // The string tokenizes in time on any machine: the background's clock stands still for it. The array runs
            // out of time for real: it takes seconds.
            using var window = new EditorWindow(
                new CodeEditor
                {
                    GrammarClock = kind == "string" ? new ManualTime() : TimeProvider.System,
                    Document = document,
                }
            );
            // Near the line's start: the editor edits and draws only the first 3,000 characters of a longer line.
            window.Editor.Selection = new TextSelection(document.CurrentSnapshot.GetOffset(new TextPosition(2, 100)));

            window.Type("1, ");

            document.CurrentSnapshot.GetText(new TextRange(window.Editor.Selection.Caret - 3, 3)).ShouldBe("1, ");
            // A line that tokenizes in time passes its state on; the next line after one that runs out of time starts
            // from the start of the grammar, where its key is a string.
            Color after = kind == "string" ? s_propertyName : s_string;
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(3).Contains(after);
            });
            if (kind == "string")
                window.ColorsOfLine(2).ShouldContain(s_string);
            else
                window.ColorsOfLine(2).ShouldBe([Avalonia.Media.Colors.Black]);
        });

    [Fact]
    public Task The_first_lines_that_come_into_view_are_colored_without_waiting_for_the_background() =>
        _ui.Run(async () =>
        {
            CodeDocument document = CodeDocument.Create(CodeLanguage.Json, Texts.Json(5000));
            // The background's clock stands still: the lines it tokenizes first do not run out of time.
            using var window = new EditorWindow(
                new CodeEditor { GrammarClock = new ManualTime(), Document = document }
            );
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(2).Contains(s_propertyName);
            });
            TextSnapshot text = document.CurrentSnapshot;
            // A clock that stands still: the UI thread's budget does not run out, however slow the machine.
            HighlighterOf(window).FrameClock = new ManualTime();

            window.Editor.ScrollTo(new TextRange(text.GetOffset(new TextPosition(4000, 1)), 0));
            // A layout without the dispatcher's jobs: the background's results cannot arrive in between.
            window.Window.UpdateLayout();

            int top = window.TextView.VisualLines[0].FirstDocumentLine.LineNumber;
            top.ShouldBeGreaterThan(3900);
            // Without the lines above, the line starts from the start of the grammar: its key is colored as a string.
            window.ColorsOfLine(top + 1).ShouldContain(s_string);
        });

    [Fact]
    public Task A_line_that_overruns_the_UI_threads_budget_leaves_it_tokenizing_the_others() =>
        _ui.Run(async () =>
        {
            var language = new CodeLanguage(
                "backtracking",
                new Uri("avares://Darp.CodeEditor.Tests/Languages/backtracking.tmLanguage.json")
            );
            // One regex search on line 4,000 runs for tens of milliseconds: TextMate cannot stop inside it. The
            // background tokenizes the lines near the view only, so it has not been there.
            string text = string.Join(
                '\n',
                Enumerable.Range(1, 5000).Select(i => i == 4000 ? new string('a', 22) : "key")
            );
            CodeDocument document = CodeDocument.Create(language, text);
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(2).Contains(s_keyword);
            });
            // The UI thread's clock stands still, except while the view builds line 4,000: there the search takes a
            // second, whatever it takes on this machine.
            var clock = new SlowLineClock(4000);
            clock.Watch(window.TextView);
            HighlighterOf(window).FrameClock = clock;

            window.Editor.ScrollTo(new TextRange(document.CurrentSnapshot.GetOffset(new TextPosition(4000, 1)), 0));
            // Layout passes without the dispatcher's jobs, so without the background's results. The pass that reaches
            // line 4,000 overruns its budget and ends there.
            window.Window.UpdateLayout();
            window.ColorsOfLine(4001).ShouldBe([Avalonia.Media.Colors.Black]);

            // The next pass leaves line 4,000 to the background, and goes on below.
            window.TextView.Redraw();
            window.Window.UpdateLayout();
            window.ColorsOfLine(4001).ShouldContain(s_keyword);
        });

    [Fact]
    public Task A_document_shown_while_the_previous_ones_grammar_loads_keeps_its_own_colors() =>
        _ui.Run(async () =>
        {
            await LoadedAsync(CodeLanguage.Json);
            var loads = new HeldScheduler();
            // The background's clock stands still: the first lines do not run out of time, however slow the machine.
            var editor = new CodeEditor
            {
                GrammarClock = new ManualTime(),
                BackgroundScheduler = loads,
                Document = CodeDocument.Create(CodeLanguage.Json, Texts.Json(100)),
            };
            loads.Hold();
            using var window = new EditorWindow(editor);
            // JSON's grammar loads in the background, held: its result is still to come.
            loads.Held.ShouldBe(1);
            loads.StopHolding();

            editor.Document = CodeDocument.Create(CodeLanguage.Yaml, Texts.Yaml(100));
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(1).Contains(s_tag);
            });
            // JSON's load ends after YAML's colors showed, and its result comes then.
            await loads.ReleaseAndWaitAsync();
            await EditorWindow.RunPostedJobsAsync();

            window.Render();
            window.ColorsOfLine(1).ShouldContain(s_tag);
        });

    [Fact]
    public Task A_document_of_a_language_the_editor_showed_before_is_colored_in_the_first_layout_after_the_switch() =>
        _ui.Run(async () =>
        {
            CodeDocument json = CodeDocument.Create(CodeLanguage.Json, Texts.Json(100));
            CodeDocument yaml = CodeDocument.Create(CodeLanguage.Yaml, Texts.Yaml(100));
            var editor = new CodeEditor { GrammarClock = new ManualTime(), Document = json };
            using var window = new EditorWindow(editor);
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(2).Contains(s_propertyName);
            });
            editor.Document = yaml;
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(1).Contains(s_tag);
            });

            // Back to JSON, as a tab control switches back to a tab.
            editor.Document = json;
            // A clock that stands still: the UI thread's budget does not run out, however slow the machine.
            HighlighterOf(window).FrameClock = new ManualTime();
            // A layout without the dispatcher's jobs: nothing loaded in the background can arrive in between.
            window.Window.UpdateLayout();

            window.ColorsOfLine(2).ShouldContain(s_propertyName);
        });

    [Fact]
    public Task A_theme_set_while_the_grammar_loads_keeps_its_own_colors() =>
        _ui.Run(async () =>
        {
            await LoadedAsync(CodeLanguage.Json);
            var loads = new HeldScheduler();
            var editor = new CodeEditor
            {
                BackgroundScheduler = loads,
                Document = CodeDocument.Create(CodeLanguage.Json, Texts.Json(100)),
            };
            loads.Hold();
            using var window = new EditorWindow(editor);
            // The grammar loads with Light+ in the background, held: its result is still to come.
            loads.Held.ShouldBe(1);
            loads.StopHolding();

            editor.ColorTheme = CodeEditorColorTheme.DarkPlus;
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(2).Contains(s_darkPropertyName);
            });
            // The load with Light+ ends after Dark+'s colors showed, and its result comes then.
            await loads.ReleaseAndWaitAsync();
            await EditorWindow.RunPostedJobsAsync();

            window.Render();
            window.ColorsOfLine(2).ShouldContain(s_darkPropertyName);
            window.ColorsOfLine(2).ShouldNotContain(s_propertyName);
        });

    [Fact]
    public Task An_xml_document_shows_its_tags_and_comments_in_their_colors() =>
        _ui.Run(async () =>
        {
            CodeDocument document = CodeDocument.Create(CodeLanguage.Xml, "<root a=\"v\">\n  <!-- note -->\n</root>");
            using var window = new EditorWindow(new CodeEditor { Document = document });

            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(1).Contains(s_tag) && window.ColorsOfLine(2).Contains(s_comment);
            });
        });

    [Fact]
    public Task An_edit_that_changes_the_state_at_a_lines_end_recolors_the_lines_below() =>
        _ui.Run(async () =>
        {
            CodeDocument document = CodeDocument.Create(CodeLanguage.Json, Texts.Json(100));
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(20).Contains(s_propertyName);
            });

            document.Replace(new TextRange(document.CurrentSnapshot.GetOffset(new TextPosition(2, 1)), 0), "/*");
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(20).SetEquals([s_comment]);
            });

            document.Undo();
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(20).Contains(s_propertyName);
            });
        });

    [Fact]
    public Task Typing_inside_a_long_string_builds_its_line_once() =>
        _ui.Run(async () =>
        {
            CodeDocument document = CodeDocument.Create(
                CodeLanguage.Json,
                $"{{\n{StringLineShownInFull},\n  \"after\": 2\n}}"
            );
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(3).Contains(s_propertyName);
            });
            BackgroundTextMateHighlighter highlighter = window
                .TextView.LineTransformers.OfType<BackgroundTextMateHighlighter>()
                .Single();
            var builds = new BuildCounter(lineNumber: 2);
            window.TextView.LineTransformers.Add(builds);
            window.Editor.Selection = new TextSelection(document.CurrentSnapshot.GetOffset(new TextPosition(2, 100)));
            window.Render();
            int before = builds.Count;

            // Typing builds the line to place the caret. Without the dispatcher's jobs, the background's tokens for the
            // typed line come later.
            EditorWindow.PartOf(window.Editor).TextArea.PerformTextInput("x");
            window.Window.UpdateLayout();
            int[]? moved = highlighter.TokensOf(2);
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return highlighter.TokensOf(2) != moved;
            });
            window.Render();

            // They are the tokens from before, moved with the typed character, so the line is not built again.
            highlighter.TokensOf(2).ShouldBe(moved);
            (builds.Count - before).ShouldBe(1);
        });

    [Fact]
    public Task Typing_a_quote_that_ends_a_long_string_recolors_its_line() =>
        _ui.Run(async () =>
        {
            CodeDocument document = CodeDocument.Create(
                CodeLanguage.Json,
                $"{{\n{StringLineShownInFull},\n  \"after\": 2\n}}"
            );
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(3).Contains(s_propertyName);
            });
            // Ten characters before the string's end: TextMate searches once per character of invalid text, and the
            // rest of a longer string would run out of the background's time.
            int end = document.CurrentSnapshot.GetOffset(new TextPosition(2, StringLineShownInFull.Length));
            window.Editor.Selection = new TextSelection(end - 10);

            window.Type("\"");

            // The rest of the old string follows the end of the value, where JSON expects a comma.
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(2).Contains(s_invalid);
            });
        });

    [Fact]
    public Task A_line_that_the_app_lays_out_while_the_text_changes_shows_the_new_colors() =>
        _ui.Run(async () =>
        {
            CodeDocument document = CodeDocument.Create(CodeLanguage.Json, "{\n  \"a\": 1,\n  \"b\": 2\n}");
            var editor = new CodeEditor { Document = document };
            using var window = new EditorWindow(editor);
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorsOfLine(2).Contains(s_number);
            });
            // The number selected, and an app that scrolls to the selection when it changes, which lays out its line.
            int number = document.CurrentSnapshot.GetOffset(new TextPosition(2, 8));
            editor.Selection = new TextSelection(number, number + 1);
            editor.PropertyChanged += (_, e) =>
            {
                if (e.Property == CodeEditor.SelectionProperty)
                    editor.ScrollTo(editor.Selection.Range);
            };

            // A space at the line's start, which moves the selection while the text changes.
            document.Replace(new TextRange(number - 7, 0), " ");

            await Wait.UntilAsync(() =>
            {
                window.Render();
                return window.ColorAt(number + 1) == s_number;
            });
        });

    /// <summary>
    /// A property of 2,000 characters whose value is one string: the editor shows it in full, and the UI thread leaves
    /// it to the background.
    /// </summary>
    private static string StringLineShownInFull { get; } = $"  \"long\": \"{new string('x', 2_000)}\"";

    /// <summary>A property of 20,000 characters whose value is one string: it tokenizes in about a millisecond.</summary>
    private static string LongStringLine { get; } = $"  \"long\": \"{new string('x', 20_000)}\"";

    /// <summary>A property of 20,000 characters whose value is an array: tokenizing it takes seconds.</summary>
    private static string SlowLine { get; } = "  \"slow\": [" + string.Concat(Enumerable.Repeat("1, ", 6_666)) + "1],";

    private static BackgroundTextMateHighlighter HighlighterOf(EditorWindow window) =>
        window.TextView.LineTransformers.OfType<BackgroundTextMateHighlighter>().Single();

    /// <summary>
    /// Waits until <paramref name="language"/> and Light+ are read, so that an editor shown next starts loading the
    /// grammar with the theme at once.
    /// </summary>
    private static async Task LoadedAsync(CodeLanguage language)
    {
        await language.Loaded;
        await CodeEditorColorTheme.LightPlus.Loaded;
    }

    private static async Task<TextMateGrammar> JsonGrammar()
    {
        IRawGrammar grammar = (await CodeLanguage.Json.Loaded).Grammar.ShouldNotBeNull();
        ColorThemeFile theme = (await CodeEditorColorTheme.LightPlus.Loaded).ShouldNotBeNull();
        return TextMateGrammar.Load(theme, grammar);
    }

    /// <summary>The colors of a tokenized line, as the editor shows them.</summary>
    private static HashSet<Color> Colors(TextMateGrammar grammar, LineResult line)
    {
        int[] tokens = line.Tokens.ShouldNotBeNull();
        var colors = new HashSet<Color>();
        for (int i = 1; i < tokens.Length; i += 2)
        {
            if (grammar.Brushes[EncodedTokenAttributes.GetForeground(tokens[i])] is ISolidColorBrush brush)
                colors.Add(brush.Color);
        }
        return colors;
    }

    /// <summary>
    /// A clock that stands still, except while a text view builds the visual line of one document line: there, each
    /// reading finds it a second further on.
    /// </summary>
    private sealed class SlowLineClock(int lineNumber) : TimeProvider
    {
        private readonly int _lineNumber = lineNumber;
        private long _now;
        private bool _building;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            long now = _now;
            if (_building)
                _now += TimeSpan.TicksPerSecond;
            return now;
        }

        /// <summary>Follows the lines that <paramref name="textView"/> builds, before and after its transformers.</summary>
        public void Watch(TextView textView)
        {
            textView.LineTransformers.Insert(0, new LineWatch(line => _building = line == _lineNumber));
            textView.LineTransformers.Add(new LineWatch(_ => _building = false));
        }

        private sealed class LineWatch(Action<int> building) : IVisualLineTransformer
        {
            private readonly Action<int> _building = building;

            public void Transform(ITextRunConstructionContext context, IList<VisualLineElement> elements) =>
                _building(context.VisualLine.FirstDocumentLine.LineNumber);
        }
    }

    /// <summary>A clock that moves a second each time it is read, for its first readings, and then stands still.</summary>
    private sealed class SlowStartClock(int readings) : TimeProvider
    {
        private readonly Lock _lock = new();
        private int _readings = readings;
        private long _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            lock (_lock)
            {
                long now = _now;
                if (_readings > 0)
                {
                    _readings--;
                    _now += TimeSpan.TicksPerSecond;
                }
                return now;
            }
        }
    }

    /// <summary>Counts how often the text view builds the visual line of one document line.</summary>
    private sealed class BuildCounter(int lineNumber) : IVisualLineTransformer
    {
        private readonly int _lineNumber = lineNumber;

        public int Count { get; private set; }

        public void Transform(ITextRunConstructionContext context, IList<VisualLineElement> elements)
        {
            if (context.VisualLine.FirstDocumentLine.LineNumber == _lineNumber)
                Count++;
        }
    }
}
