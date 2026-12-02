using Avalonia.Media;
using Darp.CodeEditor.Highlighting;
using Darp.CodeEditor.Loading;
using Darp.CodeEditor.Scrolling;

namespace Darp.CodeEditor.Popups;

/// <summary>
/// The colors of the editor's popups, from a VS Code color theme by the keys of <see cref="ColorKeys"/>: completion's
/// list and details, the hover and signature help.
/// </summary>
internal sealed record PopupColors
{
    /// <summary>VS Code's light colors, while the editor's color theme loads.</summary>
    public static PopupColors Default { get; } =
        From(ColorThemeFile.LightDefaults, TextAreaColors.From(ColorThemeFile.LightDefaults));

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
    public static PopupColors From(ColorThemeFile theme, TextAreaColors text) =>
        new()
        {
            Shadow = new BoxShadows(
                new BoxShadow
                {
                    Blur = 8,
                    Spread = 2,
                    Color = theme.Resolve(ColorKeys.WidgetShadow),
                }
            ),
            SuggestBackground = theme.Brush(ColorKeys.EditorSuggestWidgetBackground),
            SuggestBorder = theme.Brush(ColorKeys.EditorSuggestWidgetBorder),
            SuggestForeground = theme.Brush(ColorKeys.EditorSuggestWidgetForeground),
            SuggestSelectedBackground = theme.Brush(ColorKeys.EditorSuggestWidgetSelectedBackground),
            SuggestSelectedForeground = theme.Brush(ColorKeys.EditorSuggestWidgetSelectedForeground),
            SuggestSelectedIconForeground = theme.Brush(ColorKeys.EditorSuggestWidgetSelectedIconForeground),
            SuggestHighlight = theme.Brush(ColorKeys.EditorSuggestWidgetHighlightForeground),
            SuggestFocusHighlight = theme.Brush(ColorKeys.EditorSuggestWidgetFocusHighlightForeground),
            ListHoverBackground = theme.Brush(ColorKeys.ListHoverBackground),
            HoverBackground = theme.Brush(ColorKeys.EditorHoverWidgetBackground),
            HoverForeground = theme.Brush(ColorKeys.EditorHoverWidgetForeground),
            HoverBorder = theme.Brush(ColorKeys.EditorHoverWidgetBorder),
            HoverHighlight = theme.Brush(ColorKeys.EditorHoverWidgetHighlightForeground),
            CodeForeground = text.Foreground,
            CodeSpanBackground = theme.Brush(ColorKeys.TextCodeBlockBackground),
            Link = theme.Brush(ColorKeys.TextLinkForeground),
            ErrorIcon = theme.Brush(ColorKeys.ProblemsErrorIconForeground),
            WarningIcon = theme.Brush(ColorKeys.ProblemsWarningIconForeground),
            InfoIcon = theme.Brush(ColorKeys.ProblemsInfoIconForeground),
            FocusBorder = theme.Brush(ColorKeys.FocusBorder),
            Selection = text.Selection,
            Slider = SliderColors.From(theme),
        };
}
