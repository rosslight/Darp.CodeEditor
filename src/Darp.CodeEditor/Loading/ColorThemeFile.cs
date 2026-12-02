using System.Text.Json;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using TextMateSharp.Internal.Themes;
using TextMateSharp.Themes;

namespace Darp.CodeEditor.Loading;

/// <summary>
/// A VS Code color theme, read with the themes it includes: the TextMate token rules, the editor's colors and the
/// semantic token colors. Immutable once read.
/// </summary>
/// <param name="TokenRules">The <c>tokenColors</c>, included themes first, as TextMateSharp reads a theme.</param>
/// <param name="TokenColors">
/// The <c>tokenColors</c> that set a foreground, in the same order, for finding the color of a scope as VS Code does
/// for semantic tokens.
/// </param>
/// <param name="Colors">The <c>colors</c>, such as <c>editor.background</c>; the theme's own override included ones.</param>
/// <param name="SemanticTokenColors">The <c>semanticTokenColors</c>, by selector, such as <c>stringLiteral</c>.</param>
internal sealed record ColorThemeFile(
    IRawTheme TokenRules,
    IReadOnlyList<TokenColorRule> TokenColors,
    IReadOnlyDictionary<string, Color> Colors,
    IReadOnlyDictionary<string, SemanticTokenStyle> SemanticTokenColors
)
{
    /// <summary>
    /// Whether the theme's <c>type</c> says it is dark (<c>dark</c>, <c>hc</c>) or light (<c>light</c>,
    /// <c>hcLight</c>); the theme's own overrides an included one. Null when none says.
    /// </summary>
    public bool? DeclaredDark { get; init; }

    /// <summary>A light theme that sets nothing but its background: VS Code's light defaults, while a theme loads.</summary>
    public static ColorThemeFile LightDefaults { get; } =
        new(
            new ThemeRaw(),
            [],
            new Dictionary<string, Color> { ["editor.background"] = Avalonia.Media.Colors.White },
            new Dictionary<string, SemanticTokenStyle>()
        );

    /// <summary>
    /// Whether the theme is dark, for VS Code's defaults of the colors it leaves out. VS Code knows a theme's kind from
    /// its extension; the file tells by its background, else by its <c>type</c>, else by its foreground, and a theme
    /// that tells nothing is dark, as VS Code's default theme.
    /// </summary>
    public bool IsDark =>
        GetOrDefault("editor.background") is { } background ? Luminance(background) < 0.5
        : DeclaredDark is { } declared ? declared
        // Dark text is meant for a light background; on VS Code's dark default it would be unreadable.
        : GetOrDefault("editor.foreground") is { } foreground ? Luminance(foreground) >= 0.5
        : true;

    /// <summary>
    /// The theme's own color of <paramref name="key"/>, such as <c>editor.background</c>, else VS Code's default for
    /// dark themes or for light ones, as the theme <see cref="IsDark"/>. Defaults are ARGB, with the alpha first.
    /// </summary>
    public Color Get(string key, uint dark, uint light) => GetOrDefault(key) ?? Color.FromUInt32(IsDark ? dark : light);

    /// <summary>
    /// The theme's own color of <paramref name="key"/>, else VS Code's default for dark and light themes alike.
    /// </summary>
    public Color Get(string key, uint both) => GetOrDefault(key) ?? Color.FromUInt32(both);

    /// <summary>The theme's own color of <paramref name="key"/>, else <paramref name="fallback"/>.</summary>
    public Color Get(string key, Color fallback) => GetOrDefault(key) ?? fallback;

    /// <summary>The theme's own color of <paramref name="key"/>; null where it sets none.</summary>
    public Color? GetOrDefault(string key) => Colors.TryGetValue(key, out Color color) ? color : null;

    // The colors that several of the editor's parts fall back on, named by their keys.
    public Color Foreground => Get("foreground", 0xFFCCCCCC, 0xFF616161);
    public Color EditorWidgetBackground => Get("editorWidget.background", 0xFF252526, 0xFFF3F3F3);
    public Color EditorWidgetForeground => Get("editorWidget.foreground", Foreground);
    public Color EditorWidgetBorder => Get("editorWidget.border", Transparent(EditorWidgetForeground, 0.2));
    public Color FocusBorder => Get("focusBorder", 0xFF007FD4, 0xFF0090F1);
    public Color EditorErrorForeground => Get("editorError.foreground", 0xFFF14C4C, 0xFFE51400);
    public Color EditorWarningForeground => Get("editorWarning.foreground", 0xFFCCA700, 0xFFBF8803);
    public Color EditorInfoForeground => Get("editorInfo.foreground", 0xFF59A4F9, 0xFF0063D3);

    /// <summary>
    /// <paramref name="color"/> with its alpha times <paramref name="factor"/>, as VS Code's <c>transparent</c>. Halves
    /// round up, as in the hex color that VS Code writes for it.
    /// </summary>
    public static Color Transparent(Color color, double factor) =>
        Color.FromArgb((byte)Math.Round(color.A * factor, MidpointRounding.AwayFromZero), color.R, color.G, color.B);

    // The brushes and pens of the editor's parts, pens a pixel wide; null for no color.
    public static ImmutableSolidColorBrush Brush(Color color) => new(color);

    public static ImmutableSolidColorBrush? Brush(Color? color) => color is { } some ? new(some) : null;

    public static ImmutablePen Pen(Color color) => new(Brush(color));

    public static ImmutablePen? Pen(Color? color) => color is { } some ? Pen(some) : null;

    /// <summary>Reads a theme file and the themes it includes, relative to it.</summary>
    public static ColorThemeFile Read(Uri source)
    {
        var rules = new List<object>();
        var tokenColors = new List<TokenColorRule>();
        var colors = new Dictionary<string, Color>();
        var semanticTokenColors = new Dictionary<string, SemanticTokenStyle>();
        var files = new HashSet<Uri>();
        bool? declaredDark = null;
        ReadFile(source);
        // As VS Code does, text without a rule of its own has the editor's foreground and background.
        var defaults = new ThemeRaw();
        if (colors.TryGetValue("editor.foreground", out Color foreground))
            defaults["foreground"] = Hex(foreground);
        if (colors.TryGetValue("editor.background", out Color background))
            defaults["background"] = Hex(background);
        rules.Insert(0, new ThemeRaw { ["settings"] = defaults });
        return new ColorThemeFile(new ThemeRaw { ["tokenColors"] = rules }, tokenColors, colors, semanticTokenColors)
        {
            DeclaredDark = declaredDark,
        };

        void ReadFile(Uri file)
        {
            if (!files.Add(file))
                throw new InvalidDataException($"The theme includes itself: {file}");
            using Stream stream = AssetFiles.Open(file);
            using JsonDocument json = JsonDocument.Parse(stream, AssetFiles.Jsonc);
            JsonElement root = json.RootElement;
            if (root.TryGetProperty("include", out JsonElement include))
                ReadFile(new Uri(file, include.GetString()));
            if (root.TryGetProperty("type", out JsonElement type) && type.ValueKind == JsonValueKind.String)
            {
                declaredDark = type.GetString() switch
                {
                    "dark" or "hc" or "hcDark" => true,
                    "light" or "hcLight" => false,
                    _ => declaredDark,
                };
            }
            if (root.TryGetProperty("colors", out JsonElement colorValues))
            {
                foreach (JsonProperty color in colorValues.EnumerateObject())
                {
                    // VS Code ignores colors it cannot read, and so does the editor.
                    if (color.Value.GetString() is { } value && TryParseColor(value, out Color parsed))
                        colors[color.Name] = parsed;
                }
            }
            if (root.TryGetProperty("tokenColors", out JsonElement tokenRules))
            {
                rules.AddRange(tokenRules.EnumerateArray().Select(TokenRule));
                tokenColors.AddRange(tokenRules.EnumerateArray().Select(TokenColor).OfType<TokenColorRule>());
            }
            if (root.TryGetProperty("semanticTokenColors", out JsonElement semantic))
            {
                // A theme's rule overrides only what it sets of an included rule for the same selector.
                foreach (JsonProperty style in semantic.EnumerateObject())
                {
                    SemanticTokenStyle read = SemanticStyle(style.Value);
                    semanticTokenColors[style.Name] = semanticTokenColors.TryGetValue(style.Name, out var included)
                        ? read.Over(included)
                        : read;
                }
            }
        }
    }

    /// <summary>
    /// Parses a VS Code color: <c>#RGB</c>, <c>#RGBA</c>, <c>#RRGGBB</c> or <c>#RRGGBBAA</c>. Avalonia puts the alpha
    /// first, VS Code last.
    /// </summary>
    public static bool TryParseColor(string color, out Color parsed) =>
        Color.TryParse(
            color switch
            {
                ['#', _, _, _, _, _, _, _, _] => $"#{color[7..9]}{color[1..7]}",
                ['#', var r, var g, var b, var a] => $"#{a}{r}{g}{b}",
                _ => color,
            },
            out parsed
        );

    /// <summary>A color as VS Code and TextMateSharp write it, with the alpha last.</summary>
    private static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}";

    private static double Luminance(Color color) => (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B) / 255;

    private static readonly string[] s_settingNames = ["foreground", "background", "fontStyle"];

    /// <summary>A rule of <c>tokenColors</c>, as TextMateSharp's own theme reader makes it.</summary>
    private static ThemeRaw TokenRule(JsonElement rule)
    {
        var raw = new ThemeRaw();
        if (rule.TryGetProperty("scope", out JsonElement scope))
        {
            raw["scope"] =
                scope.ValueKind == JsonValueKind.Array
                    ? scope.EnumerateArray().Select(object? (s) => s.GetString()).ToList()
                    : scope.GetString();
        }
        if (rule.TryGetProperty("settings", out JsonElement settings))
        {
            var rawSettings = new ThemeRaw();
            foreach (string name in s_settingNames)
            {
                if (settings.TryGetProperty(name, out JsonElement value))
                    rawSettings[name] = value.GetString();
            }
            raw["settings"] = rawSettings;
        }
        return raw;
    }

    /// <summary>A rule of <c>tokenColors</c> with its scopes, if it sets a foreground that VS Code can read.</summary>
    private static TokenColorRule? TokenColor(JsonElement rule)
    {
        if (
            !rule.TryGetProperty("settings", out JsonElement settings)
            || !settings.TryGetProperty("foreground", out JsonElement foreground)
            || foreground.GetString() is not { } value
            || !TryParseColor(value, out Color color)
            || !rule.TryGetProperty("scope", out JsonElement scope)
        )
        {
            return null;
        }
        IEnumerable<string?> scopes =
            scope.ValueKind == JsonValueKind.Array
                ? scope.EnumerateArray().Select(s => s.GetString())
                : (scope.GetString() ?? "").Split(',');
        return new TokenColorRule([.. scopes.OfType<string>().Select(s => s.Trim())], color);
    }

    /// <summary>
    /// A color, or an object with <c>foreground</c>, <c>fontStyle</c>, and <c>bold</c>, <c>italic</c>,
    /// <c>underline</c> and <c>strikethrough</c>. As in VS Code, <c>fontStyle</c> sets all four styles and wins over them.
    /// </summary>
    private static SemanticTokenStyle SemanticStyle(JsonElement style)
    {
        if (style.ValueKind == JsonValueKind.String)
            return new SemanticTokenStyle(ReadColor(style), null, null, null, null);
        Color? foreground = style.TryGetProperty("foreground", out JsonElement color) ? ReadColor(color) : null;
        if (style.TryGetProperty("fontStyle", out JsonElement fontStyle))
        {
            // As VS Code does, finds each name anywhere in the value, whatever separates them.
            string names = fontStyle.GetString() ?? "";
            return new SemanticTokenStyle(
                foreground,
                names.Contains("bold"),
                names.Contains("italic"),
                names.Contains("underline"),
                names.Contains("strikethrough")
            );
        }
        return new SemanticTokenStyle(
            foreground,
            Flag("bold"),
            Flag("italic"),
            Flag("underline"),
            Flag("strikethrough")
        );

        bool? Flag(string name) => style.TryGetProperty(name, out JsonElement value) ? value.GetBoolean() : null;

        static Color ReadColor(JsonElement value) =>
            value.GetString() is { } text && TryParseColor(text, out Color parsed)
                ? parsed
                : throw new InvalidDataException($"Not a color: {value}");
    }
}

