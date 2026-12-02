using Avalonia.Media;
using Avalonia.Media.Immutable;
using Darp.CodeEditor.Loading;
using TextMateSharp.Internal.Themes;

namespace Darp.CodeEditor.Highlighting;

/// <summary>
/// A VS Code color theme's colors by VS Code's keys, for the editor's own controls. A key that the theme leaves out takes
/// VS Code's default for dark or light themes, by way of the keys that VS Code falls back on, as its color registry
/// resolves them, so that a theme made for VS Code looks as it does there.
/// </summary>
internal readonly struct ThemeColors
{
    private readonly IReadOnlyDictionary<string, Color> _colors;

    public ThemeColors(ColorThemeFile theme)
    {
        _colors = theme.Colors;
        IsDark = TextAreaColors.IsDark(theme);
    }

    /// <summary>A light theme that sets nothing but its background: VS Code's light defaults, while a theme loads.</summary>
    public static ColorThemeFile Light { get; } =
        new(
            new ThemeRaw(),
            [],
            new Dictionary<string, Color> { ["editor.background"] = Colors.White },
            new Dictionary<string, SemanticTokenStyle>()
        );

    /// <summary>Whether VS Code's defaults for dark themes apply.</summary>
    public bool IsDark { get; }

    /// <summary><c>foreground</c>.</summary>
    public Color Foreground => Own("foreground") ?? Default(0xFFCCCCCC, 0xFF616161);

    /// <summary><c>editorWidget.background</c>.</summary>
    public Color WidgetBackground => Own("editorWidget.background") ?? Default(0xFF252526, 0xFFF3F3F3);

    /// <summary><c>editorWidget.foreground</c>.</summary>
    public Color WidgetForeground => Own("editorWidget.foreground") ?? Foreground;

    /// <summary><c>editorWidget.border</c>.</summary>
    public Color WidgetBorder => Own("editorWidget.border") ?? Transparent(WidgetForeground, 0.2);

    /// <summary><c>widget.shadow</c>.</summary>
    public Color WidgetShadow => Own("widget.shadow") ?? Transparent(Colors.Black, IsDark ? 0.36 : 0.16);

    /// <summary><c>focusBorder</c>.</summary>
    public Color FocusBorder => Own("focusBorder") ?? Default(0xFF007FD4, 0xFF0090F1);

    /// <summary>The theme's own color for <paramref name="key"/>; null where it sets none.</summary>
    public Color? Own(string key) => _colors.TryGetValue(key, out Color color) ? color : null;

    /// <summary>VS Code's default for dark themes or for light ones, as this theme is.</summary>
    public Color Default(uint dark, uint light) => Hex(IsDark ? dark : light);

    public static Color Hex(uint argb) => Color.FromUInt32(argb);

    /// <summary><paramref name="color"/> with its alpha times <paramref name="factor"/>, as VS Code's <c>transparent</c>.</summary>
    public static Color Transparent(Color color, double factor) =>
        Color.FromArgb((byte)Math.Round(color.A * factor), color.R, color.G, color.B);

    public static ImmutableSolidColorBrush Brush(Color color) => new(color);
}
