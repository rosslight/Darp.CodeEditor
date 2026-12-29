using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Darp.CodeEditor.Lsp;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Tags;
using Microsoft.CodeAnalysis.Text;

namespace Darp.CodeEditor.CSharpScript.Server;

/// <summary>
/// One answer to <c>textDocument/completion</c>, from Roslyn's completion service. It holds its version of the script,
/// so its items resolve after the user typed on.
/// </summary>
internal sealed class ScriptCompletions
{
    /// <summary>
    /// The characters that commit an item as they are typed, unless its rules change them: Roslyn's, which its own server
    /// gives clients too.
    /// </summary>
    public static readonly string[] CommitCharacters =
    [
        .. CompletionRules.Default.DefaultCommitCharacters.Select(c => c.ToString()),
    ];

    /// <summary>Roslyn's tag of an obsolete symbol's item, which its public <see cref="WellKnownTags"/> lacks.</summary>
    private const string DeprecatedTag = "Deprecated";

    private static readonly int[] s_deprecated = [CompletionItemTag.Deprecated];

    /// <summary>
    /// The keywords of the directives that scripts can't use (<see cref="ScriptDiagnostics"/>). No other context has
    /// keywords of these names.
    /// </summary>
    private static readonly FrozenSet<string> s_unsupportedDirectives = FrozenSet.Create("r", "load", "line");

    private readonly ScriptSnapshot _script;
    private readonly Task<Answer?> _answer;
    private readonly CancellationToken _cancellationToken;

    /// <summary>
    /// Whether the client takes an <c>InsertReplaceEdit</c>: inside a word, an item then goes in before the rest of the
    /// word or over it, as the user chooses. Without, it goes in before it.
    /// </summary>
    private readonly bool _insertReplace;

    /// <summary>
    /// Starts asking for the list that <paramref name="parameters"/> ask for, with an <c>InsertReplaceEdit</c> where an
    /// item goes over more than it inserts over, if <paramref name="insertReplace"/>.
    /// </summary>
    public ScriptCompletions(
        int id,
        ScriptSnapshot script,
        CompletionParams parameters,
        bool insertReplace,
        CancellationToken cancellationToken
    )
    {
        Id = id;
        _script = script;
        _insertReplace = insertReplace;
        _cancellationToken = cancellationToken;
        int offset = script.Lines.ToOffset(parameters.Position);
        _answer = Task.Run(
            () => AnswerAsync(offset, Trigger(parameters.Context), cancellationToken),
            cancellationToken
        );
        Items = ItemsAsync();
    }

    /// <summary>Names this list among the server's: its items carry it, to resolve in it.</summary>
    public int Id { get; }

    /// <summary>The answer.</summary>
    public Task<LspCompletionList?> Items { get; }

    /// <summary>
    /// Whether the answer never reaches the client: the client cancelled the request, or the answer failed.
    /// </summary>
    public bool IsDropped => _cancellationToken.IsCancellationRequested || Items.IsFaulted || Items.IsCanceled;

    /// <summary>Whether the answer is ready for the client.</summary>
    public bool IsAnswered => Items.IsCompletedSuccessfully && !IsDropped;

    /// <summary>
    /// <paramref name="item"/> with its signature and documentation, and for a type or extension method from a namespace
    /// that the script does not import, the <c>using</c> that it adds.
    /// </summary>
    public async Task<LspCompletionItem?> ResolveAsync(
        LspCompletionItem item,
        int index,
        CancellationToken cancellationToken
    )
    {
        if (await _answer.ConfigureAwait(false) is not { } answer || index >= answer.List.ItemsList.Count)
            return item;
        CompletionItem roslynItem = answer.List.ItemsList[index];
        if (answer.Imports.TryGetValue(index, out CompletionItem? import))
            item = item with { AdditionalTextEdits = await ImportAsync(answer, import, cancellationToken) };
        CompletionDescription? description = await answer
            .Service.GetDescriptionAsync(answer.Document, roslynItem, cancellationToken)
            .ConfigureAwait(false);
        if (description is null)
            return item;
        // Roslyn's description is the signature, then a line break, then what the XML docs say.
        int lineBreak = description.TaggedParts.ToList().FindIndex(part => part.Tag == TextTags.LineBreak);
        string detail = string.Concat(
            (lineBreak < 0 ? description.TaggedParts : description.TaggedParts[..lineBreak]).Select(part => part.Text)
        );
        string documentation = lineBreak < 0 ? "" : Markdown.Of(description.TaggedParts[(lineBreak + 1)..]).Trim();
        return item with
        {
            Detail = detail.Length == 0 ? null : detail,
            Documentation = documentation.Length == 0 ? null : new LspMarkupContent("markdown", documentation),
        };
    }

