using Avalonia.Controls;
using Avalonia.Media;
using Darp.CodeEditor.Highlighting;
using Darp.CodeEditor.Loading;

namespace Darp.CodeEditor.Scrolling;

/// <summary>
/// The colors of the text's scroll bars and of the marks under the vertical one's slider, from a VS Code color theme by
/// the keys of <see cref="ColorKeys"/> (<c>scrollbarSlider.*</c>, <c>editorOverviewRuler.*</c>).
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
            theme.Brush(ColorKeys.EditorOverviewRulerBorder),
            theme.Brush(ColorKeys.EditorOverviewRulerErrorForeground),
            theme.Brush(ColorKeys.EditorOverviewRulerWarningForeground),
            theme.Brush(ColorKeys.EditorOverviewRulerInfoForeground),
            theme.Brush(ColorKeys.EditorOverviewRulerFindMatchForeground),
            theme.Brush(ColorKeys.EditorOverviewRulerWordHighlightForeground),
            theme.Brush(ColorKeys.EditorOverviewRulerWordHighlightStrongForeground),
            theme.Brush(ColorKeys.EditorOverviewRulerWordHighlightTextForeground),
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
            theme.Brush(ColorKeys.ScrollbarSliderBackground),
            theme.Brush(ColorKeys.ScrollbarSliderHoverBackground),
            theme.Brush(ColorKeys.ScrollbarSliderActiveBackground)
        );

    /// <summary>Gives the sliders of the bars under <paramref name="resources"/>' owner these colors.</summary>
    public void ApplyTo(IResourceDictionary resources)
    {
        resources["CodeEditorSlider"] = Normal;
        resources["CodeEditorSliderHover"] = Hover;
        resources["CodeEditorSliderActive"] = Active;
    }
}
