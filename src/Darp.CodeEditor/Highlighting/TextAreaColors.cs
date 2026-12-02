using Avalonia.Media;
using Darp.CodeEditor.Loading;
using static Darp.CodeEditor.Loading.ColorThemeFile;

namespace Darp.CodeEditor.Highlighting;

/// <summary>
/// The colors of the text area besides the tokens, from a VS Code theme. Colors the theme leaves out take VS Code's
/// defaults for dark or light themes, as VS Code shows them.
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
        Color? currentLine = theme.GetOrDefault("editor.lineHighlightBackground");
        Color wordHighlight = theme.Get("editor.wordHighlightBackground", 0xB8575757, 0x40575757);
        Color? wordHighlightBorder = theme.GetOrDefault("editor.wordHighlightBorder");
        return new TextAreaColors(
            Brush(theme.Get("editor.background", 0xFF1E1E1E, 0xFFFFFFFF)),
            Brush(theme.Get("editor.foreground", 0xFFBBBBBB, 0xFF333333)),
            Brush(theme.Get("editor.selectionBackground", 0xFF264F78, 0xFFADD6FF)),
            Brush(theme.Get("editorCursor.foreground", 0xFFAEAFAD, 0xFF000000)),
            Brush(theme.Get("editorLineNumber.foreground", 0xFF858585, 0xFF237893)),
            // Transparent rather than none: AvaloniaEdit draws its own colors otherwise.
            Brush(currentLine ?? default),
            // As in VS Code, the default border shows only around a line without a background of its own.
            Pen(
                currentLine is null
                    ? theme.Get("editor.lineHighlightBorder", 0xFF282828, 0xFFEEEEEE)
                    : theme.GetOrDefault("editor.lineHighlightBorder") ?? default
            ),
            Brush(theme.Get("editorBracketMatch.background", 0x1A006400)),
            Pen(theme.Get("editorBracketMatch.border", 0xFF888888, 0xFFB9B9B9)),
            Brush(theme.Get("editorWhitespace.foreground", 0x29E3E4E2, 0x33333333)),
            Brush(theme.Get("editor.findMatchBackground", 0xFF515C6A, 0xFFA8AC94)),
            Pen(theme.GetOrDefault("editor.findMatchBorder")),
            Brush(theme.Get("editor.findMatchHighlightBackground", 0x55EA5C00)),
            Pen(theme.GetOrDefault("editor.findMatchHighlightBorder")),
            Brush(theme.EditorErrorForeground),
            Brush(theme.EditorWarningForeground),
            Brush(theme.EditorInfoForeground),
            Brush(theme.Get("editorHint.foreground", 0xB3EEEEEE, 0xFF6C6C6C)),
            Brush(theme.Get("editor.snippetTabstopHighlightBackground", 0x4D7C7C7C, 0x330A3264)),
            Pen(theme.GetOrDefault("editor.snippetTabstopHighlightBorder")),
            Brush(theme.GetOrDefault("editor.snippetFinalTabstopHighlightBackground")),
            Pen(theme.Get("editor.snippetFinalTabstopHighlightBorder", 0xFF525252, 0x800A3264)),
            Brush(wordHighlight),
            Pen(wordHighlightBorder),
            Brush(theme.Get("editor.wordHighlightStrongBackground", 0xB8004972, 0x400E639C)),
            Pen(theme.GetOrDefault("editor.wordHighlightStrongBorder")),
            Brush(theme.Get("editor.wordHighlightTextBackground", wordHighlight)),
            Pen(theme.GetOrDefault("editor.wordHighlightTextBorder") ?? wordHighlightBorder)
        );
    }
}
