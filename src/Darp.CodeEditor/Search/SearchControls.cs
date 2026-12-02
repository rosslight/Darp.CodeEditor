using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Darp.CodeEditor.Popups;

namespace Darp.CodeEditor.Search;

// The controls of the search bar. A derived control has a style key of its own, so that an app's styles for text
// boxes, buttons, toggle buttons, scroll viewers, text blocks and panels don't reach the bar. CodeEditorStyles holds
// the themes of those with a template, which read the bar's colors as resources (SearchBarColors.ApplyTo).

/// <summary>
/// A box of the bar, Monaco's input box: <c>input.background</c>, a border in <c>input.border</c> that takes
/// <c>focusBorder</c> while it has the keyboard, and its text in <c>input.foreground</c>. Its context menu is the app's.
/// </summary>
internal sealed class SearchTextBox : TextBox
{
    public SearchTextBox()
    {
        MenuItem cut = Item("Cut", CutGesture, Cut);
        MenuItem copy = Item("Copy", CopyGesture, Copy);
        MenuItem paste = Item("Paste", PasteGesture, Paste);
        var menu = new MenuFlyout { Items = { cut, copy, paste } };
        menu.Opening += (_, _) =>
        {
            cut.IsEnabled = CanCut;
            copy.IsEnabled = CanCopy;
            paste.IsEnabled = CanPaste;
        };
        ContextFlyout = menu;

        static MenuItem Item(string header, KeyGesture? gesture, Action action)
        {
            var item = new MenuItem { Header = header, InputGesture = gesture };
            item.Click += (_, _) => action();
            return item;
        }
    }
}

/// <summary>The scrolling of a box's text, which a long query needs: no bars.</summary>
internal sealed class SearchScrollViewer : ScrollViewer;

/// <summary>
/// A toggle inside the find box, as Monaco's Match Case and Match Whole Word: its icon in <c>editorWidget.foreground</c>,
/// on <c>inputOption.hoverBackground</c> under the pointer, and in <c>inputOption.activeForeground</c> on
/// <c>inputOption.activeBackground</c> in a border of <c>inputOption.activeBorder</c> while on.
/// </summary>
internal sealed class SearchToggle : ToggleButton
{
    public static readonly StyledProperty<IReadOnlyList<Geometry>?> IconProperty =
        SearchIcon.ShapesProperty.AddOwner<SearchToggle>();

    /// <summary>The codicon's shapes.</summary>
    public IReadOnlyList<Geometry>? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }
}

/// <summary>
/// A button of the bar, as Monaco's: its icon in <c>editorWidget.foreground</c>, on <c>toolbar.hoverBackground</c> under
/// the pointer, and at half its opacity while disabled.
/// </summary>
internal sealed class SearchButton : Button
{
    public static readonly StyledProperty<IReadOnlyList<Geometry>?> IconProperty =
        SearchIcon.ShapesProperty.AddOwner<SearchButton>();

    /// <summary>The codicon's shapes.</summary>
    public IReadOnlyList<Geometry>? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }
}

/// <summary>A codicon in the foreground of its button, 16 by 16 pixels, in the middle of its bounds.</summary>
internal sealed class SearchIcon : Control
{
    public static readonly StyledProperty<IReadOnlyList<Geometry>?> ShapesProperty = AvaloniaProperty.Register<
        SearchIcon,
        IReadOnlyList<Geometry>?
    >(nameof(Shapes));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<SearchIcon>();

    private const double Size = 16;

    static SearchIcon() => AffectsRender<SearchIcon>(ShapesProperty, ForegroundProperty);

