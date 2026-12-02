using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Darp.CodeEditor.Diagnostics;
using Darp.CodeEditor.Editing;
using Darp.CodeEditor.Popups;
using static Darp.CodeEditor.Tests.Hovers;

namespace Darp.CodeEditor.Tests;

/// <summary>
/// Hover: the diagnostics' messages above the server's Markdown, in the editor's own popup that stays inside
/// the window, takes the editor's theme variant, and closes when it is no longer wanted.
/// </summary>
[Collection(UiFixture.Collection)]
public sealed class HoverTests(UiFixture ui)
{
    /// <summary>The Light+ colors of JSON: property names, and strings and numbers out of an object.</summary>
    private static readonly Color s_propertyName = Color.Parse("#0451A5");

    private static readonly Color s_string = Color.Parse("#A31515");
    private static readonly Color s_number = Color.Parse("#098658");

    private readonly UiFixture _ui = ui;

    [Fact]
    public Task Hover_shows_the_diagnostics_above_the_servers_Markdown_with_its_code_highlighted_inside_the_window() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            const string text = "{\n  \"key\": 1\n}";
            using CodeDocument document = server.CreateDocument(CodeLanguage.Json, text);
            var editor = new CodeEditor { Document = document };
            // Near the window's right edge, so that the popup has to move left to stay inside.
            using var window = new EditorWindow(editor, width: 300, height: 200);
            await Wait.UntilAsync(() => document.Diagnostics.Count == 1 && window.ColorAt(5) == s_propertyName);

            window.MoveMouse(window.PointAt(text.IndexOf("key", StringComparison.Ordinal)));
            Pass(window, time, Delay);

