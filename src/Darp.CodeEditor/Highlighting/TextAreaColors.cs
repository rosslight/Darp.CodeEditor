using Avalonia.Media;
using Avalonia.Media.Immutable;
using Darp.CodeEditor.Loading;

namespace Darp.CodeEditor.Highlighting;

/// <summary>
/// The colors of the text area besides the tokens, from a VS Code color theme by the keys of <see cref="ColorKeys"/>.
/// </summary>
/// <param name="Background">The text area's background.</param>
/// <param name="Foreground">Text without a token color of its own.</param>
/// <param name="Selection">The background of the selection.</param>
/// <param name="Caret">The caret.</param>
/// <param name="LineNumbers">The line numbers in the left margin.</param>
/// <param name="CurrentLineBackground">The background of the caret's line.</param>
/// <param name="CurrentLineBorder">The border around the caret's line.</param>
/// <param name="BracketMatchBackground">The box around a bracket next to the caret and its match.</param>
/// <param name="BracketMatchBorder">The border of that box.</param>
/// <param name="Whitespace">The dots and arrows of spaces and tabs inside the selection.</param>
/// <param name="FindMatch">The background of the current search match.</param>
/// <param name="FindMatchBorder">Its border, if the theme has one.</param>
/// <param name="FindMatchHighlight">The background of the other search matches.</param>
/// <param name="FindMatchHighlightBorder">Their border, if the theme has one.</param>
/// <param name="Error">The squiggles under errors.</param>
/// <param name="Warning">The squiggles under warnings.</param>
/// <param name="Information">The squiggles under information.</param>
/// <param name="Hint">The dots under hints.</param>
/// <param name="SnippetTabStop">The background of a snippet's stops.</param>
/// <param name="SnippetTabStopBorder">Their border, if the theme has one.</param>
/// <param name="SnippetFinalTabStop">The background of a snippet's final stop, if the theme has one.</param>
/// <param name="SnippetFinalTabStopBorder">Its border.</param>
/// <param name="WordHighlight">The background of an occurrence that reads the symbol at the caret.</param>
/// <param name="WordHighlightBorder">Its border, if the theme has one.</param>
/// <param name="WordHighlightStrong">The background of an occurrence that writes it.</param>
/// <param name="WordHighlightStrongBorder">Its border, if the theme has one.</param>
/// <param name="WordHighlightText">The background of an occurrence of the word at the caret, without a server's.</param>
/// <param name="WordHighlightTextBorder">Its border, if the theme has one.</param>
internal sealed record TextAreaColors(
    IBrush Background,
    IBrush Foreground,
    IBrush Selection,
    IBrush Caret,
    IBrush LineNumbers,
    IBrush CurrentLineBackground,
    IPen CurrentLineBorder,
    IBrush BracketMatchBackground,
    IPen BracketMatchBorder,
    IBrush Whitespace,
    IBrush FindMatch,
    IPen? FindMatchBorder,
    IBrush FindMatchHighlight,
    IPen? FindMatchHighlightBorder,
    IBrush Error,
    IBrush Warning,
    IBrush Information,
    IBrush Hint,
    IBrush SnippetTabStop,
    IPen? SnippetTabStopBorder,
    IBrush? SnippetFinalTabStop,
    IPen SnippetFinalTabStopBorder,
    IBrush WordHighlight,
    IPen? WordHighlightBorder,
    IBrush WordHighlightStrong,
    IPen? WordHighlightStrongBorder,
    IBrush WordHighlightText,
    IPen? WordHighlightTextBorder
)
{
    /// <summary>Reads the colors of <paramref name="theme"/>.</summary>
    public static TextAreaColors From(ColorThemeFile theme)
    {
        Color? currentLine = theme.Resolve(ColorKeys.EditorLineHighlightBackground);
        // As in VS Code, the default border shows only around a line without a background of its own.
        Color currentLineBorder =
            currentLine is null || theme.Defines(ColorKeys.EditorLineHighlightBorder)
                ? theme.Resolve(ColorKeys.EditorLineHighlightBorder)
                : default;
        return new TextAreaColors(
            theme.Brush(ColorKeys.EditorBackground),
            theme.Brush(ColorKeys.EditorForeground),
            theme.Brush(ColorKeys.EditorSelectionBackground),
            theme.Brush(ColorKeys.EditorCursorForeground),
            theme.Brush(ColorKeys.EditorLineNumberForeground),
            // Transparent rather than none: AvaloniaEdit draws its own colors otherwise.
            new ImmutableSolidColorBrush(currentLine ?? default),
            new ImmutablePen(new ImmutableSolidColorBrush(currentLineBorder)),
            theme.Brush(ColorKeys.EditorBracketMatchBackground),
            theme.Pen(ColorKeys.EditorBracketMatchBorder),
            theme.Brush(ColorKeys.EditorWhitespaceForeground),
            theme.Brush(ColorKeys.EditorFindMatchBackground),
            theme.Pen(ColorKeys.EditorFindMatchBorder),
            theme.Brush(ColorKeys.EditorFindMatchHighlightBackground),
            theme.Pen(ColorKeys.EditorFindMatchHighlightBorder),
            theme.Brush(ColorKeys.EditorErrorForeground),
            theme.Brush(ColorKeys.EditorWarningForeground),
            theme.Brush(ColorKeys.EditorInfoForeground),
            theme.Brush(ColorKeys.EditorHintForeground),
            theme.Brush(ColorKeys.EditorSnippetTabstopHighlightBackground),
            theme.Pen(ColorKeys.EditorSnippetTabstopHighlightBorder),
            theme.Brush(ColorKeys.EditorSnippetFinalTabstopHighlightBackground),
            theme.Pen(ColorKeys.EditorSnippetFinalTabstopHighlightBorder),
            theme.Brush(ColorKeys.EditorWordHighlightBackground),
            theme.Pen(ColorKeys.EditorWordHighlightBorder),
            theme.Brush(ColorKeys.EditorWordHighlightStrongBackground),
            theme.Pen(ColorKeys.EditorWordHighlightStrongBorder),
            theme.Brush(ColorKeys.EditorWordHighlightTextBackground),
            theme.Pen(ColorKeys.EditorWordHighlightTextBorder)
        );
    }
}