    public IReadOnlyList<Geometry>? Shapes
    {
        get => GetValue(ShapesProperty);
        set => SetValue(ShapesProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Shapes is not { } shapes)
            return;
        var origin = new Point(Math.Round((Bounds.Width - Size) / 2), Math.Round((Bounds.Height - Size) / 2));
        using (context.PushTransform(Matrix.CreateTranslation(origin.X, origin.Y)))
        {
            foreach (Geometry shape in shapes)
                context.DrawGeometry(Foreground, null, shape);
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);
}

/// <summary>Text of the bar: the count, the message, and a box's placeholder.</summary>
internal sealed class SearchText : TextBlock;

/// <summary>Controls of the bar on top of each other, as a box's placeholder and its text.</summary>
internal sealed class SearchPanel : Panel;

/// <summary>
/// A box of the bar with its toggles over its right end, as Monaco's find input holds its options: the box leaves its
/// text room for them.
/// </summary>
internal sealed class SearchInput : Panel
{
    /// <summary>The text's padding inside the border, as Monaco's: 6 pixels at each side, and 2 above and below.</summary>
    private static readonly Thickness s_padding = new(6, 2);

    private readonly SearchTextBox _box;
    private readonly Control[] _toggles;

    public SearchInput(SearchTextBox box, params Control[] toggles)
    {
        _box = box;
        _toggles = toggles;
        Children.Add(box);
        Children.AddRange(toggles);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // The toggles stand 2 pixels apart, the last 2 pixels in from the box's right edge, and the text keeps its
        // padding from where they start, as Monaco narrows its input by the toggles' width.
        double toggles = 0;
        foreach (Control toggle in _toggles)
        {
            toggle.Measure(availableSize);
            if (toggle.IsVisible)
                toggles += 2 + toggle.DesiredSize.Width;
        }
        _box.Padding = new Thickness(s_padding.Left, s_padding.Top, s_padding.Right + toggles, s_padding.Bottom);
        _box.Measure(availableSize);
        return _box.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _box.Arrange(new Rect(finalSize));
        double right = finalSize.Width - 2;
        for (int i = _toggles.Length - 1; i >= 0; i--)
        {
            Control toggle = _toggles[i];
            if (!toggle.IsVisible)
                continue;
            Size size = toggle.DesiredSize;
            toggle.Arrange(new Rect(right - size.Width, 3, size.Width, size.Height));
            right -= size.Width + 2;
        }
        return finalSize;
    }
}

/// <summary>
/// Lays out the search bar as Monaco lays out its find widget, inside its frame, by its sizes: the line along the left
/// edge; the chevron at the left across the rows; the find box, the count, previous and next in the first row, and close
/// at the top right; the replacement, as wide as the find box, with Replace and Replace All in the second; and a message
/// below them. The boxes take the width that the rest leaves.
/// </summary>
internal sealed class SearchBarLayout : Panel
{
    /// <summary>Where the boxes start, and how far the buttons of the first row end from the right edge.</summary>
    private const double Left = 26;

    private const double Right = 29;

    /// <summary>The rows' height, as the boxes' at least, and the room above each.</summary>
    private const double RowHeight = 25;

    private const double RowSpacing = 3;

    /// <summary>The space between the buttons, the count and the boxes.</summary>
    private const double Spacing = 3;

    /// <summary>The count is at least as wide as Monaco's, so that the buttons don't move as it changes.</summary>
    private const double CountWidth = 69;

    private readonly Control _chevron;
    private readonly Control _find;
    private readonly Control _count;
    private readonly Control _previous;
    private readonly Control _next;
    private readonly Control _close;
    private readonly Control _replace;
    private readonly Control _replaceOne;
    private readonly Control _replaceAll;
    private readonly Control _message;
    private readonly PopupBox _resizeBorder = new() { Width = 2 };

    public SearchBarLayout(
        Control chevron,
        Control find,
        Control count,
        Control previous,
        Control next,
        Control close,
        Control replace,
        Control replaceOne,
        Control replaceAll,
        Control message
    )
    {
        (_chevron, _find, _count, _previous, _next, _close) = (chevron, find, count, previous, next, close);
        (_replace, _replaceOne, _replaceAll, _message) = (replace, replaceOne, replaceAll, message);
        // In the order of Tab, as Monaco's.
        Children.AddRange([
            _resizeBorder,
            chevron,
            find,
            count,
            previous,
            next,
            close,
            replace,
            replaceOne,
            replaceAll,
            message,
        ]);
    }

    /// <summary>
    /// The width of the bar's frame, which Monaco counts in the bar's height: the rows keep their places inside it, and
    /// the bar its height.
    /// </summary>
    public double Frame
    {
        get;
        set
        {
            field = value;
            InvalidateMeasure();
        }
    }

