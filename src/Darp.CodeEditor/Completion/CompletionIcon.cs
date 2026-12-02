using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Darp.CodeEditor.Loading;

namespace Darp.CodeEditor.Completion;

/// <summary>A completion item's icon: the codicon of its kind, 16 by 16 pixels, in its color.</summary>
internal sealed class CompletionIcon : Control
{
    private Geometry[] _shapes = [];
    private IBrush? _brush;

    public CompletionIcon()
    {
        Width = 16;
        Height = 16;
    }

    /// <summary>Shows the icon of <paramref name="kind"/>, from 1 to 25, in <paramref name="brush"/>.</summary>
    public void Show(int kind, IBrush brush)
    {
        _shapes = Codicons.Shapes(kind);
        _brush = brush;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        foreach (Geometry shape in _shapes)
            context.DrawGeometry(_brush, null, shape);
    }
}

/// <summary>
/// The colors of completion icons in a color theme: its <c>symbolIcon.*</c> colors, as VS Code reads them, by the keys
/// of <see cref="ColorKeys"/>.
/// </summary>
internal sealed class SymbolIconColors
{
    /// <summary>The icons' brushes by the protocol's kind, from 1 at index 0.</summary>
    private readonly IBrush[] _brushes;

    private SymbolIconColors(IBrush[] brushes) => _brushes = brushes;

    public static SymbolIconColors From(ColorThemeFile theme)
    {
        var brushes = new IBrush[25];
        for (int kind = 1; kind <= 25; kind++)
            brushes[kind - 1] = theme.Brush(Codicons.ColorKey(kind));
        return new SymbolIconColors(brushes);
    }

    /// <summary>The color of the icon of <paramref name="kind"/>, from 1 to 25.</summary>
    public IBrush Of(int kind) => _brushes[kind - 1];
}
