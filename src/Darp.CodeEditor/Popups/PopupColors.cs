using Avalonia.Media;
using Darp.CodeEditor.Highlighting;
using Darp.CodeEditor.Loading;
using Darp.CodeEditor.Scrolling;
using static Darp.CodeEditor.Loading.ColorThemeFile;

namespace Darp.CodeEditor.Popups;

/// <summary>
/// The colors of the editor's popups, from a VS Code color theme by VS Code's keys: completion's list and details, the
/// hover and signature help. Keys that the theme leaves out take VS Code's defaults for dark or light themes, resolved
/// as VS Code's color registry resolves them, so that a theme made for VS Code looks as it does there.
/// </summary>
internal sealed record PopupColors
{
    /// <summary>VS Code's light colors, while the editor's color theme loads.</summary>
    public static PopupColors Default { get; } = From(LightDefaults, TextAreaColors.From(LightDefaults));

    /// <summary><c>widget.shadow</c>, as a shadow around popups.</summary>
    public required BoxShadows Shadow { get; init; }

    /// <summary><c>editorSuggestWidget.background</c>.</summary>
    public required IBrush SuggestBackground { get; init; }

    /// <summary><c>editorSuggestWidget.border</c>.</summary>
    public required IBrush SuggestBorder { get; init; }

    /// <summary><c>editorSuggestWidget.foreground</c>.</summary>
    public required IBrush SuggestForeground { get; init; }

    /// <summary><c>editorSuggestWidget.selectedBackground</c>.</summary>
    public required IBrush SuggestSelectedBackground { get; init; }

    /// <summary><c>editorSuggestWidget.selectedForeground</c>.</summary>
    public required IBrush SuggestSelectedForeground { get; init; }

    /// <summary><c>editorSuggestWidget.selectedIconForeground</c>; null keeps the icon's own color.</summary>
    public required IBrush? SuggestSelectedIconForeground { get; init; }

    /// <summary><c>editorSuggestWidget.highlightForeground</c>: the characters that matched.</summary>
    public required IBrush SuggestHighlight { get; init; }

    /// <summary><c>editorSuggestWidget.focusHighlightForeground</c>: the characters that matched, in the selected row.</summary>
    public required IBrush SuggestFocusHighlight { get; init; }

    /// <summary><c>list.hoverBackground</c>: the row under the pointer.</summary>
    public required IBrush ListHoverBackground { get; init; }

    /// <summary><c>editorHoverWidget.background</c>: behind every popup of code and docs, the code included.</summary>
    public required IBrush HoverBackground { get; init; }

    /// <summary><c>editorHoverWidget.foreground</c>: the docs' text, muted.</summary>
    public required IBrush HoverForeground { get; init; }

    /// <summary>
    /// <c>editorHoverWidget.border</c>, also the line between code and the docs below it and between a popup's parts.
    /// </summary>
    public required IBrush HoverBorder { get; init; }

    /// <summary><c>editorHoverWidget.highlightForeground</c>: signature help's active parameter.</summary>
    public required IBrush HoverHighlight { get; init; }

    /// <summary>The text area's foreground: code without a token color of its own.</summary>
    public required IBrush CodeForeground { get; init; }

    /// <summary><c>textCodeBlock.background</c>: behind code spans in text.</summary>
    public required IBrush CodeSpanBackground { get; init; }

    /// <summary><c>textLink.foreground</c>.</summary>
    public required IBrush Link { get; init; }

    /// <summary><c>problemsErrorIcon.foreground</c>: the icon of an error in a hover.</summary>
    public required IBrush ErrorIcon { get; init; }

    /// <summary><c>problemsWarningIcon.foreground</c>: the icon of a warning in a hover.</summary>
    public required IBrush WarningIcon { get; init; }

    /// <summary><c>problemsInfoIcon.foreground</c>: the icon of information or a hint in a hover.</summary>
    public required IBrush InfoIcon { get; init; }

    /// <summary><c>focusBorder</c>: the border of a popup that has the keyboard.</summary>
    public required IBrush FocusBorder { get; init; }

    /// <summary>The text area's selection: selected text in a hover.</summary>
    public required IBrush Selection { get; init; }

    /// <summary><c>scrollbarSlider.*</c>, as the text's scroll bars have them.</summary>
    public required SliderColors Slider { get; init; }