    /// <summary>
    /// The least width that keeps the find row's buttons and close apart, with empty boxes, as last measured: a bar
    /// narrower than that would put them on top of each other.
    /// </summary>
    public double LeastWidth => Left + Actions() + Right;

    /// <summary>The line along the left edge, 2 pixels wide, where Monaco's bar resizes.</summary>
    public IBrush? ResizeBorder
    {
        get => _resizeBorder.Background;
        set => _resizeBorder.Background = value;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = availableSize.Width;
        foreach (Control child in Children)
            child.Measure(Size.Infinity);
        double box = BoxWidth(width);
        _find.Measure(new Size(box, double.PositiveInfinity));
        _replace.Measure(new Size(box, double.PositiveInfinity));
        _message.Measure(new Size(Math.Max(0, width - Left - Right), double.PositiveInfinity));
        double height = RowSpacing + Row(_find);
        if (_replace.IsVisible)
            height += RowSpacing + Row(_replace);
        if (_message.IsVisible)
            height += RowSpacing + _message.DesiredSize.Height;
        // As Monaco's: 5 pixels below the find row, 6 below the replacement, less the frame.
        height += (_replace.IsVisible ? 6 : 5) - 2 * Frame;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double width = finalSize.Width;
        double box = BoxWidth(width);
        _resizeBorder.Arrange(new Rect(0, 0, 2, finalSize.Height));
        _chevron.Arrange(new Rect(5, 4, _chevron.DesiredSize.Width, Math.Max(0, finalSize.Height - 8)));
        _close.Arrange(
            new Rect(width - 4 - _close.DesiredSize.Width, 5, _close.DesiredSize.Width, _close.DesiredSize.Height)
        );

        double top = RowSpacing;
        double height = Row(_find);
        _find.Arrange(new Rect(Left, top, box, height));
        double x = Left + box;
        if (_count.IsVisible)
        {
            // Monaco's count sits 2 pixels in, its text a pixel below the middle of the row.
            double countWidth = Math.Max(CountWidth, _count.DesiredSize.Width + 2);
            double y = top + 2 + (height - 2 - _count.DesiredSize.Height) / 2;
            _count.Arrange(new Rect(x + Spacing + 2, y, countWidth - 2, _count.DesiredSize.Height));
            x += Spacing + countWidth;
        }
        foreach (Control button in (Control[])[_previous, _next])
            x = ArrangeButton(button, x, top, height);
        top += height;

        if (_replace.IsVisible)
        {
            top += RowSpacing;
            height = Row(_replace);
            _replace.Arrange(new Rect(Left, top, box, height));
            x = Left + box;
            foreach (Control button in (Control[])[_replaceOne, _replaceAll])
                x = ArrangeButton(button, x, top, height);
            top += height;
        }
        if (_message.IsVisible)
            _message.Arrange(new Rect(new Point(Left, top + RowSpacing), _message.DesiredSize));
        return finalSize;
    }

    /// <summary>The width of the boxes: what the count and the buttons of the find row leave.</summary>
    private double BoxWidth(double width) => Math.Max(0, width - Right - Actions() - Left);

    /// <summary>The width of the count and the buttons of the find row, with the space before each.</summary>
    private double Actions()
    {
        double actions = 0;
        if (_count.IsVisible)
            actions += Spacing + Math.Max(CountWidth, _count.DesiredSize.Width + 2);
        foreach (Control button in (Control[])[_previous, _next])
        {
            if (button.IsVisible)
                actions += Spacing + button.DesiredSize.Width;
        }
        return actions;
    }

    private static double Row(Control box) => Math.Max(RowHeight, box.DesiredSize.Height);

    /// <summary>Arranges a button of a row after <paramref name="x"/>, in the row's middle; returns where it ends.</summary>
    private static double ArrangeButton(Control button, double x, double top, double height)
    {
        if (!button.IsVisible)
            return x;
        Size size = button.DesiredSize;
        button.Arrange(new Rect(x + Spacing, top + (height - size.Height) / 2, size.Width, size.Height));
        return x + Spacing + size.Width;
    }
}
