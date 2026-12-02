using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using AvaloniaEdit.Rendering;
using Darp.CodeEditor.Popups;
using Darp.CodeEditor.Scrolling;
using Darp.CodeEditor.Search;
using static Darp.CodeEditor.Tests.CompletionTests;
using static Darp.CodeEditor.Tests.Searches;

namespace Darp.CodeEditor.Tests;

/// <summary>
/// The search bar's own look, as Monaco's find widget: an app's styles don't reach it, it takes the color theme's colors,
/// it narrows with the editor, its buttons have names and keys, and it leaves the text room above its first line.
/// </summary>
[Collection(UiFixture.Collection)]
public sealed class SearchBarLookTests(UiFixture ui)
{
    /// <summary>The test theme's colors of the bar.</summary>
    private static readonly Color s_background = Color.Parse("#D0E0F0");

    private static readonly Color s_foreground = Color.Parse("#102030");
    private static readonly Color s_resizeBorder = Color.Parse("#FF00FF");
    private static readonly Color s_frame = Color.Parse("#A0A000");
    private static readonly Color s_inputBackground = Color.Parse("#F0F0C0");
    private static readonly Color s_inputForeground = Color.Parse("#008000");
    private static readonly Color s_inputBorder = Color.Parse("#00A0A0");
    private static readonly Color s_placeholder = Color.Parse("#C06000");
    private static readonly Color s_focusBorder = Color.Parse("#E00000");
    private static readonly Color s_optionBackground = Color.Parse("#00C000");
    private static readonly Color s_optionBorder = Color.Parse("#0000E0");
    private static readonly Color s_optionForeground = Color.Parse("#FFFF00");
    private static readonly Color s_optionHover = Color.Parse("#C0A0E0");
    private static readonly Color s_buttonHover = Color.Parse("#80E0C0");
    private static readonly Color s_error = Color.Parse("#C00060");

    private readonly UiFixture _ui = ui;

    [Fact]
    public Task App_styles_for_text_boxes_buttons_toggles_flyouts_and_text_do_not_reach_the_bar() =>
        _ui.Run(async () =>
        {
            using EditorWindow window = MarkedText.Show("|one two one", CodeLanguage.PlainText);
            AddHostileStyles(window.Window);
            window.Editor.OpenSearch(replace: true);
            SearchBar bar = BarOf(window);
            window.Type("one");
            await Wait.UntilAsync(() => bar.Count == "1 of 2");
            window.Render();

            // Monaco's sizes, which the app's styles would have changed.
            bar.Bounds.Size.ShouldBe(new Size(419, 62));
            bar.FindBox.Bounds.Height.ShouldBe(25);
            Named(bar, "Next Match").Bounds.Size.ShouldBe(new Size(22, 22));
            Named(bar, "Match Case").Bounds.Size.ShouldBe(new Size(20, 20));
            window.RenderAndCountPixels(Colors.Red, BoundsInWindow(bar)).ShouldBe(0);
            foreach (TextBlock text in bar.GetVisualDescendants().OfType<TextBlock>())
            {
                text.FontWeight.ShouldBe(FontWeight.Normal);
                text.Margin.ShouldBe(default);
            }
        });