    /// <summary>Reads the popups' colors of <paramref name="theme"/>, whose text area has <paramref name="text"/>.</summary>
    public static PopupColors From(ColorThemeFile theme, TextAreaColors text)
    {
        Color listHighlight = theme.Get("list.highlightForeground", 0xFF2AAAFF, 0xFF0066BF);
        Color listFocusHighlight =
            theme.IsDark || theme.GetOrDefault("list.activeSelectionBackground") is not null
                ? theme.Get("list.focusHighlightForeground", listHighlight)
                : theme.Get("list.focusHighlightForeground", 0xFFBBE7FF);
        Color? selectedBackground = theme.GetOrDefault("editorSuggestWidget.selectedBackground");
        return new PopupColors
        {
            Shadow = new BoxShadows(
                new BoxShadow
                {
                    Blur = 8,
                    Spread = 2,
                    Color = theme.Get("widget.shadow", 0x5C000000, 0x29000000),
                }
            ),
            SuggestBackground = Brush(theme.Get("editorSuggestWidget.background", theme.EditorWidgetBackground)),
            SuggestBorder = Brush(theme.Get("editorSuggestWidget.border", theme.EditorWidgetBorder)),
            SuggestForeground = Brush(theme.GetOrDefault("editorSuggestWidget.foreground")) ?? text.Foreground,
            // The selected row's colors come from the list's selection by way of the quick input's. Themes may still
            // set the quick input's background by its deprecated key.
            SuggestSelectedBackground = Brush(
                selectedBackground
                    ?? theme.GetOrDefault("quickInputList.focusBackground")
                    ?? theme.GetOrDefault("quickInput.list.focusBackground")
                    ?? theme.Get("list.activeSelectionBackground", 0xFF04395E, 0xFF0060C0)
            ),
            SuggestSelectedForeground = Brush(
                theme.GetOrDefault("editorSuggestWidget.selectedForeground")
                    ?? theme.GetOrDefault("quickInputList.focusForeground")
                    ?? theme.Get("list.activeSelectionForeground", 0xFFFFFFFF)
            ),
            SuggestSelectedIconForeground = Brush(
                theme.GetOrDefault("editorSuggestWidget.selectedIconForeground")
                    ?? theme.GetOrDefault("quickInputList.focusIconForeground")
                    ?? theme.GetOrDefault("list.activeSelectionIconForeground")
            ),
            SuggestHighlight = Brush(theme.Get("editorSuggestWidget.highlightForeground", listHighlight)),
            // The matches in the selected row take the quick input's color, unless the theme sets the row's background.
            SuggestFocusHighlight = Brush(
                theme.Get(
                    "editorSuggestWidget.focusHighlightForeground",
                    selectedBackground is null
                        ? theme.Get("quickInputList.focusHighlightForeground", listFocusHighlight)
                        : listFocusHighlight
                )
            ),
            ListHoverBackground = Brush(theme.Get("list.hoverBackground", 0xFF2A2D2E, 0xFFF0F0F0)),
            HoverBackground = Brush(theme.Get("editorHoverWidget.background", theme.EditorWidgetBackground)),
            HoverForeground = Brush(theme.Get("editorHoverWidget.foreground", theme.EditorWidgetForeground)),
            HoverBorder = Brush(theme.Get("editorHoverWidget.border", theme.EditorWidgetBorder)),
            HoverHighlight = Brush(theme.Get("editorHoverWidget.highlightForeground", listHighlight)),
            CodeForeground = text.Foreground,
            CodeSpanBackground = Brush(theme.Get("textCodeBlock.background", 0x660A0A0A, 0x66DCDCDC)),
            Link = Brush(theme.Get("textLink.foreground", 0xFF3794FF, 0xFF006AB1)),
            ErrorIcon = Brush(theme.Get("problemsErrorIcon.foreground", theme.EditorErrorForeground)),
            WarningIcon = Brush(theme.Get("problemsWarningIcon.foreground", theme.EditorWarningForeground)),
            InfoIcon = Brush(theme.Get("problemsInfoIcon.foreground", theme.EditorInfoForeground)),
            FocusBorder = Brush(theme.FocusBorder),
            Selection = text.Selection,
            Slider = SliderColors.From(theme),
        };
    }
}
