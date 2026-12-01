using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Logging;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using Darp.CodeEditor.Commands;
using Darp.CodeEditor.Editing;
using Darp.CodeEditor.Highlighting;
using Darp.CodeEditor.LanguageClient;
using Darp.CodeEditor.Loading;
using Darp.CodeEditor.Lsp;
using Darp.CodeEditor.Popups;

namespace Darp.CodeEditor.Completion;

/// <summary>
/// Completion in one editor's view of a document, as VS Code behaves by default: a list of the server's items below
/// the word being typed, which the typed text filters and ranks, and which commits the selected item into the text.
/// </summary>
/// <remarks>
/// <para>
/// Completion opens on Ctrl+Space, also on macOS, on the server's trigger characters, and on a word that typing ends or
/// starts, where the language's quick suggestions say (<see cref="QuickSuggest"/>). Until the server answers, no list
/// shows; what is typed meanwhile filters its answer, and so does what is typed while the list shows
/// (<see cref="CompletionFilter"/>). Opened by typing, an answer with nothing ends completion, and typing on in its word
/// opens nothing. A list that the server marks incomplete is asked for again as the user types on, and shows meanwhile.
/// Moving back before where completion was asked, and any edit before it, as by another editor of the document, asks
/// again while a word is left, as VS Code does when the caret moves back: the list's positions no longer fit the text.
/// </para>
/// <para>
/// Asked for by key, completion says what it waits for or lacks, as VS Code's suggest widget: once it has waited 50 ms
/// for an answer, from the first request that no answer followed, it says "Loading…" whenever the list shows nothing,
/// and an answer with nothing says "No suggestions.", until completion ends or a newer answer has items. That goes on
/// for the requests that completion asks after the key until it ends, as when the caret moves back. While it says
/// "No suggestions.", a word that typing starts after where completion was asked asks again, where typing opens
/// completion. While the document's server starts, the key applies too: its request is then a slow one, which waits
/// in the document until the server has opened it (<see cref="CodeDocument.CompletionAsync"/>).
/// </para>
/// <para>
/// Up, Down, Page Up and Page Down select among the rows that show, while there is more than one item; with one, they
/// go on to the text, as in VS Code. The accept commands, a click or one of the selected item's commit characters commit
/// it (<see cref="CompletionCommit"/>): accepting inserts or replaces, a click and a commit character insert, and a
/// commit character then goes in, unless the item put it in already. Then the item's command runs, if it asks for
/// completion or signature help. A frozen list commits by accepting and by a click, but not by commit characters. A
/// read-only editor neither completes nor commits.
/// </para>
/// <para>
/// <see cref="Close"/> ends completion, for every reason it ends: Escape, the caret leaving the line or moving back
/// past the word, a selection, a command other than completion's that moves the caret, an undo or a redo of the
/// document, and any other caret move that is not the keyboard's (<see cref="CaretMoves"/>), as by a click, an undo,
/// code or another editor's edit before the caret, the editor becoming read-only, the list scrolling out of view, the
/// text losing the keyboard focus, also to the search bar, which ends an accept that waits for the filter, a server
/// that starts or stops serving the document while the list shows rows of the server before, new colors, the list
/// running out of matches, and the editor no longer showing the document. Ending it hides its message too, and cancels
/// the request still under way with <c>$/cancelRequest</c>, and so does a newer request; a late answer is dropped.
/// </para>
/// </remarks>
internal sealed class CompletionController : IEditorFeature
{
    /// <summary>How long a request asked for by key waits before "Loading…" shows, as in VS Code.</summary>
    private static readonly TimeSpan s_loadingDelay = TimeSpan.FromMilliseconds(50);

    private readonly Dispatcher _dispatcher;
    private readonly TextArea _textArea;
    private readonly TextDocument _buffer;
    private readonly CodeDocument _document;
    private readonly CompletionView _view;
    private readonly CompletionCommit _commit;
    private readonly CompletionResolver _resolver;
    private readonly CompletionFilter _filter;
    private readonly QuickSuggest _quickSuggest;
    private readonly CaretMoves _caretMoves;

