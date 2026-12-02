using System.ComponentModel;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Darp.CodeEditor.Editing;
using Darp.CodeEditor.Search;

namespace Darp.CodeEditor.Scrolling;

/// <summary>
/// The marks under the vertical scroll bar's slider for the document that the editor shows, as VS Code's overview ruler
/// shows them: its errors, warnings and information, the search's matches, the occurrences of the symbol at the caret,
/// and the caret, in the color theme's colors (<see cref="RulerMarks"/>). Made when the editor shows the document, and
/// disposed when it stops: meanwhile the editor's vertical bar draws them (<see cref="TextScrollBar.MarksProperty"/>).
/// </summary>
/// <remarks>
/// The marks are laid out again only when what they show changes, when the text changes, or when the height of the
/// text, the height that it scrolls over or the track changes: a caret move or another frame draws the same marks. An
/// edit inside a line may wrap it anew, and lines out of view that the view lays out replace the estimates of their
/// heights, so that lines below them move.
/// </remarks>
internal sealed class ScrollBarMarks : IDisposable
{
    private readonly CodeEditor _editor;
    private readonly TextArea _area;
    private readonly CodeDocument _document;
    private readonly OccurrenceHighlighter _occurrences;
    private readonly Func<SearchBar?> _searchBar;

    private ScrollBarColors? _colors;

    /// <summary>The marks laid out last, and for which geometry; null once what they show has changed.</summary>
    private (RulerMark[] Marks, double Height, double Extent, Size Track, double Scaling)? _laidOut;

    /// <param name="editor">The editor, whose vertical bar draws the marks.</param>
    /// <param name="area">AvaloniaEdit's text area, which shows <paramref name="document"/>.</param>
    /// <param name="document">The document shown.</param>
    /// <param name="occurrences">The occurrences of the symbol at the caret.</param>
    /// <param name="searchBar">The editor's search bar, whose matches show; null until it is first needed.</param>
    public ScrollBarMarks(
        CodeEditor editor,
        TextArea area,
        CodeDocument document,
        OccurrenceHighlighter occurrences,
        Func<SearchBar?> searchBar
    )
    {
        _editor = editor;
        _area = area;
        _document = document;
        _occurrences = occurrences;
        _searchBar = searchBar;
        document.PropertyChanged += OnDocumentPropertyChanged;
        occurrences.Changed += OnDataChanged;
        area.Caret.PositionChanged += OnCaretMoved;
        area.Document.Changed += OnTextChanged;
        area.TextView.VisualLinesChanged += OnLaidOut;
        editor.SetValue(TextScrollBar.MarksProperty, this);
    }

    /// <summary>Raised when the marks look different: the bar draws them again.</summary>
    public event Action? Changed;

    /// <summary>The colors of the color theme, once it is loaded; until then the bar shows no marks.</summary>
    public ScrollBarColors? Colors
    {
        set
        {
            _colors = value;
            Changed?.Invoke();
        }
    }

    /// <summary>The search bar shows other matches, or none.</summary>
    public void OnSearchMatchesChanged() => OnDataChanged();

    /// <summary>
    /// Draws the marks in a track of <paramref name="track"/>'s size, on whole device pixels: the line at the left edge,
    /// the marks of each kind, and the caret's on top.
    /// </summary>
    public void Draw(DrawingContext context, Size track, double scaling)
    {
        if (_colors is not { } colors)
            return;
        TextView textView = _area.TextView;
        TextDocument buffer = _area.Document;
        double height = textView.DocumentHeight;
        // The height that the text scrolls over, as the bar's track has it, has the room above the first line, if any.
        double room = _area is TextAreaWithRoom area ? area.Room : 0;
        double extent = ((IScrollable)_area).Extent.Height;
        var ruler = new RulerMarks(
            line => room + (line <= buffer.LineCount ? textView.GetVisualTopByDocumentLine(line) : height),
            extent,
            track,
            scaling
        );
        if (ruler.IsEmpty)
            return;
        if (
            _laidOut is not { } laidOut
            || laidOut.Height != height
            || laidOut.Extent != extent
            || laidOut.Track != track
            || laidOut.Scaling != scaling
        )
        {
            RulerMark[] marks = ruler.Lay(
                buffer,
                _document.ShownDiagnostics,
                _searchBar()?.Matches ?? Enumerable.Empty<TextSegment>(),
                _occurrences.Highlights
            );
            _laidOut = laidOut = (marks, height, extent, track, scaling);
        }
        // Monaco strokes its border on the canvas's edge, so that half of the line shows: at half the color's opacity.
        using (context.PushOpacity(0.5))
            context.FillRectangle(colors.Border, ruler.Border);
        foreach (RulerMark mark in laidOut.Marks)
            context.FillRectangle(BrushOf(colors, mark.Kind), mark.Bounds);
        if (ruler.Caret(_area.Caret.Line) is { } caret)
        {
            using (context.PushOpacity(ScrollBarColors.CaretOpacity))
                context.FillRectangle(colors.Caret, caret);
        }
    }

    public void Dispose()
    {
        _document.PropertyChanged -= OnDocumentPropertyChanged;
        _occurrences.Changed -= OnDataChanged;
        _area.Caret.PositionChanged -= OnCaretMoved;
        _area.Document.Changed -= OnTextChanged;
        _area.TextView.VisualLinesChanged -= OnLaidOut;
        _editor.ClearValue(TextScrollBar.MarksProperty);
    }

    private static IBrush BrushOf(ScrollBarColors colors, MarkKind kind) =>
        kind switch
        {
            MarkKind.Error => colors.Error,
            MarkKind.Warning => colors.Warning,
            MarkKind.Information => colors.Information,
            MarkKind.FindMatch => colors.FindMatch,
            MarkKind.Write => colors.WordHighlightStrong,
            MarkKind.Read => colors.WordHighlight,
            _ => colors.WordHighlightText,
        };

    private void OnDataChanged()
    {
        _laidOut = null;
        Changed?.Invoke();
    }

    /// <summary>The diagnostics that the document's editors show are replaced. Raised on the UI thread.</summary>
    private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CodeDocument.Diagnostics))
            OnDataChanged();
    }

    /// <summary>
    /// An edit may move lines, also one inside a line that wraps it anew while the text keeps its height. Laid out
    /// again when drawn, after the view's layout.
    /// </summary>
    private void OnTextChanged(object? sender, DocumentChangeEventArgs e) => OnDataChanged();

    /// <summary>
    /// The view laid out lines, which may change the text's height while its scroll bar stays as it was, as when the
    /// text fits in the view.
    /// </summary>
    private void OnLaidOut(object? sender, EventArgs e)
    {
        if (_laidOut is { } laidOut && laidOut.Height != _area.TextView.DocumentHeight)
            Changed?.Invoke();
    }

    private void OnCaretMoved(object? sender, EventArgs e) => Changed?.Invoke();
}
