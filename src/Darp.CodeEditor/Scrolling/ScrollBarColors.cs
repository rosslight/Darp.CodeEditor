using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Darp.CodeEditor.Highlighting;
using Darp.CodeEditor.Loading;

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
    public static ScrollBarColors From(ColorThemeFile theme, TextAreaColors text)
    {
        IReadOnlyDictionary<string, Color> colors = theme.Colors;
        bool dark = TextAreaColors.IsDark(theme);
        Color selectionHighlight = Own("editorOverviewRuler.selectionHighlightForeground") ?? Hex(0xCCA0A0A0);
        return new ScrollBarColors(
            SliderColors.From(theme),
            Brush(Own("editorOverviewRuler.border") ?? Hex(0x4D7F7F7F)),
            Brush(Own("editorOverviewRuler.errorForeground") ?? Hex(0xB3FF1212)),
            Brush(
                Own("editorOverviewRuler.warningForeground")
                    ?? Own("editorWarning.foreground")
                    ?? Hex(dark ? 0xFFCCA700 : 0xFFBF8803)
            ),
            Brush(
                Own("editorOverviewRuler.infoForeground")
                    ?? Own("editorInfo.foreground")
                    ?? Hex(dark ? 0xFF59A4F9 : 0xFF0063D3)
            ),
            Brush(Own("editorOverviewRuler.findMatchForeground") ?? Hex(0x7ED18616)),
            Brush(Own("editorOverviewRuler.wordHighlightForeground") ?? Hex(0xCCA0A0A0)),
            Brush(Own("editorOverviewRuler.wordHighlightStrongForeground") ?? Hex(0xCCC0A0C0)),
            Brush(Own("editorOverviewRuler.wordHighlightTextForeground") ?? selectionHighlight),
            text.Caret
        );

        Color? Own(string key) => colors.TryGetValue(key, out Color color) ? color : null;
    }

    private static Color Hex(uint argb) => Color.FromUInt32(argb);

    private static ImmutableSolidColorBrush Brush(Color color) => new(color);
}

/// <summary>
/// A scroll bar's slider: <c>scrollbarSlider.background</c> at rest, <c>.hoverBackground</c> under the pointer and
/// <c>.activeBackground</c> while dragged. The slider's theme reads them as resources, which <see cref="ApplyTo"/> sets
/// where its bars are.
/// </summary>
internal sealed record SliderColors(IBrush Normal, IBrush Hover, IBrush Active)
{
    public static SliderColors From(ColorThemeFile theme)
    {
        bool dark = TextAreaColors.IsDark(theme);
        return new SliderColors(
            Brush("scrollbarSlider.background", dark ? 0x66797979u : 0x66646464u),
            Brush("scrollbarSlider.hoverBackground", 0xB3646464),
            Brush("scrollbarSlider.activeBackground", dark ? 0x66BFBFBF : 0x99000000)
        );

        ImmutableSolidColorBrush Brush(string key, uint fallback) =>
            new(theme.Colors.TryGetValue(key, out Color color) ? color : Color.FromUInt32(fallback));
    }

    /// <summary>Gives the sliders of the bars under <paramref name="resources"/>' owner these colors.</summary>
    public void ApplyTo(IResourceDictionary resources)
    {
        resources["CodeEditorSlider"] = Normal;
        resources["CodeEditorSliderHover"] = Hover;
        resources["CodeEditorSliderActive"] = Active;
    }
}
