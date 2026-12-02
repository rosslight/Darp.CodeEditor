using Avalonia.Media;

namespace Darp.CodeEditor.Loading;

/// <summary>
/// A key of a VS Code color theme's <c>colors</c>, such as <c>editor.background</c>, with VS Code's defaults for dark
/// and light themes, which apply where a theme leaves the key out. <see cref="ColorKeys"/> declares the keys that the
/// editor reads, and <see cref="ColorThemeFile.Resolve(ColorKey)"/> gives a key's color in a theme.
/// </summary>
/// <param name="name">The key, as themes write it.</param>
/// <param name="dark">VS Code's default for dark themes.</param>
/// <param name="light">VS Code's default for light themes.</param>
internal sealed class ColorKey(string name, ColorValue dark, ColorValue light)
{
    /// <summary>A key with the same default for dark and light themes.</summary>
    public ColorKey(string name, ColorValue both)
        : this(name, both, both) { }

    /// <summary>The key, as themes write it.</summary>
    public string Name { get; } = name;

    /// <summary>VS Code's default for dark themes.</summary>
    public ColorValue Dark { get; } = dark;

    /// <summary>VS Code's default for light themes.</summary>
    public ColorValue Light { get; } = light;

    public override string ToString() => Name;
}

/// <summary>
/// A key of a VS Code color theme's <c>colors</c> that VS Code has no default for in dark and light themes, such as
/// <c>editor.findMatchBorder</c>, other than that of another such key: where the theme sets none of them, VS Code draws
/// nothing. <see cref="ColorThemeFile.Resolve(OptionalColorKey)"/> gives a key's color in a theme, if any.
/// </summary>
internal sealed class OptionalColorKey
{
    /// <summary>A key without a default.</summary>
    public OptionalColorKey(string name) => Name = name;

    /// <summary>A key whose default is <paramref name="fallback"/>'s color.</summary>
    public OptionalColorKey(string name, OptionalColorKey fallback)
        : this(name)
    {
        // Null when the fallback is declared after this key.
        ArgumentNullException.ThrowIfNull(fallback);
        Fallback = fallback;
    }

    /// <summary>The key, as themes write it.</summary>
    public string Name { get; }

    /// <summary>The key whose color this one has where the theme sets none; null for none.</summary>
    public OptionalColorKey? Fallback { get; }

    public override string ToString() => Name;
}

/// <summary>
/// A default of a <see cref="ColorKey"/>, as VS Code's color registry declares one: a color, another key's color, or a
/// color made from those.
/// </summary>
internal abstract class ColorValue
{
    /// <summary>A color as VS Code writes one: <c>#RGB</c>, <c>#RGBA</c>, <c>#RRGGBB</c> or <c>#RRGGBBAA</c>.</summary>
    public static implicit operator ColorValue(string color) =>
        ColorThemeFile.TryParseColor(color, out Color parsed)
            ? new Constant(parsed)
            : throw new ArgumentException($"Not a color: {color}", nameof(color));

    /// <summary>The color of <paramref name="key"/> in the theme.</summary>
    public static implicit operator ColorValue(ColorKey key)
    {
        // Null when the key is declared after the one whose default it is.
        ArgumentNullException.ThrowIfNull(key);
        return new Reference(key);
    }

    /// <summary><paramref name="value"/> with its alpha times <paramref name="factor"/>, as VS Code's <c>transparent</c>.</summary>
    public static ColorValue Transparent(ColorValue value, double factor) => new Transparency(value, factor);

    /// <summary>
    /// <paramref name="then"/> where the theme sets <paramref name="key"/> itself, else <paramref name="otherwise"/>,
    /// as VS Code's <c>ifDefinedThenElse</c>.
    /// </summary>
    public static ColorValue IfDefinedThenElse(ColorKey key, ColorValue then, ColorValue otherwise)
    {
        ArgumentNullException.ThrowIfNull(key);
        return new IfDefined(key, then, otherwise);
    }

    /// <summary>
    /// <paramref name="key"/>'s color where the theme sets it or a key it falls back on, else
    /// <paramref name="otherwise"/>, as VS Code's <c>oneOf</c>.
    /// </summary>
    public static ColorValue OneOf(OptionalColorKey key, ColorValue otherwise)
    {
        ArgumentNullException.ThrowIfNull(key);
        return new First(key, otherwise);
    }

    /// <summary>The color in <paramref name="theme"/>.</summary>
    public abstract Color In(ColorThemeFile theme);

    private sealed class Constant(Color color) : ColorValue
    {
        private readonly Color _color = color;

        public override Color In(ColorThemeFile theme) => _color;
    }

    private sealed class Reference(ColorKey key) : ColorValue
    {
        private readonly ColorKey _key = key;

        public override Color In(ColorThemeFile theme) => theme.Resolve(_key);
    }

    private sealed class Transparency(ColorValue value, double factor) : ColorValue
    {
        private readonly ColorValue _value = value;
        private readonly double _factor = factor;

        public override Color In(ColorThemeFile theme)
        {
            Color color = _value.In(theme);
            // Halves round up, as in the hex color that VS Code writes for it.
            byte alpha = (byte)Math.Round(color.A * _factor, MidpointRounding.AwayFromZero);
            return Color.FromArgb(alpha, color.R, color.G, color.B);
        }
    }

    private sealed class IfDefined(ColorKey key, ColorValue then, ColorValue otherwise) : ColorValue
    {
        private readonly ColorKey _key = key;
        private readonly ColorValue _then = then;
        private readonly ColorValue _otherwise = otherwise;

        public override Color In(ColorThemeFile theme) => (theme.Defines(_key) ? _then : _otherwise).In(theme);
    }

    private sealed class First(OptionalColorKey key, ColorValue otherwise) : ColorValue
    {
        private readonly OptionalColorKey _key = key;
        private readonly ColorValue _otherwise = otherwise;

        public override Color In(ColorThemeFile theme) => theme.Resolve(_key) ?? _otherwise.In(theme);
    }
}
