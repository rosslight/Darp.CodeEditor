using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

namespace Darp.CodeEditor.Scrolling;

/// <summary>
/// AvaloniaEdit's editor in <see cref="CodeEditor"/>'s template, in AvaloniaEdit's own control theme, with a text area
/// that can leave room above the first line.
/// </summary>
internal sealed class TextPart : TextEditor
{
    public TextPart()
        : base(new TextAreaWithRoom()) { }

    protected override Type StyleKeyOverride => typeof(TextEditor);
}

/// <summary>
/// AvaloniaEdit's text area, which can leave room above the text's first line, as Monaco does for its find widget: the
/// room scrolls with the text, so that the user can scroll the first line clear of what covers the top of the view.
/// Leaving room, more, less or none does not move the text, as Monaco scrolls by the room it adds or takes away: new
/// room starts above the view, and only room that showed and goes takes the text up with it.
/// </summary>
/// <remarks>
/// <para>
/// AvaloniaEdit's text view knows nothing of the room. To the scroll viewer, the room is part of the text: its extent
/// is the text view's, at least as tall as the view while there is room, and the room, and its offset is the text
/// view's and the part of the room above the view. While some of the room shows, the text view is at its top and the
/// text area is drawn that much lower.
/// </para>
/// <para>
/// When the text view scrolls down by itself while the room shows, the room scrolls away first. The text view keeps
/// the caret inside its own bounds, whose bottom the room pushes out of view, so the text area keeps it in the part
/// that shows.
/// </para>
/// </remarks>
internal sealed class TextAreaWithRoom : TextArea, ILogicalScrollable
{
    private readonly ILogicalScrollable _view;
    private readonly TranslateTransform _shift = new();
    private EventHandler? _scrollInvalidated;

    /// <summary>
    /// Whether the area tells the scroll viewer of a new viewport, extent or offset. The viewer takes them one after
    /// another, and writes its old offset back as each allows it: not a scroll, which would move the text, or show the
    /// room, as for a document that the view shows anew.
    /// </summary>
    private bool _announcing;

    public TextAreaWithRoom()
    {
        _view = TextView;
        RenderTransform = _shift;
        _view.ScrollInvalidated += (_, e) => Announce(e);
        TextView.ScrollOffsetChanged += OnTextScrolled;
        Caret.PositionChanged += OnCaretMoved;
        DocumentChanged += OnDocumentChanged;
    }

    /// <summary>The room above the first line, in pixels; none by default.</summary>
    public double Room { get; private set; }

    /// <summary>How much of the room shows: the text area is drawn that much lower.</summary>
    public double RoomShown => _shift.Y;

    /// <summary>
    /// Raised when <see cref="RoomShown"/> changed: the text scrolled within the room, which the text view's offset does
    /// not tell.
    /// </summary>
    public event EventHandler? RoomScrolled;

    protected override Type StyleKeyOverride => typeof(TextArea);

    /// <summary>
    /// The text view's extent and the room. While there is room, the text scrolls by it however short it is, as Monaco's
    /// text scrolls past its last line.
    /// </summary>
    Size IScrollable.Extent =>
        Room == 0 ? _view.Extent : new(_view.Extent.Width, Math.Max(_view.Extent.Height, _view.Viewport.Height) + Room);

    Vector IScrollable.Offset
    {
        get => new(_view.Offset.X, _view.Offset.Y + Room - RoomShown);
        set
        {
            if (_announcing)
                return;
            double y = Math.Max(0, value.Y);
            Show(Math.Max(0, Room - y));
            _view.Offset = new Vector(value.X, Math.Max(0, y - Room));
        }
    }

    event EventHandler? ILogicalScrollable.ScrollInvalidated
    {
        add => _scrollInvalidated += value;
        remove => _scrollInvalidated -= value;
    }

    /// <summary>
    /// Leaves <paramref name="room"/> above the first line, with the text where it is: as much of the room shows as
    /// before, as far as there still is room.
    /// </summary>
    public void SetRoom(double room)
    {
        if (room == Room)
            return;
        Room = room;
        Show(Math.Min(RoomShown, room));
        Announce(EventArgs.Empty);
    }

    /// <summary>Tells the scroll viewer of the area's viewport, extent and offset, which it reads all three.</summary>
    private void Announce(EventArgs e)
    {
        _announcing = true;
        try
        {
            _scrollInvalidated?.Invoke(this, e);
        }
        finally
        {
            _announcing = false;
        }
    }

    private void Show(double shown)
    {
        if (_shift.Y == shown)
            return;
        _shift.Y = shown;
        RoomScrolled?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// A document that the area shows anew starts at its top, as the text view starts it, with the room above the view.
    /// </summary>
    private void OnDocumentChanged(object? sender, EventArgs e)
    {
        Show(0);
        Announce(EventArgs.Empty);
    }

    /// <summary>The text view scrolled down by itself while room showed: the room goes first.</summary>
    private void OnTextScrolled(object? sender, EventArgs e)
    {
        Vector text = _view.Offset;
        if (RoomShown == 0 || text.Y == 0)
            return;
        double hidden = Math.Min(text.Y, RoomShown);
        Show(RoomShown - hidden);
        _view.Offset = text.WithY(text.Y - hidden);
        Announce(EventArgs.Empty);
    }

    /// <summary>
    /// The caret moved below what shows of the text view: the text scrolls up until the caret's line shows. Only where
    /// the text area has the keyboard, as AvaloniaEdit brings the caret into view after the user's keys and clicks: an
    /// edit in another editor of the document moves the caret too.
    /// </summary>
    private void OnCaretMoved(object? sender, EventArgs e)
    {
        if (RoomShown == 0 || Document is null || !IsKeyboardFocusWithin)
            return;
        double bottom = TextView.GetVisualPosition(Caret.Position, VisualYPosition.LineBottom).Y;
        double hidden = bottom - (_view.Viewport.Height - RoomShown);
        if (hidden <= 0)
            return;
        var scrollable = (IScrollable)this;
        scrollable.Offset += new Vector(0, hidden);
        Announce(EventArgs.Empty);
    }
}
