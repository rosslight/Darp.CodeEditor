using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Logging;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Darp.CodeEditor.Highlighting;
using Darp.CodeEditor.Loading;
using Darp.CodeEditor.Scrolling;

namespace Darp.CodeEditor.Search;

/// <summary>
/// The editor's search and replace bar, at the top right of the text: the editor's own controls, in the color theme's
/// colors (<see cref="SearchBarColors"/>), laid out as Monaco's find widget (<see cref="SearchBarLayout"/>), and in
/// the app's font, not the editor's. Its tooltips and its boxes' context menu are the app's.
/// </summary>
/// <remarks>
/// <para>
/// It searches as the user types, in the background, and again after each change of the text: the UI thread only
/// shows the matches, which follow the edits until the next result replaces them.
/// </para>
/// <para>
/// A search keeps a limited number of matches (<see cref="TextSearch"/>), and the bar says so when it hits the limit.
/// Replace All acts only on a complete result for the current text and query: never on a partial one.
/// </para>
/// <para>
/// While it is open, the text can scroll up to room above its first line as tall as the bar is low, as in Monaco.
/// Opening, resizing or closing the bar does not move the text, except that opening on a selection under the bar
/// scrolls it clear. Where the bar moves the selection, opens, or moves or changes its size, it keeps the selected
/// match clear of itself; a match that the user scrolls under it stays there.
/// </para>
/// </remarks>
internal sealed class SearchBar : Border
{
    /// <summary>Monaco's widths: the bar's, and what it keeps clear at its right, twice the vertical scroll bar's.</summary>
    private const double FullWidth = 419;

    private const double RightMargin = 28;

    private readonly SearchTextBox _find = new() { PlaceholderText = "Find" };
    private readonly SearchToggle _matchCase = Toggle(SearchIcons.CaseSensitive, "Match Case");
    private readonly SearchToggle _wholeWord = Toggle(SearchIcons.WholeWord, "Match Whole Word");
    private readonly SearchText _count = new();
    private readonly SearchButton _previous = IconButton(SearchIcons.ArrowUp, "Previous Match");
    private readonly SearchButton _next = IconButton(SearchIcons.ArrowDown, "Next Match");
    private readonly SearchButton _close = IconButton(SearchIcons.Close, "Close");
    private readonly SearchTextBox _replace = new() { PlaceholderText = "Replace" };
    private readonly SearchButton _replaceOne = IconButton(SearchIcons.Replace, "Replace");
    private readonly SearchButton _replaceAll = IconButton(SearchIcons.ReplaceAll, "Replace All");
    private readonly SearchInput _replaceInput;

    /// <summary>Shows and hides the replace row, as Monaco's chevron at the left; hidden in a read-only editor.</summary>
    private readonly SearchButton _toggleReplace = IconButton(SearchIcons.ChevronRight, "Toggle Replace");