            PopupFrame popup = await WaitForPopupAsync(window, "is a word in");
            Control[] parts = [.. ((Panel)Content(popup)).Children];
            // The diagnostic's message and code, a line, the server's paragraph, and its code block.
            TextOf(parts[0].GetVisualDescendants().OfType<TextBlock>().Single()).ShouldBe($"{text} (echo)");
            parts[1].ShouldBeOfType<PopupLine>();
            TextOf(parts[2]).ShouldBe("key is a word in json.");
            ((TextBlock)parts[2]).Inlines.ShouldNotBeNull().OfType<Run>().First().FontWeight.ShouldBe(FontWeight.Bold);
            var code = (TextBlock)parts[3];
            TextOf(code).ShouldBe("  \"key\": 1");
            code.FontFamily.ShouldBe(editor.FontFamily);
            // A code block starts from the start of the grammar: the key is a string out of an object.
            Run[] runs = [.. code.Inlines.ShouldNotBeNull().OfType<Run>()];
            runs.ShouldContain(run => run.Text == "\"key\"" && (run.Foreground as ISolidColorBrush)!.Color == s_string);
            runs.ShouldContain(run => run.Text == "1" && (run.Foreground as ISolidColorBrush)!.Color == s_number);
            Rect bounds = BoundsInWindow(popup);
            new Rect(window.Window.ClientSize).Contains(bounds).ShouldBeTrue(bounds.ToString());
        });

    [Fact]
    public Task The_code_that_opens_a_part_has_a_line_below_it_and_code_among_the_docs_has_none() =>
        _ui.Run(() =>
        {
            var look = new CodeLook(new FontFamily("DejaVu Sans Mono"), 14, PopupColors.Default);

            PopupStack panel = HoverView.Create(
                [Code("signature"), Text("docs"), Code("example"), Text("more docs"), new HoverRule(), Code("alone")],
                look
            );
            // As the server's hover joins the diagnostics.
            HoverView.Append(panel, [new HoverRule(), Code("server"), Code("more code")], look, selectable: false);

            panel
                .Children.Select(part => part is PopupLine ? "line" : TextOf(part))
                .ShouldBe([
                    "signature",
                    "line",
                    "docs",
                    "example",
                    "more docs",
                    "line",
                    "alone",
                    "line",
                    "server",
                    "line",
                    "more code",
                ]);

            static HoverCode Code(string text) => new([new CodeRun(text, null)]);
            static HoverParagraph Text(string text) => new([new HoverSpan(text)]);
        });

    [Fact]
    public Task Code_copies_as_written_also_its_own_no_break_spaces() =>
        _ui.Run(async () =>
        {
            var look = new CodeLook(new FontFamily("DejaVu Sans Mono"), 14, PopupColors.Default);
            const string written = "var text = \"a\u00A0b\";";
            PopupStack panel = HoverView.Create([new HoverCode([new CodeRun(written, null)])], look, selectable: true);
            var window = new Window
            {
                Width = 800,
                Height = 200,
                Content = panel,
            };
            window.Show();
            try
            {
                window.UpdateLayout();
                var code = (SelectableTextBlock)panel.Children.Single();

                code.SelectAll();
                code.Copy();

                (await window.Clipboard.ShouldNotBeNull().TryGetTextAsync()).ShouldBe(written);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Code_fills_each_line_breaking_at_any_character_and_copies_with_its_spaces() =>
        _ui.Run(async () =>
        {
            var look = new CodeLook(new FontFamily("DejaVu Sans Mono"), 14, PopupColors.Default);
            const string detail = "enum Microsoft.VisualBasic.FileIO.RecycleOption";
            PopupStack panel = HoverView.Create([new HoverCode([new CodeRun(detail, null)])], look, selectable: true);
            var window = new Window
            {
                Width = 800,
                Height = 200,
                Content = panel,
            };
            window.Show();
            try
            {
                window.UpdateLayout();
                var code = (SelectableTextBlock)panel.Children.Single();
                // Narrower than the name, which Unicode's rules keep whole after the space, in whatever font the
                // system has.
                panel.Width = code.DesiredSize.Width * 0.8;
                window.UpdateLayout();

                code.TextLayout.TextLines.Count.ShouldBe(2);
                code.TextLayout.TextLines[0].Length.ShouldBeGreaterThan("enum ".Length);

                code.SelectAll();
                code.Copy();
                (await window.Clipboard.ShouldNotBeNull().TryGetTextAsync()).ShouldBe(detail);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Inline_code_shows_in_the_editors_font_on_the_themes_code_background() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument document = server.CreateDocument(CodeLanguage.Json, "{\n  \"key\": 1\n}");
            // A dark text area in a light app: the span keeps the popup's text color, on textCodeBlock.background.
            var editor = new CodeEditor { Document = document, ColorTheme = CodeEditorColorTheme.DarkPlus };
            using var window = new EditorWindow(editor);
            await Wait.UntilAsync(() => document.Diagnostics.Count == 1);
            await CompletionTests.WaitForBackgroundAsync(window, Color.Parse("#1E1E1E"));

            PopupFrame popup = await HoverAsync(window, 5, "key is a word in", time);

            var paragraph = popup
                .GetVisualDescendants()
                .OfType<TextBlock>()
                .First(t => TextOf(t) == "key is a word in json.");
            Run code = paragraph.Inlines.ShouldNotBeNull().OfType<Run>().Single(run => run.Text == "json");
            code.FontFamily.ShouldBe(editor.FontFamily);
            code.IsSet(TextElement.ForegroundProperty).ShouldBeFalse();
            code.Background.ShouldBeAssignableTo<ISolidColorBrush>()
                .ShouldNotBeNull()
                .Color.ShouldBe(Color.Parse("#660A0A0A"));
            // At the paragraph's size, so that it fits its line.
            code.IsSet(TextElement.FontSizeProperty).ShouldBeFalse();
        });

    [Fact]
    public Task Code_without_a_color_of_its_own_shows_in_the_editors_foreground() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            // Plain text has no grammar: no token of its code block has a color of its own.
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "some plain words");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await Wait.UntilAsync(() => document.Diagnostics.Count == 1);

            PopupFrame popup = await HoverAsync(window, 1, "some is a word in", time);

            // In Light+'s black text.
            TextBlock code = popup
                .GetVisualDescendants()
                .OfType<TextBlock>()
                .First(text => TextOf(text) == "some plain words");
            code.Inlines.ShouldNotBeNull().OfType<Run>().Single().IsSet(TextElement.ForegroundProperty).ShouldBeFalse();
            window.RenderAndCountPixels(Colors.Black, BoundsInWindow(code)).ShouldBeGreaterThan(0);
        });

    [Fact]
    public Task An_empty_diagnostic_at_a_lines_end_shows_where_its_squiggle_is() =>
        _ui.Run(async () =>
        {
            // As a missing semicolon: no server, only the diagnostic.
            var time = new ManualTime();
            var document = new StandaloneDocument(CodeLanguage.PlainText, "let a = 1\nlet b = 2", time);
            using var window = new EditorWindow(new CodeEditor { Document = document });
            document.SetDiagnostics([
                new Diagnostic(
                    document.CurrentSnapshot,
                    new TextRange(9, 0),
                    DiagnosticSeverity.Error,
                    null,
                    "';' expected"
                ),
            ]);

            window.MoveMouse(window.PointAt(9));
            Pass(window, time, Delay);

            await WaitForPopupAsync(window, "';' expected");
        });

    [Fact]
    public Task The_popup_takes_the_editors_theme_variant() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument document = server.CreateDocument(CodeLanguage.Json, "{\n  \"key\": 1\n}");
            var editor = new CodeEditor { Document = document };
            // A dark editor in a light window.
            using var window = new EditorWindow(
                editor,
                new ThemeVariantScope { RequestedThemeVariant = ThemeVariant.Dark, Child = editor }
            );
            await Wait.UntilAsync(() => document.Diagnostics.Count == 1);
            await CompletionTests.WaitForBackgroundAsync(window, Color.Parse("#1E1E1E"));

            window.MoveMouse(window.PointAt(5));
            Pass(window, time, Delay);

            PopupFrame popup = await WaitForPopupAsync(window, "is a word in");
            window.Window.ActualThemeVariant.ShouldBe(ThemeVariant.Light);
            popup.ActualThemeVariant.ShouldBe(ThemeVariant.Dark);
            // Dark+'s hover background, as VS Code defaults it, behind the code too, in the frame's pixels: not Dark+'s
            // text area's, which is close to it.
            Color background = popup.Background.ShouldBeAssignableTo<ISolidColorBrush>()!.Color;
            background.ShouldBe(Color.Parse("#252526"));
            Rect code = BoundsInWindow(
                popup.GetVisualDescendants().OfType<TextBlock>().First(t => TextOf(t) == "  \"key\": 1")
            );
            window.RenderAndCountPixels(background, code, tolerance: 1).ShouldBeGreaterThan(100);
            window.RenderAndCountPixels(Color.Parse("#1E1E1E"), code, tolerance: 1).ShouldBe(0);
        });

    [Fact]
    public Task The_popup_stays_over_its_word_and_itself_and_closes_when_the_pointer_leaves_both() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            const string text = "one two\nthree";
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, text);
            var outside = new Border { Width = 100, Background = Brushes.Gray };
            DockPanel.SetDock(outside, Dock.Right);
            var editor = new CodeEditor { Document = document };
            using var window = new EditorWindow(editor, new DockPanel { Children = { outside, editor } });
            await Wait.UntilAsync(() => document.Diagnostics.Count == 1);

            // Over another character of the word, and over the popup, it stays.
            PopupFrame popup = await HoverAsync(
                window,
                text.IndexOf("three", StringComparison.Ordinal),
                "three is a word in",
                time
            );
            window.MoveMouse(window.PointAt(text.IndexOf("three", StringComparison.Ordinal) + 3));
            Popup(window).ShouldBeSameAs(popup);
            window.MoveMouse(BoundsInWindow(popup).Center);
            Popup(window).ShouldBeSameAs(popup);

            // Out of the popup to the side of the editor.
            window.MoveMouse(outside.TranslatePoint(new Point(50, 50), window.Window)!.Value);
            Popup(window).ShouldBeNull();

            // Another word gets its own hover, though under the same diagnostic.
            await HoverAsync(window, 0, "one is a word in", time);
            window.MoveMouse(window.PointAt(text.IndexOf("two", StringComparison.Ordinal)));
            Pass(window, time, Delay);
            await WaitForPopupAsync(window, "two is a word in");
        });

    [Fact]
    public Task The_pointer_can_cross_other_text_on_its_way_to_the_popup() =>
        _ui.Run(async () =>
        {
            // The last word is far enough down not to be under the popup.
            const string text = "one two\n\n\n\n\n\n\n\n\nthree";
            var time = new ManualTime();
            var document = new StandaloneDocument(CodeLanguage.PlainText, text, time);
            using var window = new EditorWindow(new CodeEditor { Document = document });
            document.SetDiagnostics([
                new Diagnostic(
                    document.CurrentSnapshot,
                    new TextRange(0, 3),
                    DiagnosticSeverity.Error,
                    null,
                    "problem"
                ),
            ]);
            PopupFrame popup = await HoverAsync(window, 0, "problem", time);

            window.MoveMouse(window.PointAt(text.IndexOf("two", StringComparison.Ordinal)));
            Pass(window, time, Delay - TimeSpan.FromMilliseconds(1));
            Popup(window).ShouldBeSameAs(popup);
            window.MoveMouse(BoundsInWindow(popup).Center);
            Pass(window, time, Delay);
            Popup(window).ShouldBeSameAs(popup);

            window.MoveMouse(window.PointAt(text.IndexOf("three", StringComparison.Ordinal)));
            Pass(window, time, Delay);
            Popup(window).ShouldBeNull();
        });

    [Fact]
    public Task The_popup_closes_on_typing_Escape_scrolling_and_focus_loss() =>
        _ui.Run(async () =>
        {
            // Without diagnostics: the echoed whole text would take all that a hover shows.
            var fake = new FakeServer("--no-diagnostics");
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            string text = string.Concat(Enumerable.Range(0, 200).Select(i => $"word{i}\n"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, text);
            var button = new Button { Content = "Elsewhere" };
            DockPanel.SetDock(button, Dock.Top);
            var editor = new CodeEditor { Document = document };
            using var window = new EditorWindow(editor, new DockPanel { Children = { button, editor } });
            await CompletionTests.StartServingAsync(server, document);

            await HoverAsync(window, 1, "word0 is a word in", time);
            window.Type("x");
            Popup(window).ShouldBeNull();

            await HoverAsync(window, 1, "xword0 is a word in", time);
            window.Press(Key.Escape);
            Popup(window).ShouldBeNull();

            await HoverAsync(window, 1, "xword0 is a word in", time);
            editor.ScrollTo(new TextRange(text.Length, 0));
            window.Layout();
            Popup(window).ShouldBeNull();

            editor.ScrollTo(new TextRange(0, 0));
            await HoverAsync(window, 1, "xword0 is a word in", time);
            button.Focus();
            window.Layout();
            Popup(window).ShouldBeNull();
        });

    [Fact]
    public Task A_default_key_in_the_text_closes_the_hover() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer("--no-diagnostics");
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "word");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await CompletionTests.StartServingAsync(server, document);
            await HoverAsync(window, 1, "word is a word in", time);

            window.Press(Key.C, EditorWindow.Command);

            Popup(window).ShouldBeNull();
        });

    [Fact]
    public Task Escape_ends_a_hover_that_still_waits_for_its_server() =>
        _ui.Run(async () =>
        {
            // Without diagnostics, nothing shows until the server answers, and it never answers for "slow". The clock
            // stands still, so that no hang limit cancels the request instead.
            var fake = new FakeServer("--no-diagnostics");
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "slow");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await CompletionTests.StartServingAsync(server, document);
            window.MoveMouse(window.PointAt(1));
            Pass(window, time, Delay);
            string id = (await fake.WaitForAsync("hover "))["hover ".Length..].Split(' ')[0];
            Popup(window).ShouldBeNull();

            window.Press(Key.Escape);

            // Its request is cancelled, so that a late answer opens nothing.
            await fake.WaitForAsync($"cancel {id}");
            Popup(window).ShouldBeNull();
        });

    [Fact]
    public Task A_server_that_stops_serving_the_document_ends_its_hover() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "word");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await Wait.UntilAsync(() => document.Diagnostics.Count == 1);
            await HoverAsync(window, 1, "word is a word in", time);

            // The process crashes: its information and its diagnostics' messages are outdated.
            using CodeDocument crash = server.CreateDocument(FakeServer.Commands, "exit 3");

            await Wait.UntilAsync(() => Popup(window) is null);
        });

    [Fact]
    public Task New_colors_end_the_hover_whose_code_shows_the_old_ones() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument document = server.CreateDocument(CodeLanguage.Json, "{\n  \"key\": 1\n}");
            var editor = new CodeEditor { Document = document };
            var scope = new ThemeVariantScope { RequestedThemeVariant = ThemeVariant.Light, Child = editor };
            using var window = new EditorWindow(editor, scope);
            await Wait.UntilAsync(() => document.Diagnostics.Count == 1);
            // Light+ and the JSON grammar: the hover's code shows their colors.
            await CompletionTests.WaitForBackgroundAsync(window, Colors.White);
            await HoverAsync(window, 5, "is a word in", time);

            scope.RequestedThemeVariant = ThemeVariant.Dark;

            // Once the text area shows Dark+, no code in Light+'s colors shows beside it.
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return EditorWindow.PartOf(editor).Background is ISolidColorBrush { Color: var color }
                    && color == Color.Parse("#1E1E1E");
            });
            Popup(window).ShouldBeNull();
        });

    [Fact]
    public Task The_popup_stays_inside_a_window_that_narrows() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            string text = new string('a', 36) + " word";
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, text);
            using var window = new EditorWindow(new CodeEditor { Document = document }, width: 700);
            await Wait.UntilAsync(() => document.Diagnostics.Count == 1);
            PopupFrame popup = await HoverAsync(
                window,
                text.IndexOf("word", StringComparison.Ordinal),
                "word is a word in",
                time
            );
            double right = BoundsInWindow(popup).Right;

            // Narrower than the popup's right edge, while the hovered word stays in view.
            window.Window.Width = right - 40;
            window.Layout();
            window.Render();

            Popup(window).ShouldBeSameAs(popup);
            Rect bounds = BoundsInWindow(popup);
            new Rect(window.Window.ClientSize).Contains(bounds).ShouldBeTrue($"{bounds} in {window.Window.ClientSize}");
        });

    [Fact]
    public Task A_popup_whose_space_is_not_whole_pixels_stays_inside_the_window() =>
        _ui.Run(() =>
        {
            var editor = new CodeEditor();
            using var window = new EditorWindow(editor, width: 400, height: 300);
            // Taller than either side, so that its height is limited to the space below its place, 183.4 pixels.
            var popup = new EditorPopup(editor, new PopupFrame { Height = 1_000, Background = Brushes.Gray });

            popup.Show(editor, () => new Rect(10, 100.6, 8, 16));
            window.Layout();

            BoundsInWindow(popup.Root).Bottom.ShouldBeLessThanOrEqualTo(window.Window.ClientSize.Height);
            popup.Hide();
        });

    [Fact]
    public Task A_popup_whose_content_grows_after_a_layout_stays_inside_the_window() =>
        _ui.Run(() =>
        {
            var editor = new CodeEditor();
            using var window = new EditorWindow(editor, width: 400, height: 300);
            var content = new Border { Width = 100, Height = 20 };
            // With a height limit of its own, as a hover has, measuring it again stops at the parent of what changed.
            var popup = new EditorPopup(
                editor,
                new PopupFrame
                {
                    Child = new Border { Child = content },
                    MaxHeight = 100,
                    Background = Brushes.Gray,
                }
            );
            var place = new Rect(350, 100, 8, 16);
            popup.Show(editor, () => place);
            window.Layout();

            content.Width = 200;
            popup.Show(editor, () => place);
            window.Layout();

            BoundsInWindow(popup.Root).Right.ShouldBe(window.Window.ClientSize.Width, 1);
            popup.Hide();
        });

    [Fact]
    public Task An_outdated_hover_request_is_cancelled() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            const string text = "slow fast";
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, text);
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await Wait.UntilAsync(() => document.Diagnostics.Count == 1);

            // The server never answers for "slow".
            window.MoveMouse(window.PointAt(1));
            Pass(window, time, Delay);
            string id = (await fake.WaitForAsync("hover "))["hover ".Length..].Split(' ')[0];
            (await fake.WaitForAsync("hover ")).ShouldEndWith(" slow");

            await HoverAsync(window, text.IndexOf("fast", StringComparison.Ordinal), "fast is a word in", time);
            await fake.WaitForAsync($"cancel {id}");
        });

    [Fact]
    public Task A_hover_takes_the_few_most_severe_diagnostics_of_however_many_there_are() =>
        _ui.Run(() =>
        {
            CodeDocument document = CodeDocument.Create(CodeLanguage.PlainText, "word");
            var editor = new CodeEditor { Document = document };
            using var window = new EditorWindow(editor);
            TextSnapshot snapshot = document.CurrentSnapshot;
            // 10,000 on one word, their severities taking turns from hints to errors.
            document.SetDiagnostics([
                .. Enumerable
                    .Range(0, 10_000)
                    .Select(i => new Diagnostic(
                        snapshot,
                        new TextRange(0, 4),
                        (DiagnosticSeverity)(i % 4),
                        null,
                        $"{i}"
                    )),
            ]);
            window.Layout();
            using var squiggles = new SquiggleLayer(EditorWindow.PartOf(editor).TextArea, document);

            IReadOnlyList<Diagnostic> shown = squiggles.At(1, HoverBudget.MaxLines);

            // The errors, which come every fourth, in the server's order; no more than a hover has lines.
            shown
                .Select(d => d.Message)
                .ShouldBe(Enumerable.Range(0, HoverBudget.MaxLines).Select(i => $"{4 * i + 3}"));
        });

    [Fact]
    public Task The_popup_stays_over_a_word_longer_than_the_hovered_word_reaches() =>
        _ui.Run(async () =>
        {
            string text = new string('x', 2_500) + " end";
            var time = new ManualTime();
            var document = new StandaloneDocument(CodeLanguage.PlainText, text, time);
            var editor = new CodeEditor { Document = document, WordWrap = true };
            using var window = new EditorWindow(editor, height: 800);
            document.SetDiagnostics([
                new Diagnostic(
                    document.CurrentSnapshot,
                    new TextRange(0, 2_500),
                    DiagnosticSeverity.Error,
                    null,
                    "long"
                ),
            ]);
            PopupFrame popup = await HoverAsync(window, 0, "long", time);

            // Past where the hovered word was cut, in the same word.
            window.MoveMouse(window.PointAt(Hovered.MaxWordReach + 1));
            Popup(window).ShouldBeSameAs(popup);
            window.MoveMouse(window.PointAt(2_499));
            Popup(window).ShouldBeSameAs(popup);

            window.MoveMouse(window.PointAt(text.IndexOf("end", StringComparison.Ordinal)));
            Pass(window, time, Delay);
            Popup(window).ShouldBeNull();
        });

    [Fact]
    public Task The_pointer_over_a_long_lines_hidden_tail_is_over_no_text() =>
        _ui.Run(async () =>
        {
            // The editor shows the first 3,000 characters of the word, wrapped, and "..." for the rest of its million.
            string text = new string('x', 1_000_000) + "\nend";
            var time = new ManualTime();
            var document = new StandaloneDocument(CodeLanguage.PlainText, text, time);
            using var window = new EditorWindow(new CodeEditor { Document = document, WordWrap = true }, height: 900);
            document.SetDiagnostics([
                new Diagnostic(document.CurrentSnapshot, new TextRange(0, 10), DiagnosticSeverity.Error, null, "long"),
            ]);
            await HoverAsync(window, 5, "long", time);

            // Over the "...", where the hidden tail starts.
            window.MoveMouse(window.PointAt(VisibleText.LineLimit));
            Pass(window, time, Delay);

            Popup(window).ShouldBeNull();

            // Straight on to the next line, past the hidden tail.
            await HoverAsync(window, 5, "long", time);
            window.MoveMouse(window.PointAt(text.Length - 2));
            Pass(window, time, Delay);

            Popup(window).ShouldBeNull();
        });

    [Fact]
    public Task The_hovered_word_reaches_a_bounded_distance_from_the_pointer() =>
        _ui.Run(() =>
        {
            // One word of a million characters on a line, after a short one.
            var buffer = new AvaloniaEdit.Document.TextDocument("ab " + new string('x', 1_000_000) + " cd");
            const int reach = Hovered.MaxWordReach;

            Hovered.WordAt(buffer, 1).ShouldBe(new TextRange(0, 2));
            Hovered.WordAt(buffer, 3).ShouldBe(new TextRange(3, reach));
            // Nor past the shown part of a long line.
            Hovered.WordAt(buffer, 2_500).ShouldBe(TextRange.FromBounds(2_500 - reach, VisibleText.LineLimit));

            // The pointer may move on along a cut word, in the shown part of its line only: neither into its hidden
            // tail nor past it, onto the next line.
            var tail = new AvaloniaEdit.Document.TextDocument(new string('x', 10_000_000) + "\nend");
            TextRange word = Hovered.WordAt(tail, 5);
            Hovered.AlongWord(tail, word).ShouldBe(new TextRange(0, VisibleText.LineLimit));
            Hovered.AlongWord(buffer, new TextRange(0, 2)).ShouldBe(new TextRange(0, 2));
            Hovered.AlongWord(buffer, new TextRange(2, 1)).ShouldBe(new TextRange(2, 1));
        });
}