    /// <summary>Does the normal action of a key whose accept found nothing to commit.</summary>
    private readonly Action<KeyGesture> _performKey;

    /// <summary>Completion from its first request until it ends; null while there is none.</summary>
    private CompletionSession? _session;

    /// <summary>The view's commands, for the key that runs an accept.</summary>
    private CommandTable? _commands;

    public CompletionController(
        CodeEditor editor,
        TextArea textArea,
        CodeDocument document,
        BackgroundTextMateHighlighter highlighter,
        SnippetController snippets,
        TextChanges changes,
        CaretMoves caretMoves,
        TaskScheduler background,
        Action<KeyGesture> performKey
    )
    {
        _dispatcher = editor.Dispatcher;
        _textArea = textArea;
        _buffer = textArea.Document;
        _document = document;
        _caretMoves = caretMoves;
        _performKey = performKey;
        _view = new CompletionView(editor, textArea.TextView);
        _commit = new CompletionCommit(textArea, document, snippets, changes, RunFollowUp);
        _resolver = new CompletionResolver(_view, highlighter);
        _filter = new CompletionFilter(
            _view,
            new CompletionRanking(background),
            _resolver,
            textArea,
            document,
            WordBefore,
            this
        );
        _quickSuggest = new QuickSuggest(textArea, document, highlighter, WordBefore);
        _view.Clicked += OnClicked;
        _buffer.Changing += OnBufferChanging;
        _buffer.TextChanged += OnBufferTextChanged;
        _textArea.TextEntered += OnTextEntered;
        _textArea.Caret.PositionChanged += OnCaretPositionChanged;
        _textArea.SelectionChanged += OnSelectionChanged;
        _textArea.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, true);
        _textArea.LostFocus += OnClosingChange;
        _document.LanguageFeaturesChanged += OnLanguageFeaturesChanged;
        _view.LeftView += OnClosingChange;
    }

    /// <summary>Whether the list shows items, frozen or not.</summary>
    private bool IsShowing => _session is not null && _filter.IsShowing;

    /// <summary>
    /// Whether the accept keys apply: the list shows items that are not left behind. Otherwise the key does its normal
    /// action, as without a list.
    /// </summary>
    private bool CanAccept => IsShowing && !_filter.IsLeftBehind;

    /// <summary>Whether the user asked by key: when nothing matches, the list freezes or says so.</summary>
    public bool ByKey => _session?.ByKey == true;

    /// <summary>Whether a newer list is asked for, which may have what the one that shows lacks.</summary>
    public bool Asking => _session?.Pending is not null;

    /// <summary>
    /// Whether a request or an answer newer than <paramref name="answer"/> exists, whose list takes its place.
    /// </summary>
    public bool IsSuperseded(CompletionAnswer answer) =>
        _session is { } session && (session.Pending is not null || session.Answer != answer);

    /// <summary>
    /// The popups' and the icons' colors, from the color theme once it is loaded. New colors end completion.
    /// </summary>
    public void SetColors(PopupColors colors, SymbolIconColors? icons)
    {
        if (colors == _view.Colors && icons == _view.Icons)
            return;
        _view.Colors = colors;
        _view.Icons = icons;
        Close();
    }

    public void AddCommands(CommandTable commands)
    {
        _commands = commands;
        const CommandNeeds needs = CommandNeeds.TextFocus | CommandNeeds.Writable;
        commands.Add(
            CodeEditorCommands.TriggerSuggest,
            () => Ask(new CompletionTrigger(CompletionTriggerKind.Invoked), byKey: true),
            needs,
            () =>
                (_document.Features?.Completion is not null || _document.IsServerStarting)
                && _textArea.ReadOnlySectionProvider.CanInsert(_textArea.Caret.Offset)
        );
        commands.Add(
            CodeEditorCommands.ToggleSuggestionDetails,
            _resolver.ToggleDetails,
            CommandNeeds.TextFocus,
            () => IsShowing
        );
        commands.Add(CodeEditorCommands.AcceptSelectedSuggestion, () => Accept(replace: false), needs, () => CanAccept);
        commands.Add(
            CodeEditorCommands.AcceptAlternativeSelectedSuggestion,
            () => Accept(replace: true),
            needs,
            () => CanAccept
        );
    }

    /// <summary>
    /// Commits the selected item while the list shows: inserting, its text goes over the word up to the caret, and the
    /// rest of the word stays after it; replacing, it goes over the rest of the word too, or as far as the item's
    /// replace range reaches. While the filter of the current text still has to decide, that filter commits, and a key
    /// that finds nothing to commit does its normal action then.
    /// </summary>
    private void Accept(bool replace)
    {
        if (_filter.CanCommit(_filter.Selected, _session?.Answer))
            Commit(_filter.Selected, replace);
        else if (_session?.Answer is { } answer)
            _filter.CommitWhenFiltered(answer, replace, _commands?.Gesture);
    }

    /// <summary>
    /// The keys of completion's list while it shows more than one item, from the editor's key handler while the text area
    /// has the keyboard: those that select.
    /// </summary>
    /// <returns>Whether the key was completion's.</returns>
    public bool OnKeyDown(KeyEventArgs e) =>
        _session is not null && e.KeyModifiers == KeyModifiers.None && _filter.SelectByKey(e.Key);

    /// <summary>
    /// Text the user types, before it goes in: one of the selected item's commit characters commits it, and then goes in
    /// after it, if the item is known to match the current text. A frozen list commits nothing so, as in VS Code. A
    /// commit character that the item put in right before where the caret lands goes in once, as the colon of a named
    /// argument's <c>amount:|</c> and the parenthesis of a call's <c>Name(|)</c>; so does one that the item closed
    /// there, as in <c>Name()|</c>.
    /// </summary>
    public void OnTextInput(TextInputEventArgs e)
    {
        if (
            _session is { } session
            && _filter is { IsShowing: true, IsFrozen: false }
            && e.Text is [char typed]
            && _filter.Items[_filter.Selected].Item is { } item
            && item.CommitCharacters.Contains(typed)
            && _filter.CanCommit(_filter.Selected, session.Answer)
        )
        {
            TextSnapshot before = _document.CurrentSnapshot;
            Commit(_filter.Selected);
            e.Handled = _document.CurrentSnapshot != before && IsBeforeCaret(typed);
        }
    }

    /// <summary>
    /// Whether <paramref name="typed"/> is right before the caret, or right before a character there that closes it as
    /// one of the language's brackets.
    /// </summary>
    private bool IsBeforeCaret(char typed)
    {
        int caret = _textArea.Caret.Offset;
        if (caret > 0 && _buffer.GetCharAt(caret - 1) == typed)
            return true;
        return caret > 1
            && _buffer.GetCharAt(caret - 2) == typed
            && LanguageConfiguration
                .Of(_document.Language)
                .Brackets.Contains(new CharacterPair(typed.ToString(), _buffer.GetCharAt(caret - 1).ToString()));
    }

    /// <summary>Does the normal action of a key whose accept waited for the filter and found nothing to commit.</summary>
    public void PerformKey(KeyGesture key) => _performKey(key);

    /// <summary>
    /// Ends completion: closes the list, cancels the server's requests still under way, and drops what they would show.
    /// </summary>
    /// <returns>Whether the list or a message showed.</returns>
    public bool Close()
    {
        if (_session is not { } session)
            return false;
        bool showed = _view.IsOpen;
        _session = null;
        session.Pending?.Cancellation.Cancel();
        session.LoadingDelay = null;
        _filter.End();
        _view.Hide();
        _resolver.Clear();
        return showed;
    }

    public void Dispose()
    {
        Close();
        _commit.Dispose();
        _quickSuggest.Dispose();
        _view.Clicked -= OnClicked;
        _buffer.Changing -= OnBufferChanging;
        _buffer.TextChanged -= OnBufferTextChanged;
        _textArea.TextEntered -= OnTextEntered;
        _textArea.Caret.PositionChanged -= OnCaretPositionChanged;
        _textArea.SelectionChanged -= OnSelectionChanged;
        _textArea.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
        _textArea.LostFocus -= OnClosingChange;
        _document.LanguageFeaturesChanged -= OnLanguageFeaturesChanged;
        _view.LeftView -= OnClosingChange;
    }

    /// <summary>
    /// Asks the server for completion at the caret. While completion is open, the request replaces the one under way,
    /// and what shows stays until it answers. Asked <paramref name="byKey"/>, it says when it is loading and when
    /// nothing matches.
    /// </summary>
    private void Ask(CompletionTrigger trigger, bool byKey = false)
    {
        int caret = _textArea.Caret.Offset;
        if (!_textArea.ReadOnlySectionProvider.CanInsert(caret))
            return;
        var request = new CompletionRequest(_document.CurrentSnapshot, WordBefore(caret));
        CompletionSession session = _session ??= new CompletionSession();
        session.ByKey |= byKey;
        session.Pending?.Cancellation.Cancel();
        session.Pending = request;
        // Rows that this request leaves behind, as it is for another word, go at once.
        if (_filter.IsLeftBehind)
            _filter.Hide();
        // "Loading…" goes on for this request, at its word.
        if (_view.ShowsLoading)
            _view.ShowLoading(request.Word.Start);
        if (session.ByKey && session.LoadingDelay is null)
            session.LoadingDelay = WaitToShowLoading(session);
        AskAsync(session, request, trigger);
    }

    /// <summary>
    /// Starts the wait after which "Loading…" can show, so that an answer that comes soon shows without it: from then
    /// on it shows whenever the list shows nothing, until an answer comes.
    /// </summary>
    private ITimer WaitToShowLoading(CompletionSession session)
    {
        ITimer? delay = null;
        delay = _document.TimeProvider.CreateTimer(
            _ =>
                _dispatcher.Post(() =>
                {
                    if (_session != session || session.LoadingDelay != delay)
                        return;
                    session.IsLoadingDue = true;
                    ShowLoadingIfDue();
                }),
            null,
            s_loadingDelay,
            Timeout.InfiniteTimeSpan
        );
        return delay;
    }

    /// <summary>Says "Loading…" while the list shows nothing and a request asked by key has waited the delay.</summary>
    public void ShowLoadingIfDue()
    {
        if (_session is { IsLoadingDue: true, Pending: { } pending } && !_view.IsOpen)
            _view.ShowLoading(pending.Word.Start);
    }

    /// <summary>Shows the server's answer, unless completion ended or asked again meanwhile.</summary>
    private async void AskAsync(CompletionSession session, CompletionRequest request, CompletionTrigger trigger)
    {
        try
        {
            CompletionList? list = await _document.CompletionAsync(request.Word, trigger, request.Cancellation.Token);
            // A list from a server that no longer serves the document as it did, as one that opened it anew under the
            // path of a Save As meanwhile, counts as nothing.
            if (_session == session && session.Pending == request)
                Answer(session, request, list is { IsCurrent: false } ? null : list);
        }
        catch (Exception e)
        {
            Logger.TryGet(LogEventLevel.Error, AssetFiles.LogArea)?.Log(this, "Completion failed: {Exception}", e);
        }
    }

    /// <summary>Shows <paramref name="list"/>, the answer to <paramref name="request"/>, which was under way.</summary>
    private void Answer(CompletionSession session, CompletionRequest request, CompletionList? list)
    {
        session.Pending = null;
        session.LoadingDelay = null;
        session.IsLoadingDue = false;
        if (list is null || list.Items.Count == 0)
        {
            // Asked by key, the list says that nothing matches, as the filter finds. Otherwise a complete list
            // without items ends completion.
            if (!session.ByKey)
            {
                // An accept that waits for the text and caret that this answer is for does its key's normal
                // action: there is nothing to commit from, as when the list that showed matched nothing. Some
                // servers answer nothing, incomplete, in strings and comments: asking again on each key there
                // would never end.
                KeyGesture? pressed = _filter.TakeWaitingKey();
                Close();
                _quickSuggest.Quiet(request);
                if (pressed is { } key)
                    _performKey(key);
                return;
            }
            list ??= new CompletionList([], isIncomplete: false, resolve: null, request.Snapshot, isCurrent: null);
        }
        session.Answer = new CompletionAnswer(list, request);
        Update();
    }

    /// <summary>Follows the caret: filters the list with what is typed, asks again, or ends completion.</summary>
    private void Update()
    {
        if (_session is not { } session)
            return;
        int caret = _textArea.Caret.Offset;
        CompletionRequest latest = session.Latest;
        if (
            !_textArea.Selection.IsEmpty
            || (!latest.IsStale && _buffer.GetLineByOffset(caret) != _buffer.GetLineByOffset(latest.Offset))
        )
        {
            Close();
            return;
        }
        if (latest.IsStale || caret < latest.Offset)
        {
            // Back before where completion was asked, or the text before it changed: the list does not fit.
            if (WordBefore(caret).Length == 0)
            {
                Close();
                return;
            }
            _filter.Hide();
            Ask(new CompletionTrigger(CompletionTriggerKind.Invoked));
            return;
        }
        if (session.Answer is not { } answer)
            return;
        if (answer.List.IsIncomplete && caret > latest.Offset && WordBefore(caret).Length > 0)
            Ask(new CompletionTrigger(CompletionTriggerKind.TriggerForIncompleteCompletions));
        _filter.Run(answer);
    }

    /// <summary>
    /// Commits the item at <paramref name="index"/> of the list, as it was resolved, with
    /// <see cref="CompletionCommit"/>: completion ends first. The resolve of an item whose additional edits are still to
    /// come is taken out of the resolver, so that ending completion does not cancel it.
    /// </summary>
    public void Commit(int index, bool replace = false)
    {
        if (_filter.ShownAnswer is not { } answer)
            return;
        CompletionItem selected = _filter.Items[index].Item;
        CompletionItem item = _resolver.ResolvedOf(selected) ?? selected;
        ItemResolve? late =
            item.AdditionalEdits is null && answer.List.Resolves ? _resolver.Take(selected, answer.List) : null;
        Close();
        _commit.Commit(item, answer, replace, late);
    }

    /// <summary>
    /// A committed item's command, after the commit: asking for completion asks as typing would, such as for the value
    /// after a property's name, and asking for signature help asks as its key does, such as in the call whose
    /// parentheses the item put in. No other command runs: these two follow from what an item puts in.
    /// </summary>
    private void RunFollowUp(string command)
    {
        if (command == CodeEditorCommands.TriggerSuggest)
            Ask(new CompletionTrigger(CompletionTriggerKind.Invoked));
        else if (command == CodeEditorCommands.TriggerParameterHints)
            _commands?.TryRunFromApp(command);
    }

    /// <summary>
    /// A click on a row commits its item where a commit may: also on a frozen list while the filter of what was typed
    /// last still runs, as the frozen list's rows show what the click commits; never from rows left behind.
    /// </summary>
    private void OnClicked(int index)
    {
        if (
            _session is { } session
            && _filter.IsShowing
            && !_filter.IsLeftBehind
            && index >= 0
            && index < _filter.Items.Count
            && (_filter.IsFrozen || _filter.CanCommit(index, session.Answer))
        )
        {
            Commit(index);
        }
    }

    /// <summary>
    /// Opens completion on the server's trigger characters, and where typing opens it: also while the list says
    /// "No suggestions.", in a word that starts after where completion was asked, as VS Code asks again on heading into
    /// a new word while it has nothing to show.
    /// </summary>
    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        if (e.Text is not { Length: > 0 } text || _document.Features?.Completion is not { } provider)
            return;
        char typed = text[^1];
        if (provider.TriggerCharacters.Contains(typed))
            Ask(new CompletionTrigger(CompletionTriggerKind.TriggerCharacter, typed));
        else if ((_session is null || IsInNewWordWithoutSuggestions(_session)) && _quickSuggest.Opens(typed))
            Ask(new CompletionTrigger(CompletionTriggerKind.Invoked));
    }

    /// <summary>
    /// Whether the list says "No suggestions." while the caret is in a word that starts after where completion was
    /// asked.
    /// </summary>
    private bool IsInNewWordWithoutSuggestions(CompletionSession session) =>
        _filter.ShowsNoMatch && WordBefore(_textArea.Caret.Offset).Start > session.Latest.Offset;

    /// <summary>
    /// A caret that the keyboard moves filters, asks again or ends completion; any other move ends it.
    /// </summary>
    private void OnCaretPositionChanged(object? sender, EventArgs e)
    {
        if (_caretMoves.Mover == CaretMover.Keyboard)
            Update();
        else
            Close();
    }

    /// <summary>
    /// A selection ends completion, also one that the keyboard makes, as Shift+Right, which moves the caret before it
    /// selects.
    /// </summary>
    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (!_textArea.Selection.IsEmpty)
            Close();
    }

    /// <summary>
    /// A part of a change before where completion was asked makes the request stale. An undo or a redo ends
    /// completion, however it was asked for, by key, command or the app, and also where it leaves the caret: the
    /// document's undo stack accepts no changes while it applies one.
    /// </summary>
    private void OnBufferChanging(object? sender, DocumentChangeEventArgs e)
    {
        if (_session is not { } session)
            return;
        if (!_buffer.UndoStack.AcceptChanges)
        {
            Close();
            return;
        }
        foreach (CompletionRequest? request in (CompletionRequest?[])[session.Answer?.Request, session.Pending])
        {
            if (request is { IsStale: false } && e.Offset < request.Offset)
                request.IsStale = true;
        }
    }

    /// <summary>
    /// After any change of the text, by this editor, another editor of the document or code: follows it, also when it
    /// left the caret where it was. The filter under way, and a commit that waits for it, are for older text.
    /// </summary>
    private void OnBufferTextChanged(object? sender, EventArgs e) => Update();

    private void OnClosingChange(object? sender, EventArgs e) => Close();

    /// <summary>
    /// A server that starts or stops serving the document, or opens it anew, ends a list that shows if its rows came
    /// from the server as it was before. An answer held from it, as for "No suggestions.", gives way to an answer with
    /// nothing, but incomplete, so that none of its rows shows again and the next character typed in the word asks
    /// again; "No suggestions." stays. An answer from the server as it is now stays, as when the notice that the server
    /// opened the document comes after the answer to a request that waited for it. A request under way ends with its
    /// answer, nothing from a server that ended.
    /// </summary>
    private void OnLanguageFeaturesChanged(object? sender, EventArgs e)
    {
        if (_filter.ShownAnswer is { List.IsCurrent: false })
        {
            Close();
            return;
        }
        if (_session?.Answer is not { List.IsCurrent: false } answer)
            return;
        _session.Answer = answer with
        {
            List = new CompletionList([], isIncomplete: true, resolve: null, answer.List.Snapshot, isCurrent: null),
        };
        // The filter of the answer before, if one runs, gives way.
        _filter.Run(_session.Answer);
    }

    /// <summary>A click in the text ends completion, also one that leaves the caret where it is.</summary>
    private void OnPointerPressed(object? sender, PointerPressedEventArgs e) => Close();

    private TextRange WordBefore(int caret) => CompletionRequest.WordBefore(_buffer, caret);
}