/// <summary>A rule of a theme's <c>tokenColors</c> that sets a foreground.</summary>
/// <param name="Scopes">Its scope selectors, such as <c>entity.name.type</c> or <c>source.cs keyword</c>.</param>
/// <param name="Foreground">The color of the scopes it selects.</param>
internal sealed record TokenColorRule(IReadOnlyList<string> Scopes, Color Foreground);

/// <summary>How a theme shows a kind of semantic token. Null keeps what the TextMate rules give.</summary>
/// <param name="Foreground">The text color.</param>
/// <param name="Bold">Whether the text is bold.</param>
/// <param name="Italic">Whether the text is italic.</param>
/// <param name="Underline">Whether the text is underlined.</param>
/// <param name="Strikethrough">Whether the text is struck through.</param>
internal readonly record struct SemanticTokenStyle(
    Color? Foreground,
    bool? Bold,
    bool? Italic,
    bool? Underline,
    bool? Strikethrough
)
{
    /// <summary>This style, with what it leaves null taken from <paramref name="included"/>.</summary>
    public SemanticTokenStyle Over(SemanticTokenStyle included) =>
        new(
            Foreground ?? included.Foreground,
            Bold ?? included.Bold,
            Italic ?? included.Italic,
            Underline ?? included.Underline,
            Strikethrough ?? included.Strikethrough
        );
}
