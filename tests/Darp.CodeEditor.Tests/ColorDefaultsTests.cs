using Avalonia.Media;
using Darp.CodeEditor.Highlighting;
using Darp.CodeEditor.Loading;
using Darp.CodeEditor.Popups;
using TextMateSharp.Internal.Themes;

namespace Darp.CodeEditor.Tests;

/// <summary>A theme's color of a key is its own, else VS Code's default, by way of the keys that the default names.</summary>
public sealed class ColorDefaultsTests
{
    [Fact]
    public void A_key_the_theme_leaves_out_takes_the_default_of_the_keys_it_names()
    {
        // The hover's border is the widgets' border, which is their foreground at 20 %, which is the foreground.
        ColorOf(Popups(("editor.background", "#FFFFFF")).HoverBorder).ShouldBe(Hex("#61616133"));
        ColorOf(Popups(("editor.background", "#1E1E1E")).HoverBorder).ShouldBe(Hex("#CCCCCC33"));
        ColorOf(Popups(("foreground", "#102030")).HoverBorder).ShouldBe(Hex("#10203033"));
        ColorOf(Popups(("foreground", "#102030"), ("editorWidget.border", "#405060")).HoverBorder)
            .ShouldBe(Hex("#405060"));
    }

    [Fact]
    public void A_key_without_a_default_has_a_color_only_where_the_theme_sets_it_or_a_key_it_falls_back_on()
    {
        Popups().SuggestSelectedIconForeground.ShouldBeNull();
        ColorOf(Popups(("list.activeSelectionIconForeground", "#102030")).SuggestSelectedIconForeground)
            .ShouldBe(Hex("#102030"));
    }

    [Fact]
    public void Completions_selected_row_highlights_its_matches_as_the_list_where_the_theme_sets_the_rows_background()
    {
        // The row's background is the quick input's unless the theme sets the widget's own, and its matches follow.
        (string, string) quickInput = ("quickInputList.focusHighlightForeground", "#102030");
        (string, string) list = ("list.focusHighlightForeground", "#405060");
        ColorOf(Popups(quickInput, list).SuggestFocusHighlight).ShouldBe(Hex("#102030"));
        ColorOf(Popups(quickInput, list, ("editorSuggestWidget.selectedBackground", "#708090")).SuggestFocusHighlight)
            .ShouldBe(Hex("#405060"));
    }

    [Fact]
    public void Completions_selected_row_takes_the_deprecated_quick_input_key_before_the_lists_selection()
    {
        (string, string) list = ("list.activeSelectionBackground", "#405060");
        ColorOf(Popups(list).SuggestSelectedBackground).ShouldBe(Hex("#405060"));
        ColorOf(Popups(list, ("quickInput.list.focusBackground", "#102030")).SuggestSelectedBackground)
            .ShouldBe(Hex("#102030"));
    }

    private static PopupColors Popups(params (string Key, string Color)[] colors)
    {
        var theme = new ColorThemeFile(
            new ThemeRaw(),
            [],
            colors.ToDictionary(color => color.Key, color => Hex(color.Color)),
            new Dictionary<string, SemanticTokenStyle>()
        );
        return PopupColors.From(theme, TextAreaColors.From(theme));
    }

    private static Color ColorOf(IBrush? brush) =>
        brush.ShouldBeAssignableTo<ISolidColorBrush>().ShouldNotBeNull().Color;

    /// <summary>A color as VS Code writes it, with the alpha last.</summary>
    private static Color Hex(string color) =>
        ColorThemeFile.TryParseColor(color, out Color parsed) ? parsed : throw new ArgumentException(color);
}