    private readonly SearchText _message = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };

    private readonly SearchBarLayout _layout;

    /// <summary>Whether the bar shows the replace row, unless the editor is read-only.</summary>
    private bool _replaceMode;

    /// <summary>The editor and what it shows, while it shows a document.</summary>
    private Shown? _shown;

    /// <summary>
    /// The text area that leaves room for the bar: the one of the document shown last, which keeps the editor's room
    /// while no document is shown.
    /// </summary>
    private TextAreaWithRoom? _roomArea;

    private TextAreaColors? _colors;

    private SearchBarColors _barColors = SearchBarColors.Default;

    /// <summary>The result of the last search, for the text and the query of then.</summary>
    private SearchResult? _result;

    /// <summary>The search under way in the background; null for none.</summary>
    private CancellationTokenSource? _searching;

    /// <summary>
    /// Where to move once the search under way has its result. A newer search that takes over keeps it: it replaces
    /// the search, not what the search was for.
    /// </summary>
    private Move _move;

    /// <summary>Where a search for a new query looks for its first match.</summary>
    private int _from;

    /// <summary>The bindings to the app's font where the editor is, while the bar is in the visual tree.</summary>
    private IDisposable[] _font = [];

    /// <summary>Where the bar was after the last layout, over the text.</summary>
    private Rect _laidOut;

    public SearchBar()
    {
        IsVisible = false;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Top;
        // As Monaco's: 4 pixels below the top, clear of the vertical scroll bar.
        Margin = new Thickness(0, 4, RightMargin, 0);
        // Under a frame in a translucent color too, as in CSS.
        BackgroundSizing = BackgroundSizing.OuterBorderEdge;
        ClipToBounds = true;
        // Not what the window around passes down: the bar's text is as the bar sets it.
        TextElement.SetFontWeight(this, FontWeight.Normal);
        TextElement.SetFontStyle(this, FontStyle.Normal);
        _toggleReplace.Width = 18;
        _toggleReplace.Height = double.NaN;
        _toggleReplace.CornerRadius = default;
        AutomationProperties.SetName(_find, "Find");
        AutomationProperties.SetName(_replace, "Replace");
        _replaceInput = new SearchInput(_replace) { IsVisible = false };
        Child = _layout = new SearchBarLayout(
            _toggleReplace,
            new SearchInput(_find, _matchCase, _wholeWord),
            _count,
            _previous,
            _next,
            _close,
            _replaceInput,
            _replaceOne,
            _replaceAll,
            _message
        );
        Paint();
        // Raised as soon as the text changed; TextChanged comes later, posted.
        _find.TextChanging += (_, _) => OnQueryChanged();
        _matchCase.IsCheckedChanged += (_, _) => OnQueryChanged();
        _wholeWord.IsCheckedChanged += (_, _) => OnQueryChanged();
        _toggleReplace.Click += (_, _) => ToggleReplaceRow();
        _previous.Click += (_, _) => FindPrevious();
        _next.Click += (_, _) => FindNext();
        _close.Click += (_, _) => Close();
        _replaceOne.Click += (_, _) => ReplaceOne();
        _replaceAll.Click += (_, _) => ReplaceAll();
        _find.KeyDown += OnFindKeyDown;
        _replace.KeyDown += OnReplaceKeyDown;
        // The chevron's key opens the replace row, but does not close it.
        ShowKeyWhenOpening(_toggleReplace, CodeEditorCommands.Replace, () => !_replaceInput.IsVisible);
        ShowKeyWhenOpening(_previous, CodeEditorCommands.FindPrevious, () => true);
        ShowKeyWhenOpening(_next, CodeEditorCommands.FindNext, () => true);
        LayoutUpdated += (_, _) => OnLaidOut();
        // Alt alone with a letter types a character on macOS.
        KeyModifiers toggleKeys = OperatingSystem.IsMacOS() ? KeyModifiers.Alt | KeyModifiers.Meta : KeyModifiers.Alt;
        AddToggleKey(_matchCase, new KeyGesture(Key.C, toggleKeys));
        AddToggleKey(_wholeWord, new KeyGesture(Key.W, toggleKeys));
        ToolTip.SetTip(_close, "Close (Escape)");
        ToolTip.SetTip(_replaceOne, "Replace (Enter)");
    }

    private enum Move
    {
        None,

        /// <summary>To the first match from where the search for a new query started.</summary>
        First,

        Next,
        Previous,
    }

    /// <summary>Whether the bar is open.</summary>
    public bool IsOpen => IsVisible;

    /// <summary>The colors of the color theme's text area, once it is loaded: the matches take them.</summary>
    public TextAreaColors? Colors
    {
        set
        {
            _colors = value;
            _shown?.Layer.Colors = value;
        }
    }

    /// <summary>The bar's colors, of the color theme once it is loaded.</summary>
    public SearchBarColors BarColors
    {
        set
        {
            _barColors = value;
            Paint();
        }
    }

    internal TextBox FindBox => _find;

    internal TextBox ReplaceBox => _replace;

    internal ToggleButton MatchCaseToggle => _matchCase;

    internal ToggleButton WholeWordToggle => _wholeWord;

    internal Button ReplaceAllButton => _replaceAll;

    /// <summary>The number of matches, and which one is selected.</summary>
    internal string? Count => _count.Text;

    /// <summary>Why the result is partial; null when it is complete.</summary>
    internal string? Message => _message.IsVisible ? _message.Text : null;

    /// <summary>
    /// Whether a search runs in the background, for the query, its options and the text as they are now: until its
    /// result is in, the bar shows the one before.
    /// </summary>
    internal bool IsSearching => _searching is not null;

    /// <summary>Whether the latest search failed: the bar shows the result before it.</summary>
    internal bool SearchFailed { get; private set; }

    /// <summary>The matches highlighted in the text, in its order; null for none.</summary>
    public TextSegmentCollection<TextSegment>? Matches => _shown?.Layer.Matches;

    /// <summary>Raised when <see cref="Matches"/> is replaced, or cleared.</summary>
    public event Action? MatchesChanged;

    /// <summary>Searches the document that <paramref name="editor"/> shows now, until <see cref="Detach"/>.</summary>
    public void Attach(CodeEditor editor, TextArea textArea, CodeDocument document)
    {
        var shown = new Shown(
            editor,
            textArea,
            document,
            textArea.Document,
            new SearchMatchLayer(textArea) { Colors = _colors }
        );
        _shown = shown;
        shown.Buffer.Changed += OnBufferChanged;
        shown.Buffer.TextChanged += OnTextChanged;
        editor.PropertyChanged += OnEditorPropertyChanged;
        if (textArea is TextAreaWithRoom area && area != _roomArea)
        {
            _roomArea?.SetRoom(0);
            _roomArea = area;
            UpdateRoom();
        }
        ShowReplaceRow();
        Search(Move.None);
    }

    /// <summary>Stops searching the document the editor showed: no more searches, and no highlights.</summary>
    public void Detach()
    {
        if (_shown is not { } shown)
            return;
        CancelSearch();
        _move = Move.None;
        shown.Buffer.Changed -= OnBufferChanged;
        shown.Buffer.TextChanged -= OnTextChanged;
        shown.Editor.PropertyChanged -= OnEditorPropertyChanged;
        shown.Layer.Dispose();
        _shown = null;
        _result = null;
        UpdateStatus();
    }

    /// <summary>
    /// Opens the bar, or the bar with its replace row, with <paramref name="text"/> as the query if given, and puts
    /// the keyboard in the query. An open bar keeps its replace row. With the replace row, as Monaco's Replace, the
    /// keyboard goes to the replacement where the query comes from a selection on one line or the keyboard is in the
    /// query already.
    /// </summary>
    public void Open(bool replace, string? text)
    {
        bool toReplacement = replace && (_find.IsFocused || SelectionOnOneLine() is not null);
        Open(replace, text, toReplacement ? _replace : _find, Move.None);
    }

    /// <summary>Selects the next match, opening the bar if it is closed, without taking the keyboard.</summary>
    public void FindNext(string? text) => Go(Move.Next, text);

    /// <summary>Selects the previous match, opening the bar if it is closed, without taking the keyboard.</summary>
    public void FindPrevious(string? text) => Go(Move.Previous, text);

    /// <summary>Closes the bar, and gives the keyboard back to the text.</summary>
    public void Close()
    {
        IsVisible = false;
        UpdateRoom();
        CancelSearch();
        _move = Move.None;
        _result = null;
        ShowMatches(null);
        UpdateStatus();
        _shown?.TextArea.Focus();
    }

    /// <summary>Shows the replace row in replace mode, unless the editor is read-only.</summary>
    public void UpdateReplaceRow()
    {
        ShowReplaceRow();
        UpdateStatus();
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // The editor's font is a monospace one; the bar takes the app's, where the editor is.
        if (this.FindAncestorOfType<CodeEditor>()?.GetVisualParent() is AvaloniaObject around)
        {
            _font =
            [
                this.Bind(TextElement.FontFamilyProperty, around.GetObservable(TextElement.FontFamilyProperty)),
                this.Bind(TextElement.FontSizeProperty, around.GetObservable(TextElement.FontSizeProperty)),
            ];
        }
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        foreach (IDisposable binding in _font)
            binding.Dispose();
        _font = [];
    }

    /// <summary>
    /// Narrows the bar with the editor, as Monaco narrows its find widget: 419 pixels wide and at least 15 from the
    /// editor's left edge, without the count in an editor of at most 447 pixels, at most 257 wide in one of at most
    /// 378, and 170 wide without the toggles in one of at most 328. It is never wider than the editor, unless its
    /// buttons would overlap: then it keeps the width that they need, and the editor cuts it off at its left edge.
    /// </summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        double editor = availableSize.Width + Margin.Left + Margin.Right;
        bool collapsed = editor <= 328;
        _count.IsVisible = editor > 447;
        _matchCase.IsVisible = !collapsed;
        _wholeWord.IsVisible = !collapsed;
        double width =
            collapsed ? 170
            : editor <= 378 ? 257
            : Math.Min(FullWidth, editor - RightMargin - 15);
        Size measured = base.MeasureOverride(availableSize.WithWidth(Math.Min(width, availableSize.Width)));
        MinWidth = _layout.LeastWidth + BorderThickness.Left + BorderThickness.Right;
        return measured;
    }

    /// <summary>Opens the bar, and puts the keyboard in <paramref name="focus"/>, if given, with its text selected.</summary>
    private void Open(bool replace, string? text, TextBox? focus, Move move)
    {
        bool wasOpen = IsOpen;
        _replaceMode = replace || (wasOpen && _replaceMode);
        ShowReplaceRow();
        IsVisible = true;
        // A bar shown for the first time has no size, and no text box in the visual tree, until it is laid out.
        UpdateLayout();
        UpdateRoom();
        // Only a bar that opens: one that is open already leaves where the user scrolled.
        if (!wasOpen)
            KeepSelectionClear();
        if (text is not null && text != _find.Text)
        {
            // A query that comes with opening leaves the caret where it is, unless a next or previous match is asked.
            _find.Text = text;
            _move = move;
        }
        else if (!wasOpen)
            Search(move);
        else if (move != Move.None)
            Go(move, null);
        if (focus is not null)
        {
            focus.Focus();
            focus.SelectAll();
        }
    }

    /// <summary>
    /// Shows the replace row in replace mode, unless the editor is read-only, and the chevron, which points down at the
    /// row while it shows, where the editor may change the text.
    /// </summary>
    private void ShowReplaceRow()
    {
        bool canReplace = _shown?.Editor.IsReadOnly == false;
        bool shows = _replaceMode && canReplace;
        _replaceInput.IsVisible = shows;
        _replaceOne.IsVisible = shows;
        _replaceAll.IsVisible = shows;
        _toggleReplace.IsVisible = canReplace;
        _toggleReplace.Icon = shows ? SearchIcons.ChevronDown : SearchIcons.ChevronRight;
    }

    /// <summary>Shows the replace row, or hides it, as the chevron does.</summary>
    private void ToggleReplaceRow()
    {
        _replaceMode = !_replaceInput.IsVisible;
        ShowReplaceRow();
        UpdateStatus();
    }

    /// <summary>
    /// Names in <paramref name="button"/>'s tooltip, as it opens, the editor's key for <paramref name="command"/>, which
    /// an app may have changed, while the key does what the button does.
    /// </summary>
    private void ShowKeyWhenOpening(SearchButton button, string command, Func<bool> keyApplies)
    {
        ToolTip.AddToolTipOpeningHandler(
            button,
            (_, _) =>
            {
                string? name = AutomationProperties.GetName(button);
                KeyGesture? key = keyApplies()
                    ? _shown?.Editor.KeyBindings.FirstOrDefault(b => Equals(b.CommandParameter, command))?.Gesture
                    : null;
                ToolTip.SetTip(button, key is null ? name : $"{name} ({key})");
            }
        );
    }

    /// <summary>Leaves room above the text's first line, as tall as the bar is low, while it is open.</summary>
    private void UpdateRoom()
    {
        _roomArea?.SetRoom(IsOpen ? Margin.Top + Bounds.Height : 0);
    }

    /// <summary>
    /// The bar moved or changed its size, as with its replace row or the editor's width: the room follows, and the
    /// selected match stays clear. After the layout, when the text is laid out too.
    /// </summary>
    private void OnLaidOut()
    {
        if (!IsOpen || Bounds == _laidOut)
            return;
        _laidOut = Bounds;
        UpdateRoom();
        if (_result is { } result && CurrentMatch(result) is { } match)
            KeepClear(match.StartOffset, match.EndOffset);
    }

    private void Go(Move move, string? text)
    {
        if (!IsOpen)
        {
            Open(false, text, focus: null, move);
            return;
        }
        if (_searching is null && _result is not null)
            Perform(move, _result);
        else
            _move = move;
    }

    private void OnQueryChanged()
    {
        _from = SelectionStart();
        Search(Move.First);
    }

    /// <summary>
    /// Starts a search of the current text in the background, in place of the one under way, if the bar is open and
    /// has a query; it moves the selection as <paramref name="move"/> says once its result is in, or as the search it
    /// replaces was to.
    /// </summary>
    private void Search(Move move)
    {
        CancelSearch();
        SearchFailed = false;
        if (move != Move.None)
            _move = move;
        if (!IsOpen || _shown is not { } shown || _find.Text is not { Length: > 0 } text)
        {
            _move = Move.None;
            _result = null;
            ShowMatches(null);
            UpdateStatus();
            return;
        }
        var query = new SearchQuery(text, _matchCase.IsChecked == true, _wholeWord.IsChecked == true);
        TextSnapshot snapshot = shown.Document.CurrentSnapshot;
        var searching = new CancellationTokenSource();
        _searching = searching;
        // Cancelled, the task ends as cancelled, not as failed.
        Task<SearchResult> search = Task.Factory.StartNew(
            () => TextSearch.Find(snapshot, query, searching.Token),
            searching.Token,
            TaskCreationOptions.DenyChildAttach,
            shown.Editor.BackgroundScheduler
        );
        search.ContinueWith(
            _ => Dispatcher.Post(() => OnSearched(search, searching)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
        UpdateStatus();
    }

    /// <summary>
    /// Shows the result of a search, unless a newer search, closing the bar or the editor's document replaced it.
    /// Its failure goes to the log either way.
    /// </summary>
    private void OnSearched(Task<SearchResult> search, CancellationTokenSource searching)
    {
        if (search.Exception is { } exception)
        {
            Logger
                .TryGet(LogEventLevel.Error, AssetFiles.LogArea)
                ?.Log(this, "The search failed: {Exception}", exception);
        }
        if (_searching != searching)
            return;
        _searching = null;
        SearchFailed = search.Exception is not null;
        if (SearchFailed || _shown is null)
            return;
        SearchResult result = search.Result;
        _result = result;
        ShowMatches(result.Matches);
        Move move = _move;
        _move = Move.None;
        Perform(move, result);
        UpdateStatus();
    }

    private void ShowMatches(TextSegmentCollection<TextSegment>? matches)
    {
        if (_shown is not { } shown || shown.Layer.Matches == matches)
            return;
        bool wereNone = shown.Layer.Matches is not { Count: > 0 };
        shown.Layer.Matches = matches;
        // A search without matches after another changes no marks.
        if (!wereNone || matches is { Count: > 0 })
            MatchesChanged?.Invoke();
    }

    private void CancelSearch()
    {
        _searching?.Cancel();
        _searching = null;
    }

    /// <summary>Selects a match as <paramref name="move"/> says, and scrolls it into view.</summary>
    private void Perform(Move move, SearchResult result)
    {
        if (_shown is not { } shown || result.Matches.Count == 0)
            return;
        TextSegmentCollection<TextSegment> matches = result.Matches;
        TextRange selection = shown.Editor.Selection.Range;
        TextSegment? match = move switch
        {
            Move.First => matches.FindFirstSegmentWithStartAfter(_from) ?? matches.FirstSegment,
            Move.Next => matches.FindFirstSegmentWithStartAfter(selection.End) ?? matches.FirstSegment,
            Move.Previous => matches.FindFirstSegmentWithStartAfter(selection.Start) is { } after
                ? matches.GetPreviousSegment(after) ?? matches.LastSegment
                : matches.LastSegment,
            _ => null,
        };
        if (match is not null)
            Select(match);
    }

    private void Select(TextSegment match)
    {
        if (_shown is not { } shown)
            return;
        shown.Editor.Selection = new TextSelection(match.StartOffset, match.EndOffset);
        shown.Editor.ScrollTo(new TextRange(match.StartOffset, match.Length));
        KeepClear(match.StartOffset, match.EndOffset);
    }

    /// <summary>
    /// Keeps the selection clear of the bar as it opens, where it is on one line: as a rule, the query comes from it, and
    /// it is the match.
    /// </summary>
    private void KeepSelectionClear()
    {
        if (SelectionOnOneLine() is { } selection)
            KeepClear(selection.Start, selection.End);
    }

    /// <summary>The selection, where it has text on one line; null otherwise.</summary>
    private TextRange? SelectionOnOneLine()
    {
        if (_shown is not { } shown)
            return null;
        TextRange selection = shown.Editor.Selection.Range;
        return
            selection.Length > 0
            && shown.Buffer.GetLineByOffset(selection.Start) == shown.Buffer.GetLineByOffset(selection.End)
            ? selection
            : null;
    }

    /// <summary>
    /// Scrolls the text down until the text from <paramref name="start"/> to <paramref name="end"/>, on one line, which
    /// shows, is clear of the bar: each row of it, where the line wraps. The bar does so where it moves the selection,
    /// opens, or moves or changes its size; a match that the user scrolls under it stays there.
    /// </summary>
    private void KeepClear(int start, int end)
    {
        if (_shown is not { } shown || this.GetVisualParent() is not Visual parent)
            return;
        TextView view = shown.TextArea.TextView;
        // Less half a pixel, which the rounding of the text's offsets may leave under the bar.
        Rect bar = Bounds.Deflate(0.5);
        double top = double.PositiveInfinity;
        bool covered = false;
        foreach (Rect row in Rows(view, start, end))
        {
            if (view.TranslatePoint(row.TopLeft, parent) is not { } at)
                return;
            top = Math.Min(top, at.Y);
            covered |= new Rect(at, row.Size).Intersects(bar);
        }
        if (covered && view.FindAncestorOfType<ScrollViewer>() is { } scrolled)
            scrolled.Offset -= new Vector(0, Bounds.Bottom - top);
    }

    /// <summary>
    /// Where the view shows the text from <paramref name="start"/> to <paramref name="end"/>, on one line: a box on each
    /// row of the line that it covers.
    /// </summary>
    private static IEnumerable<Rect> Rows(TextView view, int start, int end)
    {
        DocumentLine line = view.Document.GetLineByOffset(start);
        VisualLine visual = view.GetOrConstructVisualLine(line);
        int first = visual.GetVisualColumn(start - line.Offset);
        int last = visual.GetVisualColumn(end - line.Offset);
        foreach (TextLine row in visual.TextLines)
        {
            int rowStart = visual.GetTextLineVisualStartColumn(row);
            int from = Math.Max(first, rowStart);
            int to = Math.Min(last, rowStart + row.Length);
            if (from >= to)
                continue;
            double top = visual.GetTextLineVisualYPosition(row, VisualYPosition.LineTop);
            foreach (TextBounds bounds in row.GetTextBounds(from, to - from))
                yield return new Rect(bounds.Rectangle.X, top, bounds.Rectangle.Width, row.Height).Translate(
                    -view.ScrollOffset
                );
        }
    }

    /// <summary>
    /// Replaces the selected match, and selects the next one; without a selected match, selects the next one.
    /// </summary>
    private void ReplaceOne()
    {
        if (_shown is not { } shown || CurrentResult() is not { } result)
            return;
        if (CurrentMatch(result) is not { } match)
        {
            Perform(Move.Next, result);
            return;
        }
        string replacement = _replace.Text ?? "";
        int end = match.StartOffset + replacement.Length;
        shown.Buffer.Replace(match.StartOffset, match.Length, replacement);
        // The next search replaces the result; until then, the rest of it.
        result.Matches.Remove(match);
        if ((result.Matches.FindFirstSegmentWithStartAfter(end) ?? result.Matches.FirstSegment) is { } next)
            Select(next);
    }

    /// <summary>Replaces every match in one step, if the result has them all: never a partial result.</summary>
    private void ReplaceAll()
    {
        if (_shown is not { } shown || CurrentResult() is not { IsComplete: true } result)
            return;
        TextSegment[] matches = [.. result.Matches];
        string replacement = _replace.Text ?? "";
        using (shown.Buffer.RunUpdate())
        {
            // From the end, so that the matches still to replace keep their offsets.
            for (int i = matches.Length - 1; i >= 0; i--)
                shown.Buffer.Replace(matches[i].StartOffset, matches[i].Length, replacement);
        }
    }

    /// <summary>
    /// The result to replace in: one for the text and the query as they are, in an editor that may change the text. Null
    /// while a search is under way.
    /// </summary>
    private SearchResult? CurrentResult() =>
        _searching is null
        && _result is { } result
        && _shown is { Editor.IsReadOnly: false } shown
        && result.Version == shown.Document.CurrentSnapshot.Version
            ? result
            : null;

    /// <summary>The match that is selected; null for none.</summary>
    private TextSegment? CurrentMatch(SearchResult result)
    {
        if (_shown is not { } shown)
            return null;
        TextRange selection = shown.Editor.Selection.Range;
        return
            result.Matches.FindFirstSegmentWithStartAfter(selection.Start) is { } match
            && match.StartOffset == selection.Start
            && match.Length == selection.Length
            ? match
            : null;
    }

    private int SelectionStart() => _shown?.Editor.Selection.Range.Start ?? 0;

    /// <summary>Shows how many matches there are and which one is selected, and why a result is partial.</summary>
    private void UpdateStatus()
    {
        SearchResult? result = _result;
        int count = result?.Matches.Count ?? 0;
        CultureInfo culture = CultureInfo.CurrentCulture;
        _count.Text = result switch
        {
            // As in Monaco, an empty query has no results, in the bar's foreground: there is nothing to find.
            null => string.IsNullOrEmpty(_find.Text) ? "No results" : null,
            { Matches.Count: 0 } => "No results",
            _ => string.Format(
                culture,
                "{0} of {1:N0}{2}",
                Index(result) is { } index ? (index + 1).ToString(culture) : "?",
                count,
                result.IsComplete ? "" : "+"
            ),
        };
        _message.Text = result is { IsComplete: false }
            ? string.Format(
                culture,
                "More than {0:N0} matches: only the first {0:N0} show, and Replace All is off.",
                TextSearch.MaxMatches
            )
            : null;
        _message.IsVisible = _message.Text is not null;
        // As in Monaco, there is no match to go to without one.
        _previous.IsEnabled = count > 0;
        _next.IsEnabled = count > 0;
        _replaceAll.IsEnabled = CurrentResult() is { IsComplete: true, Matches.Count: > 0 };
        PaintCount();

        int? Index(SearchResult searched)
        {
            if (CurrentMatch(searched) is not { } current)
                return null;
            int index = 0;
            for (
                TextSegment? match = searched.Matches.FirstSegment;
                match != current;
                match = searched.Matches.GetNextSegment(match)
            )
                index++;
            return index;
        }
    }

    /// <summary>Keeps the matches on their text while the text changes.</summary>
    private void OnBufferChanged(object? sender, DocumentChangeEventArgs e) => _result?.Matches.UpdateOffsets(e);

    private void OnTextChanged(object? sender, EventArgs e)
    {
        if (IsOpen)
            Search(Move.None);
    }

    /// <summary>
    /// Counts the selected match again once the editor's selection has changed: the text area's own event comes while
    /// the editor still has its caret to take.
    /// </summary>
    private void OnEditorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == CodeEditor.SelectionProperty && IsOpen)
            UpdateStatus();
    }

    /// <summary>
    /// Enter selects the next match, and Shift+Enter the previous one. Tab goes on to the replacement, as in VS Code.
    /// </summary>
    private void OnFindKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab && e.KeyModifiers == KeyModifiers.None && _replaceInput.IsVisible)
            _replace.Focus(NavigationMethod.Tab);
        else if (e.Key == Key.Enter)
            Go(e.KeyModifiers == KeyModifiers.Shift ? Move.Previous : Move.Next, null);
        else
            return;
        e.Handled = true;
    }

    /// <summary>Enter replaces the selected match. Shift+Tab goes back to the query, as in VS Code.</summary>
    private void OnReplaceKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab && e.KeyModifiers == KeyModifiers.Shift)
            _find.Focus(NavigationMethod.Tab);
        else if (e.Key == Key.Enter)
            ReplaceOne();
        else
            return;
        e.Handled = true;
    }

    private void FindNext() => Go(Move.Next, null);

    private void FindPrevious() => Go(Move.Previous, null);

    /// <summary>Gives the bar and its controls the color theme's colors.</summary>
    private void Paint()
    {
        Background = _barColors.Background;
        BorderBrush = _barColors.Border;
        double frame = _barColors.Border is null ? 0 : 1;
        BorderThickness = new Thickness(frame);
        _layout.Frame = frame;
        _layout.ResizeBorder = _barColors.ResizeBorder;
        TextElement.SetForeground(this, _barColors.Foreground);
        _barColors.ApplyTo(Resources);
        PaintCount();
    }

    /// <summary>"No results" is in <c>errorForeground</c>, as in Monaco; a count in the bar's foreground.</summary>
    private void PaintCount()
    {
        if (_result is { Matches.Count: 0 })
            _count.Foreground = _barColors.Error;
        else
            _count.ClearValue(TextBlock.ForegroundProperty);
    }

    /// <summary>Lets <paramref name="gesture"/> turn <paramref name="toggle"/> on or off, and names it in its tooltip.</summary>
    private void AddToggleKey(SearchToggle toggle, KeyGesture gesture)
    {
        KeyBindings.Add(new KeyBinding { Gesture = gesture, Command = new ToggleCommand(toggle) });
        ToolTip.SetTip(toggle, $"{AutomationProperties.GetName(toggle)} ({gesture})");
    }

    /// <summary>Turns one of the bar's toggles on or off, by its key.</summary>
    private sealed class ToggleCommand(ToggleButton toggle) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => toggle.IsChecked = toggle.IsChecked != true;
    }

    private static SearchToggle Toggle(IReadOnlyList<Geometry> icon, string name)
    {
        var toggle = new SearchToggle { Icon = icon };
        AutomationProperties.SetName(toggle, name);
        return toggle;
    }

    /// <summary>A button with a codicon, named for screen readers; its tooltip is its name, with its key if it has one.</summary>
    private static SearchButton IconButton(IReadOnlyList<Geometry> icon, string name)
    {
        var button = new SearchButton { Icon = icon };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        return button;
    }

    /// <summary>
    /// The editor, its text area, the document it shows, the document's buffer, and the layer that highlights the
    /// matches.
    /// </summary>
    private sealed record Shown(
        CodeEditor Editor,
        TextArea TextArea,
        CodeDocument Document,
        TextDocument Buffer,
        SearchMatchLayer Layer
    );
}
