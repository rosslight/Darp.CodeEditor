using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Darp.CodeEditor.Highlighting;

namespace Darp.CodeEditor.Editing;

/// <summary>
/// Draws the caret as VS Code does: 2 pixels wide and between the characters, so that it stands out from the box of a
/// bracket next to it. It shows and blinks while the text has the keyboard, and where dragged text would drop.
/// </summary>
/// <remarks>
/// It takes the place of AvaloniaEdit's caret layer, whose caret is one device pixel wide, on the first pixel of the
/// character after it: right on the border of that character's box.
/// <para>
/// It finds the caret within the layout, so that the frame that shows a typed character also has the caret after it. A
/// job posted for it would run after that frame: the caret would be late, and every move would take a second frame.
/// </para>
/// </remarks>
internal sealed class CaretLayer : Control, IDisposable
{
    private const double CaretWidth = 2;

    private readonly TextArea _textArea;

    /// <summary>Runs while the caret shows.</summary>
    private readonly DispatcherTimer _blink = new() { Interval = TimeSpan.FromMilliseconds(500) };

    /// <summary>Whether the caret is in the half of its blinking that draws it.</summary>
    private bool _on;

    /// <summary>Where the caret is, in the coordinates of the whole text; null on a line out of view.</summary>
    private Rect? _caret;

    private TextAreaColors? _colors;

    public CaretLayer(TextArea textArea)
    {
        _textArea = textArea;
        IsHitTestVisible = false;
        _blink.Tick += OnBlink;
        textArea.Caret.PositionChanged += OnMoved;
        textArea.TextView.VisualLinesChanged += OnMoved;
        textArea.TextView.ScrollOffsetChanged += OnScrolled;
        textArea.GotFocus += OnFocusChanged;
        textArea.LostFocus += OnFocusChanged;
        // AvaloniaEdit handles these, and moves the caret to where the text would drop.
        textArea.AddHandler(DragDrop.DragEnterEvent, OnDragEnter, handledEventsToo: true);
        textArea.AddHandler(DragDrop.DragLeaveEvent, OnDragEnd, handledEventsToo: true);
        textArea.AddHandler(DragDrop.DropEvent, OnDragEnd, handledEventsToo: true);
        textArea.TextView.InsertLayer(this, KnownLayer.Caret, LayerInsertionPosition.Replace);
        // A document shown in an editor that has the keyboard gets no focus event.
        Show(textArea.IsFocused);
    }

    /// <summary>The colors of the color theme, once it is loaded; the caret has the text's color until then.</summary>
    public TextAreaColors? Colors
    {
        set
        {
            _colors = value;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        IBrush? brush = _colors?.Caret ?? TextElement.GetForeground(_textArea.TextView);
        if (!_on || _caret is not { } caret || brush is null)
            return;
        double scale = LayoutHelper.GetLayoutScale(this);
        double width = Math.Max(1, Math.Floor(CaretWidth * scale)) / scale;
        Vector scroll = _textArea.TextView.ScrollOffset;
        double place = caret.X - scroll.X;
        if (place < -1 || place > Bounds.Width + 1)
            return;
        // Between the characters, but as wide as anywhere at the start of a line and at the view's edges, where
        // AvaloniaEdit scrolls only its own thinner caret into view.
        double left = Math.Clamp(place - 1, 0, Math.Max(0, Bounds.Width - width));
        // Whole device pixels, so that it stays sharp.
        double x = LayoutHelper.RoundLayoutValue(left, scale);
        double top = LayoutHelper.RoundLayoutValue(caret.Top - scroll.Y, scale);
        double bottom = LayoutHelper.RoundLayoutValue(caret.Bottom - scroll.Y, scale);
        context.FillRectangle(brush, new Rect(x, top, width, bottom - top));
    }

    public void Dispose()
    {
        _blink.Stop();
        _textArea.Caret.PositionChanged -= OnMoved;
        _textArea.TextView.VisualLinesChanged -= OnMoved;
        _textArea.TextView.ScrollOffsetChanged -= OnScrolled;
        _textArea.GotFocus -= OnFocusChanged;
        _textArea.LostFocus -= OnFocusChanged;
        _textArea.RemoveHandler(DragDrop.DragEnterEvent, OnDragEnter);
        _textArea.RemoveHandler(DragDrop.DragLeaveEvent, OnDragEnd);
        _textArea.RemoveHandler(DragDrop.DropEvent, OnDragEnd);
        _textArea.TextView.Layers.Remove(this);
    }

    /// <summary>
    /// Finds the caret once the view has its lines, not while drawing: AvaloniaEdit may move a caret that is where none
    /// can be, as inside a surrogate pair, when it is asked for its place. That ends the selection, so a caret that
    /// doesn't show, as while the search bar selects a match, is not asked for.
    /// </summary>
    protected override Size ArrangeOverride(Size finalSize)
    {
        TextView textView = _textArea.TextView;
        _caret =
            _blink.IsEnabled && textView.VisualLinesValid && textView.GetVisualLine(_textArea.Caret.Line) is not null
                ? _textArea.Caret.CalculateCaretRectangle()
                : null;
        InvalidateVisual();
        return base.ArrangeOverride(finalSize);
    }

    /// <summary>Shows the caret, from the start of its blinking, or hides it.</summary>
    private void Show(bool shows)
    {
        _blink.Stop();
        _on = shows;
        if (shows)
            _blink.Start();
        InvalidateArrange();
        InvalidateVisual();
    }

    private void OnBlink(object? sender, EventArgs e)
    {
        _on = !_on;
        InvalidateVisual();
    }

    /// <summary>The caret or its line may be somewhere else: a caret that moves doesn't blink away.</summary>
    private void OnMoved(object? sender, EventArgs e)
    {
        if (_blink.IsEnabled)
            Show(true);
    }

    private void OnScrolled(object? sender, EventArgs e) => InvalidateVisual();

    private void OnFocusChanged(object? sender, RoutedEventArgs e) => Show(_textArea.IsFocused);

    private void OnDragEnter(object? sender, DragEventArgs e) => Show(true);

    private void OnDragEnd(object? sender, DragEventArgs e) => Show(_textArea.IsFocused);
}