    /// <summary>
    /// Roslyn's trigger for the client's: a trigger character as typed, so that Roslyn answers only where it means
    /// something, and anything else as asked for.
    /// </summary>
    private static CompletionTrigger Trigger(Lsp.CompletionContext context) =>
        context is { TriggerKind: Lsp.CompletionTriggerKind.TriggerCharacter, TriggerCharacter: [char typed] }
            ? CompletionTrigger.CreateInsertionTrigger(typed)
            : CompletionTrigger.Invoke;

    private async Task<LspCompletionList?> ItemsAsync() => (await _answer.ConfigureAwait(false))?.Items;

    private async Task<Answer?> AnswerAsync(int offset, CompletionTrigger trigger, CancellationToken cancellationToken)
    {
        Document document = await CompletedDocumentAsync(offset, cancellationToken).ConfigureAwait(false);
        if (CompletionService.GetService(document) is not { } service)
            return null;
        CompletionList list = await service
            .GetCompletionsAsync(document, offset, trigger, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        // An empty list has no span of its own to take the typed text from.
        if (list.ItemsList.Count == 0)
            return new Answer(
                service,
                document,
                list,
                new LspCompletionList(IsIncomplete: false, []),
                FrozenDictionary<int, CompletionItem>.Empty
            );
        string typed = _script.Text.ToString(TextSpan.FromBounds(list.Span.Start, offset));
        // Without the directives that scripts can't use, another can match what was typed, as "region" matches "#r":
        // only a key commits it then, so that "#r " stays as typed.
        var commit = new CommitRules(list, typed, onlyByKey: list.ItemsList.Any(IsUnsupportedDirective));
        SemanticModel? model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        CompletionSymbols? symbols = model is null
            ? null
            : CompletionSymbols.At(model, list.Span.Start, cancellationToken);
        SyntaxNode? root = model is null
            ? null
            : await model.SyntaxTree.GetRootAsync(cancellationToken).ConfigureAwait(false);
        bool inDocumentation = root is not null && IsInDocumentation(root, offset);
        // Where a method's call fits is the same for all items: they go over the same word.
        bool callsFit = root is not null && CallCompletion.Fits(root, list.Span, inDocumentation);
        var items = new List<LspCompletionItem>(list.ItemsList.Count);
        var imports = new List<int>();
        // Nearly every item goes over the same word: its ranges, written as often, are built once.
        (TextSpan Insert, TextSpan Replace, LspCompletionEdit? Edit) last = default;
        for (int index = 0; index < list.ItemsList.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CompletionItem item = list.ItemsList[index];
            if (IsUnsupportedDirective(item))
                continue;
            // Edits elsewhere in the text, such as an override's, are out of scope: the client takes no such edit. Those
            // of a documentation comment's tags are complex only as they go over the "<" before the word or put the
            // caret inside the tag, and go in whole. An import's using comes with resolve.
            if (item.IsComplexTextEdit && !inDocumentation)
            {
                if (ScriptImports.MayBe(item))
                    imports.Add(index);
                continue;
            }
            CompletionChange change = await service
                .GetChangeAsync(document, item, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (change.TextChanges.Length > 1)
                continue;
            TextSpan span = change.TextChange.Span;
            TextSpan insert = UpToCaret(span);
            string label = Label(item);
            string filterText = FilterText(item, span);
            // The client matches what was typed from the edit's start: so too over a tag's "<".
            if (span.Start < list.Span.Start)
                filterText = _script.Text.ToString(TextSpan.FromBounds(span.Start, list.Span.Start)) + filterText;
            string newText = change.TextChange.NewText ?? "";
            int caret = change.NewPosition is { } position ? position - span.Start : newText.Length;
            bool isSnippet = caret >= 0 && caret < newText.Length;
            if (isSnippet)
                newText = Snippets.Escape(newText[..caret]) + "$0" + Snippets.Escape(newText[caret..]);
            // Roslyn puts in a named argument's name alone, for the colon to be typed. The item puts in the colon too,
            // and goes over one that follows past white space on the line, so that one stays, also when it is typed:
            // the typed colon commits the item and goes in once. A colon after a line break or a comment stays where
            // it is, after the name alone, and typing another commits nothing. Inserting goes over the colon too unless
            // the rest of the word stays between.
            bool colonCommits = true;
            if (item.DisplayTextSuffix == ":" && newText == item.DisplayText)
            {
                (int End, bool Apart)? colon = await ColonAfterAsync(document, span.End, cancellationToken)
                    .ConfigureAwait(false);
                colonCommits = colon is not { Apart: true };
                if (colonCommits)
                {
                    newText = label;
                    if (colon is { End: var end })
                    {
                        if (insert == span)
                            insert = TextSpan.FromBounds(span.Start, end);
                        span = TextSpan.FromBounds(span.Start, end);
                    }
                }
            }
            char group = Group(item, symbols);
            // Variables and members show their type; named arguments don't.
            string? type = group is not (NamedArgumentGroup or OtherGroup) ? symbols?.TypeOf(item) : null;
            // A method whose overloads the server can't find goes in as one that takes arguments.
            Call? call =
                callsFit && insert == span && !isSnippet && CallCompletion.IsMethod(item)
                    ? symbols?.CallOf(item) ?? new Call(TakesArguments: true, NamesTypeArguments: false)
                    : null;
            LspCompletionItem lsp = ToLsp(item, index, insert, span, newText, filterText, isSnippet, group, type, call);
            items.Add(
                colonCommits
                    ? lsp
                    : lsp with
                    {
                        CommitCharacters = [.. (lsp.CommitCharacters ?? CommitCharacters).Where(c => c != ":")],
                    }
            );
        }
        bool asksAgain = commit.AsksAgain;
        var sent = new Dictionary<int, CompletionItem>();
        if (imports.Count > 0)
        {
            // Without a typed name, the thousands of them would all be sent; typing one asks again.
            if (typed.Length == 0)
                asksAgain = true;
            else if (
                await document.Project.GetCompilationAsync(cancellationToken).ConfigureAwait(false) is { } compilation
            )
            {
                (IReadOnlyList<(int Index, IReadOnlyList<IMethodSymbol> Overloads)> best, bool more) =
                    ScriptImports.Best(
                        list.ItemsList,
                        imports,
                        typed,
                        item => FilterText(item, list.Span),
                        items.Count,
                        compilation,
                        await ReceiverAsync(document, list.Span, cancellationToken).ConfigureAwait(false),
                        cancellationToken
                    );
                TextSpan insert = UpToCaret(list.Span);
                foreach ((int index, IReadOnlyList<IMethodSymbol> overloads) in best)
                {
                    CompletionItem item = list.ItemsList[index];
                    // Roslyn's lists share these items, and each list moves them to its span: a copy keeps this one's,
                    // which resolve needs.
                    sent[index] = item.AddProperty(nameof(ScriptCompletions), "");
                    Call? call =
                        callsFit && insert == list.Span
                            ? CallCompletion.Of(overloads, item.DisplayTextSuffix == "<>")
                            : null;
                    items.Add(
                        ToLsp(
                            item,
                            index,
                            insert,
                            list.Span,
                            item.DisplayText,
                            FilterText(item, list.Span),
                            isSnippet: false,
                            ImportGroup,
                            overloads.Count > 0 ? CompletionSymbols.Display(overloads[0].ReturnType) : null,
                            call
                        )
                    );
                }
                asksAgain |= more;
            }
        }
        return new Answer(service, document, list, new LspCompletionList(asksAgain, items), sent.ToFrozenDictionary());

        // Inside a word, Roslyn's edit goes over the rest of it. Inserting, as VS Code does by default, goes up to the
        // caret, and the rest stays after the item.
        TextSpan UpToCaret(TextSpan span) => TextSpan.FromBounds(span.Start, Math.Min(span.End, offset));

        // A method's item that goes in as a call (CallCompletion), whose text is the method's name, puts in its
        // parentheses: with the caret between them and the command that opens its parameter hints when it takes
        // arguments, and else after them. Only "(" commits it, where anything does. One that names its type arguments
        // puts in angle brackets before, with the caret between them first, and only "<" commits it.
        LspCompletionItem ToLsp(
            CompletionItem item,
            int index,
            TextSpan insert,
            TextSpan replace,
            string newText,
            string filterText,
            bool isSnippet,
            char group,
            string? type,
            Call? call
        )
        {
            if (last.Edit is null || last.Insert != insert || last.Replace != replace)
                last = (insert, replace, Edit(insert, replace));
            string[]? commitCharacters = commit.Of(item);
            if (call is { } shape)
            {
                string name = Snippets.Escape(newText);
                (newText, isSnippet) = shape switch
                {
                    { NamesTypeArguments: true, TakesArguments: true } => (name + "<$1>($0)", true),
                    { NamesTypeArguments: true } => (name + "<$1>()$0", true),
                    { TakesArguments: true } => (name + "($0)", true),
                    _ => (newText + "()", false),
                };
                if (commitCharacters is not [])
                {
                    commitCharacters = shape.NamesTypeArguments
                        ? CallCompletion.TypeArgumentCommitCharacters
                        : CallCompletion.CommitCharacters;
                }
            }
            LspCompletionEdit edit = last.Edit with { NewText = newText };
            string label = Label(item);
            return new LspCompletionItem(
                label,
                Kind(item),
                edit,
                new JsonArray(Id, index),
                group + item.SortText,
                filterText == label ? null : filterText,
                item.Rules.MatchPriority == MatchPriority.Preselect ? true : null,
                Tags: item.Tags.Contains(DeprecatedTag) ? s_deprecated : null,
                CommitCharacters: commitCharacters,
                InsertTextFormat: isSnippet ? Snippets.Format : null,
                LabelDetails: type is null ? null : new LspCompletionItemLabelDetails(Description: type),
                Command: call is { TakesArguments: true } ? CallCompletion.ParameterHints : null
            );
        }
    }

    /// <summary>
    /// The edits besides its name that <paramref name="item"/>, from a namespace that the script does not import, makes:
    /// the <c>using</c>, where Roslyn puts it among the script's, in the version that the list was asked for.
    /// </summary>
    private async Task<LspTextEdit[]> ImportAsync(
        Answer answer,
        CompletionItem item,
        CancellationToken cancellationToken
    )
    {
        CompletionChange change = await answer
            .Service.GetChangeAsync(answer.Document, item, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return
        [
            .. change
                .TextChanges.Where(edit => edit.Span != item.Span)
                .Select(edit => new LspTextEdit(Range(edit.Span), edit.NewText ?? "")),
        ];
    }

    /// <summary>
    /// The text that the client matches <paramref name="item"/> by, whose edit goes over <paramref name="span"/>: Roslyn's
    /// edit goes over the @ of an escaped word, and the client matches what was typed from the edit's start. A keyword
    /// keeps its filter text: committing it would drop the @, so an escaped word doesn't match it.
    /// </summary>
    private string FilterText(CompletionItem item, TextSpan span) =>
        span.Length > 0 && _script.Text[span.Start] == '@' && !item.Tags.Contains(WellKnownTags.Keyword)
            ? "@" + item.FilterText.TrimStart('@')
            : item.FilterText;

    private static bool IsUnsupportedDirective(CompletionItem item) =>
        item.Tags.Contains(WellKnownTags.Keyword) && s_unsupportedDirectives.Contains(item.DisplayText);

    private static string Label(CompletionItem item) =>
        item.DisplayTextPrefix + item.DisplayText + item.DisplayTextSuffix;

    private LspRange Range(TextSpan span) =>
        new(_script.Lines.ToPosition(span.Start), _script.Lines.ToPosition(span.End));

    /// <summary>
    /// The edit, still without its text, of an item that goes over <paramref name="insert"/> inserting and over
    /// <paramref name="replace"/> replacing. Where the two are one, or the client takes no <c>InsertReplaceEdit</c>, it
    /// is a <c>TextEdit</c> that inserts.
    /// </summary>
    private LspCompletionEdit Edit(TextSpan insert, TextSpan replace) =>
        _insertReplace && insert != replace
            ? new LspCompletionEdit("", Insert: Range(insert), Replace: Range(replace))
            : new LspCompletionEdit("", Range: Range(insert));

    /// <summary>Whether <paramref name="offset"/> is in a documentation comment of <paramref name="root"/>.</summary>
    private static bool IsInDocumentation(SyntaxNode root, int offset) =>
        root.FindToken(Math.Max(0, offset - 1), findInsideTrivia: true)
            .Parent?.FirstAncestorOrSelf<DocumentationCommentTriviaSyntax>()
            is not null;

    /// <summary>
    /// The type of the receiver whose member the word at <paramref name="word"/> of <paramref name="document"/> is
    /// (<see cref="SignatureCandidates.ReceiverTypeOf"/>); null without a receiver.
    /// </summary>
    private static async Task<ITypeSymbol?> ReceiverAsync(
        Document document,
        TextSpan word,
        CancellationToken cancellationToken
    )
    {
        if (await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is not { } model)
            return null;
        SyntaxNode root = await model.SyntaxTree.GetRootAsync(cancellationToken).ConfigureAwait(false);
        SyntaxNode? access = SignatureCandidates.TokenBefore(root, word.Start).Parent;
        return SignatureCandidates.ReceiverTypeOf(model, access, cancellationToken);
    }

    /// <summary>
    /// The colon that is the next token after <paramref name="offset"/> in <paramref name="document"/>: where it ends,
    /// and whether a line break or a comment comes before it; null for none.
    /// </summary>
    private async Task<(int End, bool Apart)?> ColonAfterAsync(
        Document document,
        int offset,
        CancellationToken cancellationToken
    )
    {
        if (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root)
            return null;
        // In the trivia after a word, the token found is the word.
        SyntaxToken next = root.FindToken(offset);
        if (next.SpanStart < offset)
            next = next.GetNextToken();
        if (!next.IsKind(SyntaxKind.ColonToken))
            return null;
        SourceText text = _script.Text;
        bool apart =
            text.Lines.IndexOf(offset) != text.Lines.IndexOf(next.SpanStart)
            || !string.IsNullOrWhiteSpace(text.ToString(TextSpan.FromBounds(offset, next.SpanStart)));
        return (next.Span.End, apart);
    }

    /// <summary>
    /// The document that Roslyn completes the script in at <paramref name="offset"/>, which it resolves the items in too.
    /// It is a workaround for https://github.com/dotnet/roslyn/issues/86862, and can be removed once the Roslyn that the
    /// server references fixes that issue: on a script's top level, Roslyn reads a dotted name before a call on the next
    /// line as the return type of a method, as "Console.W" before "Run();" reads as "Console.W Run();", and offers only
    /// types there. After a dot, the next line's first word becomes a part of that type too, as "Console.Out." before
    /// "await Run();" reads as "Console.Out.await Run();". A ";" at the end of the caret's line, which the user would type
    /// next, makes the name the statement it is. A method with parentheses and a body is one that the script declares,
    /// unless its return type breaks after a dot, as nobody writes it. Without the parentheses, its name is the generic
    /// return type of the method below, as "Console.W" before "List&lt;int&gt; Run() { }" reads. The ";" goes in after the
    /// word at the caret: every offset up to it, and so every edit of the list, stays.
    /// </summary>
    private async Task<Document> CompletedDocumentAsync(int offset, CancellationToken cancellationToken)
    {
        Document document = _script.Document;
        if (
            await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root
            || root.FindToken(offset).Parent?.FirstAncestorOrSelf<MethodDeclarationSyntax>()
                is not { Parent: CompilationUnitSyntax, ReturnType: QualifiedNameSyntax name } method
            || !name.Span.IntersectsWith(offset)
        )
            return document;
        TextLineCollection lines = _script.Text.Lines;
        int line = lines.IndexOf(offset);
        SyntaxToken last = name.DescendantTokens().Last(token => lines.IndexOf(token.SpanStart) <= line);
        bool declared =
            (method.Body is not null || method.ExpressionBody is not null)
            && !method.ParameterList.OpenParenToken.IsMissing;
        if (lines.IndexOf(last.GetNextToken().SpanStart) == line || (declared && !last.IsKind(SyntaxKind.DotToken)))
            return document;
        int end = Math.Max(offset, last.Span.End);
        return document.WithText(_script.Text.WithChanges(new TextChange(new TextSpan(end, 0), ";")));
    }

    /// <summary>Roslyn's list, as the client gets it.</summary>
    /// <param name="Service">The service that answered, which resolves the items.</param>
    /// <param name="Document">The document that the list was asked in (<see cref="CompletedDocumentAsync"/>).</param>
    /// <param name="List">Roslyn's list, whose items the client's carry the index of.</param>
    /// <param name="Items">The list that the client gets.</param>
    /// <param name="Imports">
    /// The items sent from namespaces that the script does not import, by their index, each a copy of this list's own.
    /// </param>
    private sealed record Answer(
        CompletionService Service,
        Document Document,
        CompletionList List,
        LspCompletionList Items,
        FrozenDictionary<int, CompletionItem> Imports
    );

    /// <summary>The protocol's snippets, as the client reads them: plain text, with <c>$0</c> where the caret goes.</summary>
    private static class Snippets
    {
        /// <summary>The <c>InsertTextFormat</c> of a snippet.</summary>
        public const int Format = 2;

        /// <summary><paramref name="text"/> as a snippet's text that reads as the same text.</summary>
        public static string Escape(string text) => text.Replace("\\", "\\\\").Replace("$", "\\$").Replace("}", "\\}");
    }

    /// <summary>
    /// Which characters commit the items of a list, as Roslyn's own server decides for clients that always select an
    /// item hard. Nothing commits in a list that only suggests, as where a lambda's parameter may be named, or after
    /// typed punctuation. Before a name is typed, only the items that Roslyn selects hard commit, and typing the name
    /// asks again, for the list whose items commit.
    /// </summary>
    /// <param name="list">The list.</param>
    /// <param name="typed">The text from where the items' word starts up to the caret.</param>
    /// <param name="onlyByKey">Whether nothing in the list commits as it is typed.</param>
    private sealed class CommitRules(CompletionList list, string typed, bool onlyByKey)
    {
        private readonly bool _suggests = onlyByKey || list.SuggestionModeItem is not null || IsPunctuation(typed);
        private readonly bool _typed = typed.Length > 0;

        /// <summary>The characters of each set of an item's rules, worked out once: items share their rules.</summary>
        private readonly Dictionary<ImmutableArray<CharacterSetModificationRule>, string[]> _characters = [];

        /// <summary>Whether the list must be asked for again as the user types: the client asks on each key then.</summary>
        public bool AsksAgain { get; } =
            IsPunctuation(typed)
            || (
                typed.Length == 0
                && list.SuggestionModeItem is null
                && list.ItemsList.Any(item =>
                    item.Rules.SelectionBehavior != CompletionItemSelectionBehavior.HardSelection
                )
            );

        /// <summary>The characters that commit <paramref name="item"/>; null for <see cref="CommitCharacters"/>.</summary>
        public string[]? Of(CompletionItem item)
        {
            if (_suggests || (!_typed && item.Rules.SelectionBehavior != CompletionItemSelectionBehavior.HardSelection))
                return [];
            ImmutableArray<CharacterSetModificationRule> rules = item.Rules.CommitCharacterRules;
            if (rules.IsEmpty)
                return null;
            if (!_characters.TryGetValue(rules, out string[]? characters))
                _characters[rules] = characters = Apply(rules);
            return characters;
        }

        private static string[] Apply(ImmutableArray<CharacterSetModificationRule> rules)
        {
            var characters = new HashSet<char>(CompletionRules.Default.DefaultCommitCharacters);
            foreach (CharacterSetModificationRule rule in rules)
            {
                switch (rule.Kind)
                {
                    case CharacterSetModificationKind.Add:
                        characters.UnionWith(rule.Characters);
                        break;
                    case CharacterSetModificationKind.Remove:
                        characters.ExceptWith(rule.Characters);
                        break;
                    case CharacterSetModificationKind.Replace:
                        characters = [.. rule.Characters];
                        break;
                }
            }
            return [.. characters.Select(c => c.ToString())];
        }

        private static bool IsPunctuation(string typed) => typed.Length > 0 && typed.All(char.IsPunctuation);
    }

    /// <summary>
    /// Where <paramref name="item"/> goes among items that match what was typed as well, and among all of them before
    /// anything is typed, as Rider orders them: the script's variables, locals and parameters first, then named
    /// arguments, then fields, properties, events, constants and enum members, then methods (those of the receiver's
    /// type, then inherited ones, then those that every object has), then extension methods, then the rest, as types and
    /// keywords. Roslyn's sort text orders each group. Types from namespaces that the script does not import come last
    /// (<see cref="ImportGroup"/>).
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="symbols">The symbols that the list's items name; null for none.</param>
    private static char Group(CompletionItem item, CompletionSymbols? symbols)
    {
        foreach (string tag in item.Tags)
        {
            switch (tag)
            {
                // A named argument is the item of a parameter that puts in its name and a colon.
                case WellKnownTags.Parameter when item.DisplayTextSuffix == ":":
                    return NamedArgumentGroup;
                case WellKnownTags.Local or WellKnownTags.Parameter or WellKnownTags.RangeVariable:
                    return VariableGroup;
                case WellKnownTags.Field:
                    return symbols?.IsScriptVariable(item) == true ? VariableGroup : MemberGroup;
                case WellKnownTags.Method or WellKnownTags.ExtensionMethod:
                {
                    MethodOwner? owner = symbols?.OwnerOf(item);
                    owner ??= tag == WellKnownTags.ExtensionMethod ? MethodOwner.Extension : MethodOwner.Own;
                    return owner switch
                    {
                        MethodOwner.Own => OwnMethodGroup,
                        MethodOwner.Inherited => InheritedMethodGroup,
                        MethodOwner.Object => ObjectGroup,
                        _ => ExtensionGroup,
                    };
                }
                case WellKnownTags.Property
                or WellKnownTags.Event
                or WellKnownTags.Constant
                or WellKnownTags.EnumMember:
                    return MemberGroup;
            }
        }
        return OtherGroup;
    }

    /// <summary>The groups of <see cref="Group"/>, in their order.</summary>
    private const char VariableGroup = '0';

    private const char NamedArgumentGroup = '1';
    private const char MemberGroup = '2';
    private const char OwnMethodGroup = '3';
    private const char InheritedMethodGroup = '4';
    private const char ObjectGroup = '5';
    private const char ExtensionGroup = '6';
    private const char OtherGroup = '7';

    /// <summary>The group of a type from a namespace that the script does not import (<see cref="Group"/>).</summary>
    private const char ImportGroup = '8';

    /// <summary>The protocol's <c>CompletionItemKind</c> of Roslyn's first tag that names a kind.</summary>
    private static int Kind(CompletionItem item)
    {
        foreach (string tag in item.Tags)
        {
            int kind = tag switch
            {
                WellKnownTags.Method or WellKnownTags.ExtensionMethod => 2,
                WellKnownTags.Delegate => 3,
                WellKnownTags.Field => 5,
                WellKnownTags.Local or WellKnownTags.Parameter or WellKnownTags.RangeVariable => 6,
                WellKnownTags.Class => 7,
                WellKnownTags.Interface => 8,
                WellKnownTags.Namespace or WellKnownTags.Module => 9,
                WellKnownTags.Property => 10,
                WellKnownTags.Enum => 13,
                WellKnownTags.Keyword or WellKnownTags.Intrinsic => 14,
                WellKnownTags.Snippet => 15,
                WellKnownTags.EnumMember => 20,
                WellKnownTags.Constant => 21,
                WellKnownTags.Structure => 22,
                WellKnownTags.Event => 23,
                WellKnownTags.Operator => 24,
                WellKnownTags.TypeParameter => 25,
                _ => 0,
            };
            if (kind != 0)
                return kind;
        }
        return 1;
    }
}
