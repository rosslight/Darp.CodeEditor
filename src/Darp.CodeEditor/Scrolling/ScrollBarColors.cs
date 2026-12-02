using Avalonia.Controls;
using Avalonia.Media;
using Darp.CodeEditor.Highlighting;
using Darp.CodeEditor.Loading;
using static Darp.CodeEditor.Loading.ColorThemeFile;

namespace Darp.CodeEditor.Scrolling;

/// <summary>
/// The colors of the text's scroll bars and of the marks under the vertical one's slider, from a VS Code color theme by
/// VS Code's keys (<c>scrollbarSlider.*</c>, <c>editorOverviewRuler.*</c>). Keys that the theme leaves out take VS Code's
/// defaults, through the keys that VS Code falls back on, as its color registry resolves them.
/// </summary>
/// <param name="Slider">The slider, of the popups' scroll bars too.</param>
/// <param name="Border">The line at the marks' left edge.</param>
/// <param name="Error">The marks of errors.</param>
/// <param name="Warning">The marks of warnings.</param>
/// <param name="Information">The marks of information.</param>
/// <param name="FindMatch">The marks of search matches.</param>
/// <param name="WordHighlight">The marks of occurrences that read the symbol at the caret.</param>
/// <param name="WordHighlightStrong">The marks of occurrences that write it.</param>
/// <param name="WordHighlightText">The marks of occurrences of the word at the caret, without a server's.</param>
/// <param name="Caret">The caret's mark, drawn at <see cref="CaretOpacity"/>.</param>
internal sealed record ScrollBarColors(
    SliderColors Slider,
    IBrush Border,
    IBrush Error,
    IBrush Warning,
    IBrush Information,
    IBrush FindMatch,
    IBrush WordHighlight,
    IBrush WordHighlightStrong,
    IBrush WordHighlightText,
    IBrush Caret
)
{
    /// <summary>The caret's mark is the caret's color at 70 %, as in VS Code.</summary>
    public const double CaretOpacity = 0.7;

    /// <summary>Reads the colors of <paramref name="theme"/>, whose text area has <paramref name="text"/>.</summary>
    public static ScrollBarColors From(ColorThemeFile theme, TextAreaColors text) =>
        new(
            SliderColors.From(theme),
            Brush(theme["editorOverviewRuler.border"] ?? Color.FromUInt32(0x4D7F7F7F)),
            Brush(theme["editorOverviewRuler.errorForeground"] ?? Color.FromUInt32(0xB3FF1212)),
            Brush(theme["editorOverviewRuler.warningForeground"] ?? theme.EditorWarningForeground),
            Brush(theme["editorOverviewRuler.infoForeground"] ?? theme.EditorInfoForeground),
            Brush(theme["editorOverviewRuler.findMatchForeground"] ?? Color.FromUInt32(0x7ED18616)),
            Brush(theme["editorOverviewRuler.wordHighlightForeground"] ?? Color.FromUInt32(0xCCA0A0A0)),
            Brush(theme["editorOverviewRuler.wordHighlightStrongForeground"] ?? Color.FromUInt32(0xCCC0A0C0)),
            Brush(
                theme["editorOverviewRuler.wordHighlightTextForeground"]
                    ?? theme["editorOverviewRuler.selectionHighlightForeground"]
                    ?? Color.FromUInt32(0xCCA0A0A0)
            ),
            text.Caret
        );
}

/// <summary>
/// A scroll bar's slider: <c>scrollbarSlider.background</c> at rest, <c>.hoverBackground</c> under the pointer and
/// <c>.activeBackground</c> while dragged. The slider's theme reads them as resources, which <see cref="ApplyTo"/> sets
/// where its bars are.
/// </summary>
internal sealed record SliderColors(IBrush Normal, IBrush Hover, IBrush Active)
{
    public static SliderColors From(ColorThemeFile theme) =>
        new(
            Brush(theme["scrollbarSlider.background"] ?? theme.Default(0x66797979, 0x66646464)),
            Brush(theme["scrollbarSlider.hoverBackground"] ?? Color.FromUInt32(0xB3646464)),
            Brush(theme["scrollbarSlider.activeBackground"] ?? theme.Default(0x66BFBFBF, 0x99000000))
        );

    /// <summary>Gives the sliders of the bars under <paramref name="resources"/>' owner these colors.</summary>
    public void ApplyTo(IResourceDictionary resources)
    {
        resources["CodeEditorSlider"] = Normal;
        resources["CodeEditorSliderHover"] = Hover;
        resources["CodeEditorSliderActive"] = Active;
    }
}
