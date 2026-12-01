using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

namespace Darp.CodeEditor.Scrolling;

// The editor's own scrolling controls, as VS Code draws its scroll bars: types of their own, so that an app's styles for
// scroll viewers, scroll bars, thumbs and repeat buttons don't reach them. CodeEditorStyles holds their themes.

/// <summary>
/// Scrolls the editor's text, inside AvaloniaEdit's editor: the vertical bar always takes its place at the right, the
/// horizontal one shows while lines are wider than the view, and starts where the text does, after the line numbers,
/// as Monaco's.
/// </summary>
internal sealed class TextScrollViewer : ScrollViewer
{
    private TextScrollBar? _horizontal;
    private TextView? _textView;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _horizontal = e.NameScope.Find<TextScrollBar>("PART_HorizontalScrollBar");
        AlignHorizontalBar();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ContentProperty)
            return;
        _textView?.LayoutUpdated -= OnLayoutUpdated;
        _textView = (change.NewValue as TextArea)?.TextView;
        _textView?.LayoutUpdated += OnLayoutUpdated;
        AlignHorizontalBar();
    }

    /// <summary>The margins beside the text, such as the line numbers, may have grown or shrunk.</summary>
    private void OnLayoutUpdated(object? sender, EventArgs e) => AlignHorizontalBar();

    private void AlignHorizontalBar()
    {
        double left = _textView?.TranslatePoint(default, this)?.X ?? 0;
        if (_horizontal is { } bar && bar.Margin.Left != left)
            bar.Margin = new Thickness(left, 0, 0, 0);
    }
}

/// <summary>
/// A bar of the editor's text, VS Code's size and look at all times: 14 pixels across when vertical and 12 when
/// horizontal, the slider in the color theme's <c>scrollbarSlider.*</c> colors on a transparent track.
/// </summary>
/// <remarks>
/// <para>
/// The vertical bar draws the <see cref="MarksProperty"/> under its slider. A press on the track of either bar scrolls
/// the text there to the middle of the view, then follows the pointer until it is released, as VS Code's do by default.
/// </para>
/// </remarks>
internal sealed class TextScrollBar : ScrollBar
{
    /// <summary>
    /// The marks that a vertical bar draws: those of the document that the editor shows, which sets them on itself for
    /// the bar in its templates; null for none.
    /// </summary>
    public static readonly AttachedProperty<ScrollBarMarks?> MarksProperty = AvaloniaProperty.RegisterAttached<
        TextScrollBar,
        Control,
        ScrollBarMarks?
    >("Marks", inherits: true);

    private ScrollBarMarks? _marks;

    /// <summary>Whether the pointer that pressed the track scrolls the text as it moves.</summary>
    private bool _jumping;

    public override void Render(DrawingContext context)
    {
        // Transparent, not empty: a press on the track reaches the bar.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Orientation == Orientation.Vertical)
            _marks?.Draw(context, Bounds.Size, LayoutHelper.GetLayoutScale(this));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MarksProperty)
        {
            _marks?.Changed -= InvalidateVisual;
            _marks = change.GetNewValue<ScrollBarMarks?>();
            _marks?.Changed += InvalidateVisual;
            InvalidateVisual();
        }
        // The marks scale with the height that the text scrolls over.
        else if (change.Property == MaximumProperty || change.Property == ViewportSizeProperty)
            InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        e.Handled = true;
        e.Pointer.Capture(this);
        _jumping = true;
        JumpTo(e.GetPosition(this));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_jumping)
            return;
        // Another button may hold the capture after the left one is released.
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            JumpTo(e.GetPosition(this));
        else
        {
            _jumping = false;
            e.Pointer.Capture(null);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_jumping)
            return;
        _jumping = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _jumping = false;
    }

    /// <summary>Scrolls the text at <paramref name="point"/> of the track to the middle of the view.</summary>
    private void JumpTo(Point point)
    {
        bool vertical = Orientation == Orientation.Vertical;
        double length = vertical ? Bounds.Height : Bounds.Width;
        if (length <= 0)
            return;
        double extent = Maximum - Minimum + ViewportSize;
        double offset = Minimum + (vertical ? point.Y : point.X) / length * extent - ViewportSize / 2;
        SetCurrentValue(ValueProperty, Math.Clamp(offset, Minimum, Maximum));
    }
}

/// <summary>
/// The slider of a scroll bar, of the text's and of the popups': <c>scrollbarSlider.*</c> at rest, under the pointer and
/// while dragged, from resources that <see cref="SliderColors.ApplyTo"/> sets.
/// </summary>
internal sealed class ScrollSlider : Thumb;

/// <summary>The part of a popup's scroll bar beside its slider that pages when clicked: transparent.</summary>
internal sealed class ScrollTrackButton : RepeatButton;
