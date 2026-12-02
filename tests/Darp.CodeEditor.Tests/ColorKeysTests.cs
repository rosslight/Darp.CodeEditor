using Avalonia.Media;
using Darp.CodeEditor.Loading;
using TextMateSharp.Internal.Themes;

namespace Darp.CodeEditor.Tests;

/// <summary>A theme's color of a key is its own, else VS Code's default, by way of the keys that the default names.</summary>
public sealed class ColorKeysTests
{
    [Fact]
    public void A_key_the_theme_leaves_out_takes_the_default_of_the_keys_it_names()
    {
        // The hover's border is the widgets' border, which is their foreground at 20 %, which is the foreground.
        Theme(("editor.background", "#FFFFFF")).Resolve(ColorKeys.EditorHoverWidgetBorder).ShouldBe(Hex("#61616133"));
        Theme(("editor.background", "#1E1E1E")).Resolve(ColorKeys.EditorHoverWidgetBorder).ShouldBe(Hex("#CCCCCC33"));
        Theme(("foreground", "#102030")).Resolve(ColorKeys.EditorHoverWidgetBorder).ShouldBe(Hex("#10203033"));
        Theme(("foreground", "#102030"), ("editorWidget.border", "#405060"))
            .Resolve(ColorKeys.EditorHoverWidgetBorder)
            .ShouldBe(Hex("#405060"));
    }

    [Fact]
    public void A_key_without_a_default_has_a_color_only_where_the_theme_sets_it_or_a_key_it_falls_back_on()
    {
        Theme().Resolve(ColorKeys.EditorSuggestWidgetSelectedIconForeground).ShouldBeNull();
        Theme(("list.activeSelectionIconForeground", "#102030"))
            .Resolve(ColorKeys.EditorSuggestWidgetSelectedIconForeground)
            .ShouldBe(Hex("#102030"));
    }

    [Fact]
    public void Completions_selected_row_highlights_its_matches_as_the_list_where_the_theme_sets_the_rows_background()
    {
        // The row's background is the quick input's unless the theme sets the widget's own, and its matches follow.
        (string, string) quickInput = ("quickInputList.focusHighlightForeground", "#102030");
        (string, string) list = ("list.focusHighlightForeground", "#405060");
        Theme(quickInput, list).Resolve(ColorKeys.EditorSuggestWidgetFocusHighlightForeground).ShouldBe(Hex("#102030"));
        Theme(quickInput, list, ("editorSuggestWidget.selectedBackground", "#708090"))
            .Resolve(ColorKeys.EditorSuggestWidgetFocusHighlightForeground)
            .ShouldBe(Hex("#405060"));
    }

    [Fact]
    public void Completions_selected_row_takes_the_deprecated_quick_input_key_before_the_lists_selection()
    {
        (string, string) list = ("list.activeSelectionBackground", "#405060");
        Theme(list).Resolve(ColorKeys.EditorSuggestWidgetSelectedBackground).ShouldBe(Hex("#405060"));
        Theme(list, ("quickInput.list.focusBackground", "#102030"))
            .Resolve(ColorKeys.EditorSuggestWidgetSelectedBackground)
            .ShouldBe(Hex("#102030"));
    }

    private static ColorThemeFile Theme(params (string Key, string Color)[] colors) =>
        new(
            new ThemeRaw(),
            [],
            colors.ToDictionary(color => color.Key, color => Hex(color.Color)),
            new Dictionary<string, SemanticTokenStyle>()
        );

    /// <summary>A color as VS Code writes it, with the alpha last.</summary>
    private static Color Hex(string color) =>
        ColorThemeFile.TryParseColor(color, out Color parsed) ? parsed : throw new ArgumentException(color);
}
