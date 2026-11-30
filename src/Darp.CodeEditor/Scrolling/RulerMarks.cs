using Avalonia;
using AvaloniaEdit.Document;
using Darp.CodeEditor.Diagnostics;
using Darp.CodeEditor.LanguageClient;

namespace Darp.CodeEditor.Scrolling;

/// <summary>What a mark under the vertical scroll bar's slider stands for, in the order they are drawn, the last on top.</summary>
internal enum MarkKind
{
    /// <summary>An occurrence of the word at the caret, without a server's.</summary>
    Word,

    /// <summary>An occurrence that reads the symbol at the caret.</summary>
    Read,

    /// <summary>An occurrence that writes it.</summary>
    Write,

    FindMatch,
    Information,
    Warning,
    Error,
}

/// <summary>A mark in the track: what it stands for, and where it is drawn, on whole device pixels.</summary>
internal readonly record struct RulerMark(MarkKind Kind, Rect Bounds);

/// <summary>
/// The marks under the vertical scroll bar's slider, as Monaco's overview ruler with its default two lanes lays them out:
/// diagnostics in the right lane, search matches and occurrences in the left one, the caret across both, and a line at
/// the left edge.
/// </summary>
/// <remarks>
/// <para>
/// A line's place in the track is its visual top times the track's height over the scroll extent, which holds the room
/// to scroll below the document, so that a mark lines up with the slider when its line is at the view's top. A mark
/// covers its range's lines, and is at least <see cref="MinHeight"/> high, around their middle. As in Monaco, marks of a
/// kind on the same or adjacent lines become one before they get their least height, and marks of a kind that overlap or
/// are a device pixel apart become one, so that their number grows with the track's pixels, not with the data.
/// </para>
/// <para>
/// Lines and their tops come from AvaloniaEdit's trees, O(log n) each, and only once for a line that several marks
/// share: no visual line is built for text out of view.
/// </para>
/// </remarks>
internal sealed class RulerMarks
{
    /// <summary>The least height of a mark, VS Code's.</summary>
    public const double MinHeight = 6;

    /// <summary>The height of the caret's mark, VS Code's.</summary>
    public const double CaretHeight = 2;

    private readonly Func<int, double> _lineTop;
    private readonly double _scaling;

    /// <summary>Device pixels per pixel of the text's height.</summary>
    private readonly double _ratio;

    /// <summary>The track's size, in device pixels.</summary>
    private readonly int _width;

    private readonly int _height;

    /// <summary>The lanes' left edges and widths, in device pixels, after the line at the left edge.</summary>
    private readonly int _left;

    private readonly int _leftWidth;
    private readonly int _right;
    private readonly int _rightWidth;

    /// <param name="lineTop">The visual top of a line by its number, from 1 to the line count plus one: the text's bottom.</param>
    /// <param name="extentHeight">The height that the text scrolls over, the room below the document included.</param>
    /// <param name="track">The size of the track.</param>
    /// <param name="scaling">Device pixels per pixel.</param>
    public RulerMarks(Func<int, double> lineTop, double extentHeight, Size track, double scaling)
    {
        _lineTop = lineTop;
        _scaling = scaling;
        _width = (int)Math.Round(track.Width * scaling);
        _height = (int)Math.Round(track.Height * scaling);
        _ratio = extentHeight > 0 ? _height / extentHeight : 0;
        // As Monaco splits the width into two lanes, beside its border.
        int lanes = Math.Max(0, _width - 1);
        _left = 1;
        _leftWidth = lanes / 2;
        _right = _left + _leftWidth;
        _rightWidth = lanes - _leftWidth;
    }

    /// <summary>Whether the track has no room for marks.</summary>
    public bool IsEmpty => _width <= 0 || _height <= 0 || _ratio <= 0;

    /// <summary>The line at the left edge, a device pixel wide.</summary>
    public Rect Border => ToRect(0, 1, 0, _height);

    /// <summary>
    /// The marks of the diagnostics, the search matches and the occurrences, in the current text of
    /// <paramref name="document"/>: each kind in the order of its text, the kinds in the order of
    /// <see cref="MarkKind"/>. Hints have none.
    /// </summary>
    public RulerMark[] Lay(
        TextDocument document,
        IEnumerable<DiagnosticMarker> diagnostics,
        IEnumerable<TextSegment> matches,
        IEnumerable<Occurrence> occurrences
    )
    {
        if (IsEmpty)
            return [];
        var runs = new Runs(this);
        var lines = new LineFinder(document);
        foreach (DiagnosticMarker marker in diagnostics)
        {
            MarkKind? kind = marker.Diagnostic.Severity switch
            {
                DiagnosticSeverity.Error => MarkKind.Error,
                DiagnosticSeverity.Warning => MarkKind.Warning,
                DiagnosticSeverity.Information => MarkKind.Information,
                _ => null,
            };
            if (kind is { } shown)
            {
                int start = marker.StartOffset;
                runs.Add(shown, lines.Of(start), lines.Of(start + marker.Length));
            }
        }
        foreach (TextSegment match in matches)
        {
            int start = match.StartOffset;
            runs.Add(MarkKind.FindMatch, lines.Of(start), lines.Of(start + match.Length));
        }
        foreach (Occurrence occurrence in occurrences)
        {
            MarkKind kind = occurrence.Kind switch
            {
                OccurrenceKind.Write => MarkKind.Write,
                OccurrenceKind.Read => MarkKind.Read,
                _ => MarkKind.Word,
            };
            runs.Add(kind, lines.Of(occurrence.Range.Start), lines.Of(occurrence.Range.End));
        }
        return runs.ToMarks();
    }