    [Fact]
    public Task The_bar_its_boxes_and_its_text_take_the_color_themes_colors() =>
        _ui.Run(async () =>
        {
            using EditorWindow window = await ShowAsync("|one two one");
            window.Editor.OpenSearch(replace: true);
            SearchBar bar = BarOf(window);
            window.Type("one");
            await Wait.UntilAsync(() => bar.Count == "1 of 2");
            Rect area = BoundsInWindow(bar);

            await Wait.UntilAsync(() => window.RenderAndCountPixels(s_background, area, tolerance: 0) > 0);
            // A frame in widget.border, and the line inside its left edge in editorWidget.border.
            window.RenderAndCountPixels(s_frame, area.WithHeight(1), tolerance: 0).ShouldBe((int)area.Width);
            window
                .RenderAndCountPixels(s_resizeBorder, area.WithX(area.X + 1).WithWidth(2), tolerance: 0)
                .ShouldBe(2 * (int)(area.Height - 2));
            // The boxes in input.*: the find box, which has the keyboard, in focusBorder.
            Rect find = BoundsInWindow(bar.FindBox);
            Rect replace = BoundsInWindow(bar.ReplaceBox);
            window.RenderAndCountPixels(s_inputBackground, find, tolerance: 0).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_focusBorder, find, tolerance: 0).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_inputForeground, find).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_inputBorder, replace, tolerance: 0).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_focusBorder, replace, tolerance: 0).ShouldBe(0);
            window.RenderAndCountPixels(s_placeholder, replace).ShouldBeGreaterThan(0);
            // The count and the icons in editorWidget.foreground.
            window.RenderAndCountPixels(s_foreground, BoundsInWindow(Count(bar))).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_foreground, BoundsInWindow(Named(bar, "Next Match"))).ShouldBeGreaterThan(0);
        });

    [Fact]
    public Task Toggles_and_buttons_take_the_color_themes_option_and_toolbar_colors() =>
        _ui.Run(async () =>
        {
            using EditorWindow window = await ShowAsync("|one two one");
            window.Editor.OpenSearch();
            SearchBar bar = BarOf(window);
            await Wait.UntilAsync(() =>
                window.RenderAndCountPixels(s_background, BoundsInWindow(bar), tolerance: 0) > 0
            );
            KeyModifiers toggle = OperatingSystem.IsMacOS() ? KeyModifiers.Alt | KeyModifiers.Meta : KeyModifiers.Alt;
            Rect matchCase = BoundsInWindow(Named(bar, "Match Case"));
            Rect wholeWord = BoundsInWindow(Named(bar, "Match Whole Word"));
            Rect next = BoundsInWindow(Named(bar, "Next Match"));

            // On, a toggle shows inputOption.active*; off, none of it.
            window.Press(Key.C, toggle);
            // Next Match, under the pointer below, is on only while there are matches: those of the toggle's search.
            await WaitForSearchAsync(bar, "1 of 2");
            window.RenderAndCountPixels(s_optionBackground, matchCase, tolerance: 0).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_optionBorder, matchCase, tolerance: 0).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_optionForeground, matchCase).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_optionBackground, wholeWord, tolerance: 0).ShouldBe(0);

            // Under the pointer, a toggle shows inputOption.hoverBackground, a button toolbar.hoverBackground.
            window.MoveMouse(wholeWord.Center);
            window.RenderAndCountPixels(s_optionHover, wholeWord, tolerance: 0).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_buttonHover, next, tolerance: 0).ShouldBe(0);
            window.MoveMouse(next.Center);
            window.RenderAndCountPixels(s_buttonHover, next, tolerance: 0).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_optionHover, wholeWord, tolerance: 0).ShouldBe(0);
        });

    [Fact]
    public Task No_results_shows_in_errorForeground_and_a_count_in_the_bars_foreground() =>
        _ui.Run(async () =>
        {
            using EditorWindow window = await ShowAsync("|one two one");
            window.Editor.OpenSearch();
            SearchBar bar = BarOf(window);

            window.Type("zzz");
            await Wait.UntilAsync(() => bar.Count == "No results");
            Rect count = BoundsInWindow(Count(bar));
            await Wait.UntilAsync(() => window.RenderAndCountPixels(s_error, count) > 0);
            window.RenderAndCountPixels(s_foreground, count).ShouldBe(0);

            window.Press(Key.Back);
            window.Press(Key.Back);
            window.Press(Key.Back);
            window.Type("one");
            await Wait.UntilAsync(() => bar.Count == "1 of 2");
            count = BoundsInWindow(Count(bar));
            window.RenderAndCountPixels(s_foreground, count).ShouldBeGreaterThan(0);
            window.RenderAndCountPixels(s_error, count).ShouldBe(0);
        });

    [Fact]
    public Task An_empty_query_shows_no_results_in_the_bars_foreground() =>
        _ui.Run(async () =>
        {
            using EditorWindow window = await ShowAsync("|");
            window.Editor.OpenSearch();
            SearchBar bar = BarOf(window);
            bar.Count.ShouldBe("No results");
            Rect count = BoundsInWindow(Count(bar));
            await Wait.UntilAsync(() => window.RenderAndCountPixels(s_foreground, count) > 0);
            window.RenderAndCountPixels(s_error, count).ShouldBe(0);
        });

    /// <summary>
    /// Light+ and Dark+ set only <c>widget.border</c> of the bar's keys: the rest are VS Code's defaults for the
    /// theme's kind, some by way of others, as <c>inputOption.activeBackground</c> of <c>focusBorder</c>.
    /// </summary>
    [Theory]
    [InlineData("Light", "#F3F3F3", "#FFFFFF", "#D4D4D4", "#0090F1", "#330090F1", "#A1260D")]
    [InlineData("Dark", "#252526", "#3C3C3C", "#303031", "#007FD4", "#66007FD4", "#F48771")]
    public Task The_bar_takes_the_color_theme_of_the_editors_theme_variant_with_VS_Codes_defaults(
        string variant,
        string background,
        string inputBackground,
        string frame,
        string focusBorder,
        string optionBackground,
        string error
    ) =>
        _ui.Run(async () =>
        {
            // The window stays light: the bar follows the editor's variant, as the popups do.
            var editor = new CodeEditor { Document = CodeDocument.Create(CodeLanguage.PlainText, "one two") };
            var scope = new ThemeVariantScope
            {
                RequestedThemeVariant = variant == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light,
                Child = editor,
            };
            using var window = new EditorWindow(editor, scope);
            editor.OpenSearch();
            SearchBar bar = BarOf(window);
            window.Type("zzz");
            window.Press(Key.C, OperatingSystem.IsMacOS() ? KeyModifiers.Alt | KeyModifiers.Meta : KeyModifiers.Alt);
            await Wait.UntilAsync(() =>
                bar.Count == "No results" && ColorOf(bar.Background) == Color.Parse(background)
            );

            ColorOf(bar.BorderBrush).ShouldBe(Color.Parse(frame));
            ColorOf(bar.FindBox.Background).ShouldBe(Color.Parse(inputBackground));
            ColorOf(bar.FindBox.GetVisualDescendants().OfType<PopupBox>().First().BorderBrush)
                .ShouldBe(Color.Parse(focusBorder));
            ColorOf(bar.MatchCaseToggle.Background).ShouldBe(Color.Parse(optionBackground));
            ColorOf(Count(bar).Foreground).ShouldBe(Color.Parse(error));
        });

    [Theory]
    [InlineData(800, 419, true, true)]
    [InlineData(420, 377, false, true)]
    [InlineData(360, 257, false, true)]
    [InlineData(300, 170, false, false)]
    public Task In_a_narrow_editor_the_bar_fits_and_keeps_previous_next_and_close_as_the_count_and_toggles_give_way(
        double editorWidth,
        double barWidth,
        bool showsCount,
        bool showsToggles
    ) =>
        _ui.Run(async () =>
        {
            var editor = new CodeEditor { Document = CodeDocument.Create(CodeLanguage.PlainText, "one two one") };
            using var window = new EditorWindow(editor, width: editorWidth);
            editor.OpenSearch(replace: true);
            SearchBar bar = BarOf(window);
            window.Type("one");
            await Wait.UntilAsync(() => bar.Count == "1 of 2");
            window.Layout();

            // As Monaco's, 28 pixels from the editor's right edge.
            Rect area = BoundsInWindow(bar);
            area.Width.ShouldBe(barWidth);
            area.Right.ShouldBe(editorWidth - 28);
            foreach (string name in (string[])["Previous Match", "Next Match", "Close", "Replace", "Replace All"])
            {
                Control button = Named(bar, name);
                button.IsEffectivelyVisible.ShouldBeTrue(name);
                area.Contains(BoundsInWindow(button)).ShouldBeTrue(name);
            }
            Count(bar).IsEffectivelyVisible.ShouldBe(showsCount);
            Named(bar, "Match Case").IsEffectivelyVisible.ShouldBe(showsToggles);
            Named(bar, "Match Whole Word").IsEffectivelyVisible.ShouldBe(showsToggles);
            // The boxes narrow with the bar, and keep clear of the buttons.
            Rect find = BoundsInWindow(bar.FindBox);
            find.Width.ShouldBeGreaterThan(0);
            find.Right.ShouldBeLessThanOrEqualTo(BoundsInWindow(Named(bar, "Previous Match")).Left);
            BoundsInWindow(bar.ReplaceBox).Width.ShouldBe(find.Width);
        });

    [Fact]
    public Task The_chevron_shows_and_hides_the_replace_row_and_a_read_only_editor_has_none() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show("|one", CodeLanguage.PlainText);
            window.Editor.OpenSearch();
            SearchBar bar = BarOf(window);
            Control chevron = Named(bar, "Toggle Replace");
            bar.ReplaceBox.IsEffectivelyVisible.ShouldBeFalse();
            bar.Bounds.Height.ShouldBe(33);

            Click(chevron);
            window.Layout();
            bar.ReplaceBox.IsEffectivelyVisible.ShouldBeTrue();
            bar.Bounds.Height.ShouldBe(62);
            Click(chevron);
            window.Layout();
            bar.ReplaceBox.IsEffectivelyVisible.ShouldBeFalse();
            bar.Bounds.Height.ShouldBe(33);

            window.Editor.IsReadOnly = true;
            window.Editor.OpenSearch(replace: true);
            chevron.IsEffectivelyVisible.ShouldBeFalse();
            bar.ReplaceBox.IsEffectivelyVisible.ShouldBeFalse();
        });

    [Fact]
    public Task Every_button_and_toggle_has_a_name_and_its_key_in_its_tooltip() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show("|one", CodeLanguage.PlainText);
            bool mac = OperatingSystem.IsMacOS();
            string toggleKey = mac ? "Alt+Cmd" : "Alt";
            string replaceKey = mac ? "Alt+Cmd+F" : "Ctrl+H";

            window.Editor.OpenSearch();
            SearchBar bar = BarOf(window);

            // Toggle buttons are buttons too. The chevron's key opens the replace row.
            var tips = bar.GetVisualDescendants()
                .OfType<Button>()
                .ToDictionary(control => AutomationProperties.GetName(control) ?? "", TipOf);
            tips.ShouldBe(
                new Dictionary<string, object?>
                {
                    ["Toggle Replace"] = $"Toggle Replace ({replaceKey})",
                    ["Match Case"] = $"Match Case ({toggleKey}+C)",
                    ["Match Whole Word"] = $"Match Whole Word ({toggleKey}+W)",
                    ["Previous Match"] = "Previous Match (Shift+F3)",
                    ["Next Match"] = "Next Match (F3)",
                    ["Close"] = "Close (Escape)",
                    ["Replace"] = "Replace (Enter)",
                    ["Replace All"] = "Replace All",
                },
                ignoreOrder: true
            );
            AutomationProperties.GetName(bar.FindBox).ShouldBe("Find");
            AutomationProperties.GetName(bar.ReplaceBox).ShouldBe("Replace");

            // The key does not close the row that shows.
            window.Editor.OpenSearch(replace: true);
            TipOf(Named(bar, "Toggle Replace")).ShouldBe("Toggle Replace");

            // An app's key for a command shows instead of the default, also one changed while the bar is open.
            window
                .Editor.KeyBindings.Single(b =>
                    Equals(b.CommandParameter, CodeEditorCommands.FindNext) && b.Gesture?.Key == Key.F3
                )
                .Gesture = new KeyGesture(Key.F4);
            TipOf(Named(bar, "Next Match")).ShouldBe("Next Match (F4)");
        });

    /// <summary>Below the least width of Monaco's narrowest bar, the buttons would lie on top of each other.</summary>
    [Fact]
    public Task In_an_editor_too_narrow_for_the_bar_its_buttons_stay_apart_and_the_editor_cuts_it_off() =>
        _ui.Run(async () =>
        {
            var editor = new CodeEditor { Document = CodeDocument.Create(CodeLanguage.PlainText, "one two one") };
            using var window = new EditorWindow(editor, width: 110);
            editor.OpenSearch(replace: true);
            SearchBar bar = BarOf(window);
            window.Type("one");
            await WaitForSearchAsync(bar, "1 of 2");
            window.Layout();

            Rect area = BoundsInWindow(bar);
            area.Right.ShouldBe(110 - 28);
            area.Left.ShouldBeLessThan(0);
            string[] names = ["Toggle Replace", "Previous Match", "Next Match", "Close", "Replace", "Replace All"];
            Control[] buttons = [.. names.Select(name => Named(bar, name))];
            foreach (Control button in buttons)
            {
                foreach (Control other in buttons.Where(other => other != button))
                    BoundsInWindow(button).Intersects(BoundsInWindow(other)).ShouldBeFalse($"{button} on {other}");
            }

            // A click on Next Match goes to the next match.
            Point next = BoundsInWindow(Named(bar, "Next Match")).Center;
            next.X.ShouldBeGreaterThan(0);
            window.Click(next, MouseButton.Left);
            bar.IsOpen.ShouldBeTrue();
            window.Editor.Selection.ShouldBe(new TextSelection(8, 11));
        });

    [Fact]
    public Task A_match_on_a_row_of_a_wrapped_line_under_the_bar_is_scrolled_clear_of_it() =>
        _ui.Run(async () =>
        {
            var editor = new CodeEditor
            {
                Document = CodeDocument.Create(CodeLanguage.PlainText, Lines(60)),
                WordWrap = true,
            };
            using var window = new EditorWindow(editor, width: 530);
            // Letters as many as fill the first row of the line, then a word that wraps to the second: the match
            // starts and ends at the left of the bar, while its first row runs under it.
            TextView view = window.TextView;
            double row = view.Bounds.Width - view.WideSpaceWidth * 2;
            string match = new string('x', (int)(row / view.WideSpaceWidth) - 1) + " tail";
            CodeDocument document = editor.Document!;
            int start = document.CurrentSnapshot.GetOffset(new TextPosition(30, 1));
            document.Replace(new TextRange(start, "line 30".Length), match);
            window.Layout();
            ScrollViewer scrolled = ScrollViewerOf(window);
            scrolled.Offset = new Vector(0, LineTop(window, 30));
            window.Layout();
            editor.Selection = new TextSelection(start);

            editor.OpenSearch();
            SearchBar bar = BarOf(window);
            bar.FindBox.Text = match;
            await Wait.UntilAsync(() => bar.Count == "1 of 1");
            window.Layout();

            Rect first = window.CharacterArea(start);
            Rect last = window.CharacterArea(start + match.Length - 1);
            Rect area = BoundsInWindow(bar);
            first.Right.ShouldBeLessThan(area.Left);
            last.Right.ShouldBeLessThan(area.Left);
            last.Top.ShouldBeGreaterThan(first.Top);
            window.CharacterArea(start + match.Length - 6).Right.ShouldBeGreaterThan(area.Left);
            first.Top.ShouldBe(area.Bottom, 0.5);
        });

    [Fact]
    public Task A_narrower_editor_moves_the_bar_but_not_over_the_selected_match() =>
        _ui.Run(async () =>
        {
            string needle = new string('x', 25) + " needle";
            using EditorWindow window = MarkedText.Show("|" + Lines(100, (50, needle)), CodeLanguage.PlainText);
            ScrollViewer scrolled = ScrollViewerOf(window);
            scrolled.Offset = new Vector(0, LineTop(window, 49));
            window.Layout();
            int start = window.Editor.Document!.CurrentSnapshot.GetOffset(new TextPosition(50, 27));
            window.Editor.Selection = new TextSelection(start - 26);
            window.Editor.OpenSearch();
            SearchBar bar = BarOf(window);
            window.Type("needle");
            await Wait.UntilAsync(() => bar.Count == "1 of 1");
            window.Layout();
            Rect match = window.CharacterArea(start).Union(window.CharacterArea(start + 5));
            // Under the bar's top, left of it.
            match.Right.ShouldBeLessThan(BoundsInWindow(bar).Left);
            match.Top.ShouldBeLessThan(BoundsInWindow(bar).Bottom);

            window.Window.Width = 600;
            window.Layout();
            window.Layout();

            match = window.CharacterArea(start).Union(window.CharacterArea(start + 5));
            match.Right.ShouldBeGreaterThan(BoundsInWindow(bar).Left);
            match.Top.ShouldBe(BoundsInWindow(bar).Bottom, 0.5);
        });

    [Fact]
    public Task Opening_the_bar_on_a_selected_match_under_it_scrolls_the_match_clear_and_the_users_scrolling_stays() =>
        _ui.Run(async () =>
        {
            string needle = new string('x', 60) + " needle";
            using EditorWindow window = MarkedText.Show("|" + Lines(100, (50, needle)), CodeLanguage.PlainText);
            CodeDocument document = window.Editor.Document!;
            ScrollViewer scrolled = ScrollViewerOf(window);
            scrolled.Offset = new Vector(0, LineTop(window, 50));
            window.Layout();
            int start = document.CurrentSnapshot.GetOffset(new TextPosition(50, 62));
            window.Editor.Selection = new TextSelection(start, start + 6);

            window.Editor.OpenSearch();
            SearchBar bar = BarOf(window);
            await Wait.UntilAsync(() => bar.Count == "1 of 1");
            window.Layout();
            MatchArea().Top.ShouldBe(BoundsInWindow(bar).Bottom, 0.5);

            // Scrolled under the bar by the user, the match stays there, also when the text changes elsewhere.
            scrolled.Offset = new Vector(0, scrolled.Offset.Y + LineTop(window, 50));
            window.Layout();
            MatchArea().Intersects(BoundsInWindow(bar)).ShouldBeTrue();
            document.Replace(new TextRange(document.CurrentSnapshot.Length, 0), " needle");
            await Wait.UntilAsync(() => bar.Count == "1 of 2");
            window.Layout();
            MatchArea().Intersects(BoundsInWindow(bar)).ShouldBeTrue();

            // Opening the open bar again leaves it there too.
            window.Editor.OpenSearch();
            window.Layout();
            MatchArea().Intersects(BoundsInWindow(bar)).ShouldBeTrue();

            Rect MatchArea() => window.CharacterArea(start).Union(window.CharacterArea(start + 5));
        });

    [Fact]
    public Task Closing_the_bar_while_no_document_shows_takes_the_room_away_from_the_next_one() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show("|one", CodeLanguage.PlainText);
            window.Editor.OpenSearch();
            SearchBar bar = BarOf(window);
            window.Layout();
            ScrollViewerOf(window).Offset = default;
            window.Layout();
            LineTop(window, 1).ShouldBeGreaterThan(0);

            window.Editor.Document = null;
            window.Layout();
            Click(Named(bar, "Close"));
            window.Editor.Document = CodeDocument.Create(CodeLanguage.PlainText, "two");
            window.Layout();

            LineTop(window, 1).ShouldBe(0, 0.5);
        });

    [Fact]
    public Task Showing_the_replace_row_scrolls_the_selected_match_clear_of_the_taller_bar() =>
        _ui.Run(async () =>
        {
            string needle = new string('x', 60) + " needle";
            using EditorWindow window = MarkedText.Show("|" + Lines(100, (50, needle)), CodeLanguage.PlainText);
            window.Editor.OpenSearch();
            SearchBar bar = BarOf(window);
            window.Type("needle");
            await Wait.UntilAsync(() => bar.Count == "1 of 1");
            // Just below the bar without its replace row.
            ScrollViewer scrolled = ScrollViewerOf(window);
            scrolled.Offset = new Vector(0, scrolled.Offset.Y + LineTop(window, 50) - 40);
            window.Layout();
            LineTop(window, 50).ShouldBe(40, 0.5);

            Click(Named(bar, "Toggle Replace"));
            window.Layout();
            window.Layout();

            BoundsInWindow(bar).Bottom.ShouldBeGreaterThan(40);
            LineTop(window, 50).ShouldBe(BoundsInWindow(bar).Bottom, 0.5);
        });

    /// <summary>
    /// Scrolling the long line above the match out of view hides the horizontal scroll bar, which makes the view taller:
    /// the bar does not move, and neither does the text that the user scrolled.
    /// </summary>
    [Fact]
    public Task A_match_that_the_user_scrolls_under_the_bar_stays_there_as_the_view_changes_its_height() =>
        _ui.Run(async () =>
        {
            string needle = new string('x', 60) + " needle";
            using EditorWindow window = MarkedText.Show(
                "|" + Lines(100, (48, new string('y', 400)), (50, needle)),
                CodeLanguage.PlainText
            );
            ScrollViewer scrolled = ScrollViewerOf(window);
            scrolled.Offset = new Vector(0, LineTop(window, 47));
            window.Layout();
            window.Editor.Selection = new TextSelection(
                window.Editor.Document!.CurrentSnapshot.GetOffset(new TextPosition(50, 1))
            );
            window.Editor.OpenSearch();
            SearchBar bar = BarOf(window);
            window.Type("needle");
            await WaitForSearchAsync(bar, "1 of 1");
            window.Layout();
            TextScrollBar horizontal = window
                .Editor.GetVisualDescendants()
                .OfType<TextScrollBar>()
                .Single(scrollBar => scrollBar.Orientation == Orientation.Horizontal);
            horizontal.IsVisible.ShouldBeTrue();

            ScrollToTop(window, 50);

            horizontal.IsVisible.ShouldBeFalse();
            LineTop(window, 50).ShouldBe(0, 0.5);
        });

    [Fact]
    public Task A_match_that_the_user_scrolls_under_the_bar_while_its_search_runs_stays_there() =>
        _ui.Run(async () =>
        {
            string needle = new string('x', 60) + " needle";
            var searches = new HeldScheduler();
            var editor = new CodeEditor
            {
                Document = CodeDocument.Create(CodeLanguage.PlainText, Lines(100, (50, needle))),
                BackgroundScheduler = searches,
            };
            using var window = new EditorWindow(editor);
            ScrollViewer scrolled = ScrollViewerOf(window);
            scrolled.Offset = new Vector(0, LineTop(window, 45));
            window.Layout();
            int start = editor.Document!.CurrentSnapshot.GetOffset(new TextPosition(50, 62));
            editor.Selection = new TextSelection(start, start + 6);

            searches.Hold();
            editor.OpenSearch();
            SearchBar bar = BarOf(window);
            scrolled.Offset = new Vector(0, scrolled.Offset.Y + LineTop(window, 50));
            window.Layout();
            searches.Release();
            await Wait.UntilAsync(() => bar.Count == "1 of 1");
            window.Layout();

            LineTop(window, 50).ShouldBe(0, 0.5);
        });

    [Fact]
    public Task A_search_for_the_document_shown_before_leaves_the_restored_view_of_the_next_one_alone() =>
        _ui.Run(async () =>
        {
            string needle = new string('x', 60) + " needle";
            var searches = new HeldScheduler();
            CodeDocument first = CodeDocument.Create(CodeLanguage.PlainText, "one needle");
            CodeDocument second = CodeDocument.Create(CodeLanguage.PlainText, Lines(100, (50, needle)));
            var editor = new CodeEditor { Document = second, BackgroundScheduler = searches };
            using var window = new EditorWindow(editor);
            // The second document's view: its match where the bar would be, at the top of the view.
            ScrollViewer scrolled = ScrollViewerOf(window);
            scrolled.Offset = new Vector(0, LineTop(window, 50));
            window.Layout();
            int start = second.CurrentSnapshot.GetOffset(new TextPosition(50, 62));
            editor.Selection = new TextSelection(start, start + 6);
            CodeEditorViewState saved = editor.SaveViewState();

            // The bar opens on a selection of the first document, and its search waits while the second comes back.
            editor.Document = first;
            window.Layout();
            editor.Selection = new TextSelection(4, 10);
            searches.Hold();
            editor.OpenSearch();
            SearchBar bar = BarOf(window);
            editor.Document = second;
            editor.RestoreViewState(saved);
            window.Layout();
            window.Layout();
            LineTop(window, 50).ShouldBe(0, 0.5);

            searches.Release();
            await Wait.UntilAsync(() => bar.Count == "1 of 1");
            window.Layout();

            LineTop(window, 50).ShouldBe(0, 0.5);
            editor.Selection.ShouldBe(new TextSelection(start, start + 6));
        });

    [Fact]
    public Task An_editor_put_back_in_the_window_keeps_its_place_in_the_room() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show("|" + Lines(100), CodeLanguage.PlainText);
            window.Editor.OpenSearch();
            window.Layout();
            ScrollViewer scrolled = ScrollViewerOf(window);
            scrolled.Offset = new Vector(0, 9);
            window.Layout();
            double top = LineTop(window, 1);
            top.ShouldBe(BoundsInWindow(BarOf(window)).Bottom - 9);

            window.Window.Content = null;
            window.Layout();
            window.Window.Content = window.Editor;
            window.Layout();
            window.Layout();

            LineTop(window, 1).ShouldBe(top);
        });

    [Fact]
    public Task The_find_boxs_placeholder_gives_way_to_text_being_composed() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show("|", CodeLanguage.PlainText);
            window.Editor.OpenSearch();
            SearchBar bar = BarOf(window);
            window.Layout();
            SearchText placeholder = bar.FindBox.GetVisualDescendants().OfType<SearchText>().Single();
            TextPresenter presenter = bar.FindBox.GetVisualDescendants().OfType<TextPresenter>().Single();
            placeholder.IsEffectivelyVisible.ShouldBeTrue();

            presenter.PreeditText = "かな";
            placeholder.IsEffectivelyVisible.ShouldBeFalse();
            presenter.PreeditText = null;
            placeholder.IsEffectivelyVisible.ShouldBeTrue();
            window.Type("a");
            placeholder.IsEffectivelyVisible.ShouldBeFalse();
        });

    [Fact]
    public Task Restoring_the_view_state_saved_while_the_room_shows_leaves_the_view_and_the_match_where_they_are() =>
        _ui.Run(async () =>
        {
            string needle = new string('x', 60) + " needle";
            using EditorWindow window = MarkedText.Show("|" + Lines(100, (1, needle)), CodeLanguage.PlainText);
            window.Editor.OpenSearch();
            SearchBar bar = BarOf(window);
            window.Type("needle");
            await WaitForSearchAsync(bar, "1 of 1");
            window.Layout();
            double top = LineTop(window, 1);
            top.ShouldBe(BoundsInWindow(bar).Bottom);

            window.Editor.RestoreViewState(window.Editor.SaveViewState());
            window.Layout();

            LineTop(window, 1).ShouldBe(top);
            window.Editor.Selection.ShouldBe(new TextSelection(61, 67));
        });

    [Fact]
    public Task While_the_bar_is_open_the_text_can_scroll_up_to_room_above_its_first_line() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show("|" + Lines(100), CodeLanguage.PlainText);
            LineTop(window, 1).ShouldBe(0);

            // Opening at the text's top leaves the text where it is, under the bar; the room waits above it.
            window.Editor.OpenSearch();
            window.Layout();
            SearchBar bar = BarOf(window);
            LineTop(window, 1).ShouldBe(0);
            ScrollViewer scrolled = ScrollViewerOf(window);
            scrolled.Offset = default;
            window.Layout();
            LineTop(window, 1).ShouldBe(BoundsInWindow(bar).Bottom);

            // Closing takes the room away, and the text that showed it goes up with it.
            window.Press(Key.Escape);
            window.Layout();
            LineTop(window, 1).ShouldBe(0);

            // Elsewhere too, the room waits above the first line.
            scrolled.Offset = new Vector(0, window.TextView.GetVisualTopByDocumentLine(50));
            window.Layout();
            LineTop(window, 50).ShouldBe(0);
            window.Editor.OpenSearch();
            window.Layout();
            LineTop(window, 50).ShouldBe(0);
            scrolled.Offset = default;
            window.Layout();
            LineTop(window, 1).ShouldBe(BoundsInWindow(bar).Bottom);
        });

    /// <summary>A text shorter than the view scrolls by the room too, as Monaco's scrolls past its last line.</summary>
    [Fact]
    public Task In_a_short_text_opening_the_bar_leaves_the_text_where_it_is_and_the_room_scrolls_into_view() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show("|one\ntwo", CodeLanguage.PlainText);

            window.Editor.OpenSearch();
            window.Layout();
            SearchBar bar = BarOf(window);
            LineTop(window, 1).ShouldBe(0);

            ScrollViewerOf(window).Offset = default;
            window.Layout();
            LineTop(window, 1).ShouldBe(BoundsInWindow(bar).Bottom);
        });

    [Fact]
    public Task Showing_the_replace_row_and_closing_the_bar_leave_the_text_where_it_is() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show("|" + Lines(100), CodeLanguage.PlainText);
            ScrollViewer scrolled = ScrollViewerOf(window);
            foreach (int line in (int[])[1, 50])
            {
                scrolled.Offset = new Vector(0, window.TextView.GetVisualTopByDocumentLine(line));
                window.Layout();
                LineTop(window, line).ShouldBe(0);

                window.Editor.OpenSearch();
                SearchBar bar = BarOf(window);
                window.Layout();
                LineTop(window, line).ShouldBe(0, 0.5, $"line {line}, opened");
                Click(Named(bar, "Toggle Replace"));
                window.Layout();
                window.Layout();
                bar.ReplaceBox.IsEffectivelyVisible.ShouldBeTrue();
                LineTop(window, line).ShouldBe(0, 0.5, $"line {line}, with the replace row");
                Click(Named(bar, "Close"));
                window.Layout();
                LineTop(window, line).ShouldBe(0, 0.5, $"line {line}, closed");
            }
        });

    [Fact]
    public Task Opening_on_a_selection_under_the_bar_at_the_top_moves_the_text_down_until_the_selection_is_clear() =>
        _ui.Run(() =>
        {
            string needle = new string('x', 60) + " needle";
            using EditorWindow window = MarkedText.Show(
                "x" + new string('x', 59) + " «needle»\n" + Lines(100),
                CodeLanguage.PlainText
            );
            window.CharacterArea(61).Right.ShouldBeGreaterThan(800 - 28 - 419);

            window.Editor.OpenSearch();
            window.Layout();

            LineTop(window, 1).ShouldBe(BoundsInWindow(BarOf(window)).Bottom, 0.5);
            window.Editor.Selection.ShouldBe(new TextSelection(61, 67));
        });

    /// <summary>
    /// As an app shows its documents in one editor, saving the view of the one it leaves and restoring the one it shows:
    /// a document shown while the bar is open starts at its top, or where its view was, with the room above it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Documents_shown_while_the_bar_is_open_start_where_their_view_was_with_the_room_above(bool replace) =>
        _ui.Run(async () =>
        {
            using CodeDocument first = CodeDocument.Create(CodeLanguage.PlainText, Lines(100));
            using CodeDocument second = CodeDocument.Create(CodeLanguage.PlainText, Lines(80));
            using CodeDocument shortText = CodeDocument.Create(CodeLanguage.PlainText, "one\ntwo");
            var editor = new CodeEditor { Document = first };
            using var window = new EditorWindow(editor);
            var views = new Dictionary<CodeDocument, CodeEditorViewState>();
            ScrollToTop(window, 30);
            editor.Selection = new TextSelection(first.CurrentSnapshot.GetOffset(new TextPosition(30, 1)));
            editor.OpenSearch(replace);
            SearchBar bar = BarOf(window);
            window.Type("e");
            await Wait.UntilAsync(() =>
                bar.Count is not null && bar.Count.EndsWith("of 100", StringComparison.Ordinal)
            );
            window.Layout();
            LineTop(window, 30).ShouldBe(0, 0.5);

            foreach (CodeDocument document in (CodeDocument[])[second, shortText, second])
            {
                Show(document);
                LineTop(window, 1).ShouldBe(0, 0.5, $"{document.CurrentSnapshot.Length} characters");
            }
            Show(first);
            LineTop(window, 30).ShouldBe(0, 0.5);

            void Show(CodeDocument document)
            {
                views[editor.Document!] = editor.SaveViewState();
                editor.Document = document;
                if (views.TryGetValue(document, out CodeEditorViewState? view))
                    editor.RestoreViewState(view);
                window.Layout();
                window.Layout();
            }
        });

    [Fact]
    public Task A_read_only_document_shown_while_the_replace_row_is_open_starts_at_its_top() =>
        _ui.Run(() =>
        {
            using CodeDocument first = CodeDocument.Create(CodeLanguage.PlainText, Lines(100));
            using CodeDocument readOnly = CodeDocument.Create(CodeLanguage.Json, "{\n  \"a\": 1\n}");
            var editor = new CodeEditor { Document = first };
            using var window = new EditorWindow(editor);
            ScrollToTop(window, 30);
            editor.OpenSearch(replace: true);
            SearchBar bar = BarOf(window);
            window.Layout();

            editor.Document = readOnly;
            editor.IsReadOnly = true;
            window.Layout();
            window.Layout();

            bar.ReplaceBox.IsEffectivelyVisible.ShouldBeFalse();
            LineTop(window, 1).ShouldBe(0, 0.5);

            // The other way round too.
            editor.IsReadOnly = false;
            editor.Document = first;
            window.Layout();
            editor.IsReadOnly = true;
            editor.Document = readOnly;
            window.Layout();
            window.Layout();
            LineTop(window, 1).ShouldBe(0, 0.5);
        });

    [Fact]
    public Task A_document_whose_view_was_in_the_room_comes_back_there() =>
        _ui.Run(() =>
        {
            using CodeDocument first = CodeDocument.Create(CodeLanguage.PlainText, Lines(100));
            using CodeDocument second = CodeDocument.Create(CodeLanguage.PlainText, Lines(80));
            var editor = new CodeEditor { Document = first };
            using var window = new EditorWindow(editor);
            editor.OpenSearch();
            window.Layout();
            ScrollViewerOf(window).Offset = new Vector(0, 10);
            window.Layout();
            double top = LineTop(window, 1);
            top.ShouldBeGreaterThan(0);
            CodeEditorViewState saved = editor.SaveViewState();

            editor.Document = second;
            window.Layout();
            LineTop(window, 1).ShouldBe(0, 0.5);
            editor.Document = first;
            editor.RestoreViewState(saved);
            window.Layout();
            window.Layout();

            LineTop(window, 1).ShouldBe(top, 0.5);
        });

    /// <summary>The scroll viewer clamps its offset to the smaller extent before it takes the new one.</summary>
    [Fact]
    public Task Less_room_leaves_the_text_where_it_is_where_the_new_extent_allows_it() =>
        _ui.Run(() =>
        {
            // Closing the bar 10 pixels above the end of a long text.
            using EditorWindow window = MarkedText.Show("|" + Lines(100), CodeLanguage.PlainText);
            window.Editor.OpenSearch();
            window.Layout();
            ScrollViewer scrolled = ScrollViewerOf(window);
            scrolled.Offset = new Vector(0, scrolled.Extent.Height - scrolled.Viewport.Height - 10);
            window.Layout();
            double top = LineTop(window, 100);
            window.Press(Key.Escape);
            window.Layout();
            LineTop(window, 100).ShouldBe(top, 0.5);

            // Hiding the replace row with 10 pixels of room showing above a short text.
            using CodeDocument shortText = CodeDocument.Create(CodeLanguage.PlainText, "one\ntwo");
            window.Editor.Document = shortText;
            window.Layout();
            window.Editor.OpenSearch(replace: true);
            SearchBar bar = BarOf(window);
            window.Layout();
            double room = window.Editor.GetVisualDescendants().OfType<TextAreaWithRoom>().Single().Room;
            scrolled.Offset = new Vector(0, room - 10);
            window.Layout();
            LineTop(window, 1).ShouldBe(10, 0.5);
            Click(Named(bar, "Toggle Replace"));
            window.Layout();
            window.Layout();
            bar.ReplaceBox.IsEffectivelyVisible.ShouldBeFalse();
            LineTop(window, 1).ShouldBe(10, 0.5);
        });

    [Fact]
    public Task An_edit_in_another_editor_of_the_document_leaves_the_view_of_one_scrolled_into_the_room_alone() =>
        _ui.Run(() =>
        {
            using CodeDocument document = CodeDocument.Create(CodeLanguage.PlainText, Lines(100));
            var first = new CodeEditor { Document = document };
            var second = new CodeEditor { Document = document };
            Grid.SetColumn(second, 1);
            var both = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Children = { first, second } };
            using var window = new EditorWindow(first, both);
            int line100 = document.CurrentSnapshot.GetOffset(new TextPosition(100, 1));
            first.Selection = new TextSelection(line100);
            first.OpenSearch();
            window.Layout();
            first.GetVisualDescendants().OfType<ScrollViewer>().First(v => v is TextScrollViewer).Offset = default;
            window.Layout();
            TextView view = EditorWindow.TextViewOf(first);
            double top = view.TranslatePoint(new Point(0, -view.ScrollOffset.Y), window.Window)!.Value.Y;
            top.ShouldBeGreaterThan(0);

            second.Selection = new TextSelection(line100);
            EditorWindow.PartOf(second).TextArea.Focus();
            window.Type("x");

            document.CurrentSnapshot.GetText(new TextRange(line100, 1)).ShouldBe("x");
            window.Layout();
            view.TranslatePoint(new Point(0, -view.ScrollOffset.Y), window.Window)!.Value.Y.ShouldBe(top, 0.5);
        });

    /// <summary>The room pushes the text view's bottom out of view, where the text view would keep the caret.</summary>
    [Fact]
    public Task While_the_room_shows_the_caret_stays_in_view_as_it_moves_down() =>
        _ui.Run(() =>
        {
            using EditorWindow window = MarkedText.Show("|" + Lines(100), CodeLanguage.PlainText);
            window.Editor.OpenSearch();
            EditorWindow.PartOf(window.Editor).TextArea.Focus();
            window.Layout();
            ScrollViewerOf(window).Offset = default;
            window.Layout();
            LineTop(window, 1).ShouldBeGreaterThan(0);

            for (int line = 2; line <= 40; line++)
            {
                window.Press(Key.Down);
                window.Layout();
                window.Editor.CaretPosition.Line.ShouldBe(line);
                double bottom = LineTop(window, line) + window.TextView.DefaultLineHeight;
                bottom.ShouldBeLessThanOrEqualTo(window.Window.Bounds.Height + 0.01, $"line {line}");
            }
        });

    [Fact]
    public Task A_match_that_the_bar_selects_is_never_left_under_it() =>
        _ui.Run(async () =>
        {
            // The matches are at the right of their lines, where the bar is.
            string needle = new string('x', 60) + " needle";
            using EditorWindow window = MarkedText.Show(
                "|" + Lines(100, (40, needle), (41, needle)),
                CodeLanguage.PlainText
            );
            ScrollViewer scrolled = ScrollViewerOf(window);
            ScrollToTop(40);
            window.Editor.Selection = new TextSelection(
                window.Editor.Document!.CurrentSnapshot.GetOffset(new TextPosition(40, 1))
            );

            window.Editor.OpenSearch();
            SearchBar bar = BarOf(window);
            window.Type("needle");
            await WaitForSearchAsync(bar, "1 of 2");
            ShouldBeClear(41 - 1);

            // A match at the top of the view, under the bar, that Find Next selects.
            ScrollToTop(41);
            Rect covered = MatchArea(41);
            covered.Intersects(BoundsInWindow(bar)).ShouldBeTrue();
            window.Press(Key.F3);
            window.Editor.Selection.Range.Start.ShouldBe(
                window.Editor.Document!.CurrentSnapshot.GetOffset(new TextPosition(41, 62))
            );
            ShouldBeClear(41);

            void ScrollToTop(int line)
            {
                scrolled.Offset = new Vector(0, scrolled.Offset.Y + LineTop(window, line));
                window.Layout();
            }

            Rect MatchArea(int line)
            {
                int start = window.Editor.Document!.CurrentSnapshot.GetOffset(new TextPosition(line, 62));
                return window.CharacterArea(start).Union(window.CharacterArea(start + 5));
            }

            // Below the bar, give or take the rounding of the text's offsets.
            void ShouldBeClear(int line)
            {
                window.Layout();
                Rect match = MatchArea(line);
                match.Top.ShouldBe(BoundsInWindow(bar).Bottom, 0.01);
                match.Bottom.ShouldBeLessThanOrEqualTo(window.Window.Bounds.Height);
            }
        });

    private static async Task<EditorWindow> ShowAsync(string marked)
    {
        (string text, TextSelection selection) = MarkedText.Parse(marked);
        var window = new EditorWindow(
            new CodeEditor
            {
                Document = CodeDocument.Create(CodeLanguage.PlainText, text),
                ColorTheme = new CodeEditorColorTheme
                {
                    Source = new Uri("avares://Darp.CodeEditor.Tests/Themes/search-bar.json"),
                },
            }
        );
        window.Editor.Selection = selection;
        // The theme loads in the background, its colors with the text area's.
        await Wait.UntilAsync(() =>
            window.TextView.FindAncestorOfType<AvaloniaEdit.TextEditor>()?.Background
                is ISolidColorBrush { Color.R: 0xFF }
        );
        return window;
    }

    private static SearchBar BarOf(EditorWindow window) =>
        window.Editor.GetVisualDescendants().OfType<SearchBar>().Single();

    /// <summary>The bar's button or toggle of <paramref name="name"/>, which screen readers read.</summary>
    private static Control Named(SearchBar bar, string name) =>
        bar.GetVisualDescendants()
            .OfType<Control>()
            .Single(control => control is Button or ToggleButton && AutomationProperties.GetName(control) == name);

    private static TextBlock Count(SearchBar bar) =>
        bar.GetVisualDescendants().OfType<SearchText>().Single(text => text.Text == bar.Count);

    private static void Click(Control button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    /// <summary>The tooltip of <paramref name="control"/>, as it shows when it opens.</summary>
    private static object? TipOf(Control control)
    {
        ToolTip.SetIsOpen(control, true);
        object? tip = ToolTip.GetTip(control);
        ToolTip.SetIsOpen(control, false);
        return tip;
    }

    private static Color? ColorOf(IBrush? brush) => (brush as ISolidColorBrush)?.Color;

    private static ScrollViewer ScrollViewerOf(EditorWindow window) =>
        window.TextView.FindAncestorOfType<ScrollViewer>() ?? throw new InvalidOperationException("No scroll viewer.");

    /// <summary>Scrolls <paramref name="line"/> to the top of the view, past room above the first line.</summary>
    private static void ScrollToTop(EditorWindow window, int line)
    {
        double room = window.Editor.GetVisualDescendants().OfType<TextAreaWithRoom>().Single().Room;
        ScrollViewerOf(window).Offset = new Vector(0, window.TextView.GetVisualTopByDocumentLine(line) + room);
        window.Layout();
        window.Layout();
    }

    /// <summary>Where the window shows the top of <paramref name="line"/>.</summary>
    private static double LineTop(EditorWindow window, int line)
    {
        TextView view = window.TextView;
        var top = new Point(0, view.GetVisualTopByDocumentLine(line) - view.ScrollOffset.Y);
        return (view.TranslatePoint(top, window.Window) ?? throw new InvalidOperationException()).Y;
    }

    /// <summary><paramref name="count"/> lines, with some lines' text in place of their number.</summary>
    private static string Lines(int count, params (int Line, string Text)[] lines) =>
        string.Join(
            "\n",
            Enumerable.Range(1, count).Select(line => lines.FirstOrDefault(l => l.Line == line).Text ?? $"line {line}")
        );

    /// <summary>Styles of an app on the stock controls that the bar must not take.</summary>
    private static void AddHostileStyles(Window window)
    {
        Add<FlyoutPresenter>(new Setter(TemplatedControl.BackgroundProperty, Brushes.Red));
        Add<TextBox>(
            new Setter(TemplatedControl.BackgroundProperty, Brushes.Red),
            new Setter(TemplatedControl.BorderBrushProperty, Brushes.Red),
            new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(4)),
            new Setter(TemplatedControl.PaddingProperty, new Thickness(20)),
            new Setter(Layoutable.MinHeightProperty, 60.0)
        );
        Add<Button>(
            new Setter(TemplatedControl.BackgroundProperty, Brushes.Red),
            new Setter(Layoutable.WidthProperty, 80.0),
            new Setter(Layoutable.HeightProperty, 50.0)
        );
        Add<ToggleButton>(
            new Setter(TemplatedControl.BackgroundProperty, Brushes.Red),
            new Setter(Layoutable.WidthProperty, 80.0),
            new Setter(Layoutable.HeightProperty, 50.0)
        );
        Add<ScrollViewer>(
            new Setter(TemplatedControl.BackgroundProperty, Brushes.Red),
            new Setter(TemplatedControl.PaddingProperty, new Thickness(30))
        );
        Add<Border>(new Setter(Border.BackgroundProperty, Brushes.Red));
        Add<Panel>(new Setter(Panel.BackgroundProperty, Brushes.Red));
        Add<TextBlock>(
            new Setter(TextBlock.FontWeightProperty, FontWeight.Black),
            new Setter(TextBlock.ForegroundProperty, Brushes.Red),
            new Setter(Layoutable.MarginProperty, new Thickness(20))
        );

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
