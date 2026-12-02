using Avalonia.Controls;
using Avalonia.Media;
using Darp.CodeEditor.Highlighting;
using Darp.CodeEditor.Loading;

namespace Darp.CodeEditor.Search;

/// <summary>
/// The colors of the search bar, from a VS Code color theme by the keys that Monaco's find widget reads, with VS Code's
/// defaults for dark and light themes (<see cref="ThemeColors"/>). The bar's controls read them as resources, which
/// <see cref="ApplyTo"/> sets on the bar.
/// </summary>
internal sealed record SearchBarColors
{
    /// <summary>VS Code's light colors, while the editor's color theme loads.</summary>
    public static SearchBarColors Default { get; } = From(ThemeColors.Light, TextAreaColors.From(ThemeColors.Light));

    /// <summary><c>editorWidget.background</c>.</summary>
    public required IBrush Background { get; init; }

    /// <summary><c>editorWidget.foreground</c>: the count, and the icons of the buttons and toggles.</summary>
    public required IBrush Foreground { get; init; }

    /// <summary><c>widget.border</c>: the bar's frame; null for none, as VS Code's default is for dark and light themes.</summary>
    public required IBrush? Border { get; init; }

    /// <summary>
    /// <c>editorWidget.resizeBorder</c>, else <c>editorWidget.border</c>: the line along the bar's left edge, where
    /// Monaco's bar resizes.
    /// </summary>
    public required IBrush ResizeBorder { get; init; }

    /// <summary><c>input.background</c>.</summary>
    public required IBrush InputBackground { get; init; }

    /// <summary><c>input.foreground</c>: the text in the boxes, and their caret.</summary>
    public required IBrush InputForeground { get; init; }

    /// <summary><c>input.border</c>; transparent where the theme sets none, as in VS Code.</summary>
    public required IBrush InputBorder { get; init; }

    /// <summary><c>input.placeholderForeground</c>.</summary>
    public required IBrush Placeholder { get; init; }

    /// <summary>The text area's selection: selected text in the boxes.</summary>
    public required IBrush Selection { get; init; }

    /// <summary><c>focusBorder</c>: the border of the control that has the keyboard.</summary>
    public required IBrush FocusBorder { get; init; }

    /// <summary><c>inputOption.activeBackground</c>: a toggle that is on.</summary>
    public required IBrush OptionActiveBackground { get; init; }

    /// <summary><c>inputOption.activeBorder</c>.</summary>
    public required IBrush OptionActiveBorder { get; init; }

    /// <summary><c>inputOption.activeForeground</c>.</summary>
    public required IBrush OptionActiveForeground { get; init; }

    /// <summary><c>inputOption.hoverBackground</c>: a toggle under the pointer.</summary>
    public required IBrush OptionHoverBackground { get; init; }

    /// <summary><c>toolbar.hoverBackground</c>: a button under the pointer.</summary>
    public required IBrush ButtonHoverBackground { get; init; }

    /// <summary><c>errorForeground</c>: the count, when there are no results.</summary>
    public required IBrush Error { get; init; }

    /// <summary>Reads the bar's colors of <paramref name="theme"/>, whose text area has <paramref name="text"/>.</summary>
    public static SearchBarColors From(ColorThemeFile theme, TextAreaColors text)
    {
        var colors = new ThemeColors(theme);
        Color foreground = colors.Foreground;
        Color focusBorder = colors.FocusBorder;
        return new SearchBarColors
        {
            Background = Brush(colors.WidgetBackground),
            Foreground = Brush(colors.WidgetForeground),
            Border = Own("widget.border") is { } border ? Brush(border) : null,
            ResizeBorder = Brush(Own("editorWidget.resizeBorder") ?? colors.WidgetBorder),
            InputBackground = Brush(Own("input.background") ?? colors.Default(0xFF3C3C3C, 0xFFFFFFFF)),
            InputForeground = Brush(Own("input.foreground") ?? foreground),
            InputBorder = Brush(Own("input.border") ?? Colors.Transparent),
            Placeholder = Brush(Own("input.placeholderForeground") ?? ThemeColors.Transparent(foreground, 0.5)),
            Selection = text.Selection,
            FocusBorder = Brush(focusBorder),
            OptionActiveBackground = Brush(
                Own("inputOption.activeBackground") ?? ThemeColors.Transparent(focusBorder, colors.IsDark ? 0.4 : 0.2)
            ),
            OptionActiveBorder = Brush(Own("inputOption.activeBorder") ?? ThemeColors.Hex(0xFF007ACC)),
            OptionActiveForeground = Brush(
                Own("inputOption.activeForeground") ?? (colors.IsDark ? Colors.White : Colors.Black)
            ),
            OptionHoverBackground = Brush(Own("inputOption.hoverBackground") ?? colors.Default(0x805A5D5E, 0x50B8B8B8)),
            ButtonHoverBackground = Brush(Own("toolbar.hoverBackground") ?? colors.Default(0x505A5D5E, 0x50B8B8B8)),
            Error = Brush(Own("errorForeground") ?? colors.Default(0xFFF48771, 0xFFA1260D)),
        };

        Color? Own(string key) => colors.Own(key);

        static IBrush Brush(Color color) => ThemeColors.Brush(color);
    }

    /// <summary>Gives the controls of the bar that owns <paramref name="resources"/> these colors.</summary>
    public void ApplyTo(IResourceDictionary resources)
    {
        resources["CodeEditorSearchForeground"] = Foreground;
        resources["CodeEditorSearchInputBackground"] = InputBackground;
        resources["CodeEditorSearchInputForeground"] = InputForeground;
        resources["CodeEditorSearchInputBorder"] = InputBorder;
        resources["CodeEditorSearchPlaceholder"] = Placeholder;
        resources["CodeEditorSearchSelection"] = Selection;
        resources["CodeEditorSearchFocusBorder"] = FocusBorder;
        resources["CodeEditorSearchOptionActiveBackground"] = OptionActiveBackground;
        resources["CodeEditorSearchOptionActiveBorder"] = OptionActiveBorder;
        resources["CodeEditorSearchOptionActiveForeground"] = OptionActiveForeground;
        resources["CodeEditorSearchOptionHoverBackground"] = OptionHoverBackground;
        resources["CodeEditorSearchButtonHoverBackground"] = ButtonHoverBackground;
    }
}