    /// <summary>
    /// The caret's mark on <paramref name="line"/>: <see cref="CaretHeight"/> high around the line's top, as in VS
    /// Code, across both lanes. Null without room.
    /// </summary>
    public Rect? Caret(int line)
    {
        if (IsEmpty)
            return null;
        int height = Math.Max(1, (int)(CaretHeight * _scaling));
        int top = Math.Clamp(Y(line) - height / 2, 0, Math.Max(0, _height - height));
        return ToRect(1, _width - 1, top, Math.Min(_height, top + height));
    }

    /// <summary>The device pixel row of a line's top.</summary>
    private int Y(int line) => (int)(_lineTop(line) * _ratio);

    private Rect ToRect(int left, int width, int top, int bottom) =>
        new(left / _scaling, top / _scaling, width / _scaling, (bottom - top) / _scaling);

    /// <summary>The runs of each kind, merged as they come in the order of their text.</summary>
    private sealed class Runs(RulerMarks ruler)
    {
        private readonly RulerMarks _ruler = ruler;
        private readonly List<(int Top, int Bottom)>[] _runs =
        [
            .. Enum.GetValues<MarkKind>().Select(_ => new List<(int, int)>()),
        ];
        /// <summary>Whole device pixels, at least <see cref="MinHeight"/>.</summary>
        private readonly int _minHeight = Math.Max(1, (int)Math.Ceiling(MinHeight * ruler._scaling));

        /// <summary>
        /// The rows of the last mark's top and bottom: marks often share their lines, and a mark's bottom is the next
        /// line's top. A row of a line's top costs a walk through AvaloniaEdit's height tree.
        /// </summary>
        private (int Line, int Y) _top;

        private (int Line, int Y) _bottom;

        /// <summary>The lines of each kind's last mark, which the next one on the same or the next line joins.</summary>
        private readonly (int First, int Last)?[] _lines = new (int, int)?[Enum.GetValues<MarkKind>().Length];

        /// <summary>Adds a mark of the lines from <paramref name="first"/> to <paramref name="last"/>.</summary>
        public void Add(MarkKind kind, int first, int last)
        {
            if (_lines[(int)kind] is { } lines)
            {
                if (first <= lines.Last + 1)
                {
                    _lines[(int)kind] = (lines.First, Math.Max(lines.Last, last));
                    return;
                }
                Place(kind, lines.First, lines.Last);
            }
            _lines[(int)kind] = (first, last);
        }

        /// <summary>Places a mark of the lines from <paramref name="first"/> to <paramref name="last"/> in the track.</summary>
        private void Place(MarkKind kind, int first, int last)
        {
            int top = Y(first);
            int bottom = Y(last + 1);
            (_top, _bottom) = ((first, top), (last + 1, bottom));
            if (bottom - top < _minHeight)
            {
                top = Math.Clamp((top + bottom) / 2 - _minHeight / 2, 0, Math.Max(0, _ruler._height - _minHeight));
                bottom = Math.Min(_ruler._height, top + _minHeight);
            }
            List<(int Top, int Bottom)> runs = _runs[(int)kind];
            // A short mark grows around its middle, so its top may lie above the last runs': it takes in each it reaches.
            while (runs.Count > 0 && top <= runs[^1].Bottom + 1)
            {
                (top, bottom) = (Math.Min(runs[^1].Top, top), Math.Max(runs[^1].Bottom, bottom));
                runs.RemoveAt(runs.Count - 1);
            }
            runs.Add((top, bottom));
        }

        private int Y(int line) =>
            line == _top.Line ? _top.Y
            : line == _bottom.Line ? _bottom.Y
            : _ruler.Y(line);

        public RulerMark[] ToMarks()
        {
            for (int kind = 0; kind < _lines.Length; kind++)
            {
                if (_lines[kind] is { } lines)
                    Place((MarkKind)kind, lines.First, lines.Last);
                _lines[kind] = null;
            }
            var marks = new RulerMark[_runs.Sum(runs => runs.Count)];
            int i = 0;
            for (int kind = 0; kind < _runs.Length; kind++)
            {
                (int left, int width) =
                    (MarkKind)kind >= MarkKind.Information
                        ? (_ruler._right, _ruler._rightWidth)
                        : (_ruler._left, _ruler._leftWidth);
                foreach ((int top, int bottom) in _runs[kind])
                    marks[i++] = new RulerMark((MarkKind)kind, _ruler.ToRect(left, width, top, bottom));
            }
            return marks;
        }
    }

    /// <summary>
    /// Finds the lines of offsets that come in the order of the text: from the line found last, it steps to the lines
    /// after it, which costs nothing, and looks a line up in AvaloniaEdit's tree only further on, where reading its
    /// offset and number walks the tree too.
    /// </summary>
    private sealed class LineFinder(TextDocument document)
    {
        /// <summary>How many lines it steps over before it looks a line up.</summary>
        private const int MaxSteps = 8;

        private readonly TextDocument _document = document;

        /// <summary>The line found last, its number, where it starts and where the next one starts.</summary>
        private DocumentLine? _line;

        private int _number;
        private int _start;
        private int _end = -1;

        public int Of(int offset)
        {
            if (offset >= _start && offset < _end)
                return _number;
            for (int step = 0; step < MaxSteps && offset >= _end && _line?.NextLine is { } next; step++)
                Take(next, _number + 1, _end);
            if (offset >= _start && offset < _end)
                return _number;
            DocumentLine line = _document.GetLineByOffset(offset);
            Take(line, line.LineNumber, line.Offset);
            return _number;
        }

        private void Take(DocumentLine line, int number, int start)
        {
            _line = line;
            _number = number;
            _start = start;
            // The last line, the only one without a line break, holds the text's end too.
            _end = line.DelimiterLength == 0 ? int.MaxValue : start + line.TotalLength;
        }
    }
}
