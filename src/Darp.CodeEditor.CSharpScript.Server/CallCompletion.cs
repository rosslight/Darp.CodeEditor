using Darp.CodeEditor.Lsp;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Tags;
using Microsoft.CodeAnalysis.Text;

namespace Darp.CodeEditor.CSharpScript.Server;

/// <summary>
/// Methods' items as calls, as Rider completes them: a method goes in with its parentheses, the caret between them, and
/// its parameter hints open; one whose overloads take no arguments goes in as a whole call, with the caret after it. A
/// call goes in where one fits, the same place for all items of a list (<see cref="Fits"/>), and only as the item
/// inserts and replaces the same text: inside a word, the rest of the word would follow the parentheses.
/// </summary>
internal static class CallCompletion
{
    /// <summary>The command of a call whose arguments come next: VS Code's, which opens signature help.</summary>
    public static readonly LspCommand ParameterHints = new(
        "Trigger Parameter Hints",
        "editor.action.triggerParameterHints"
    );

    /// <summary>
    /// The characters that commit a call as they are typed: only "(", which the client then types once, as the item put
    /// it in. Others, such as "." or ";", would go in between the parentheses.
    /// </summary>
    public static readonly string[] CommitCharacters = ["("];

    /// <summary>Whether <paramref name="item"/> is a method's, an extension method's too.</summary>
    public static bool IsMethod(CompletionItem item) =>
        item.Tags.Contains(WellKnownTags.Method) || item.Tags.Contains(WellKnownTags.ExtensionMethod);

    /// <summary>
    /// Whether a call fits where the list's items go: not before arguments that follow already, as when a call's name is
    /// typed anew, and not where a method is named rather than called: in <c>nameof</c>, in a documentation comment, and
    /// as the event handler that <c>+=</c> subscribes and <c>-=</c> unsubscribes. Other places that take a method,
    /// such as an argument of a delegate's type, get the call too: telling them apart would take the type they expect.
    /// </summary>
    /// <param name="root">The script's syntax.</param>
    /// <param name="word">The word that the items go over.</param>
    /// <param name="inDocumentation">Whether the word is in a documentation comment.</param>
    public static bool Fits(SyntaxNode root, TextSpan word, bool inDocumentation)
    {
        if (inDocumentation)
            return false;
        // In the trivia after the word, the token found is the word.
        SyntaxToken next = root.FindToken(word.End);
        if (next.SpanStart < word.End)
            next = next.GetNextToken();
        if (next.IsKind(SyntaxKind.OpenParenToken))
            return false;
        SyntaxToken before = SignatureCandidates.TokenBefore(root, word.Start);
        return !IsSubscribed(before) && before.Parent?.AncestorsAndSelf().Any(IsNameOf) != true;
    }

    /// <summary>
    /// Whether the word after <paramref name="before"/> is the right operand of <c>+=</c> or <c>-=</c>, alone or as
    /// the name of a member access, as <c>OnChanged</c> in <c>Changed += Handlers.OnChanged</c>.
    /// </summary>
    private static bool IsSubscribed(SyntaxToken before) =>
        before.Kind() is SyntaxKind.PlusEqualsToken or SyntaxKind.MinusEqualsToken
        || (
            before.Parent is MemberAccessExpressionSyntax access
            && access.Parent is AssignmentExpressionSyntax assignment
            && assignment.Right == access
            && assignment.Kind() is SyntaxKind.AddAssignmentExpression or SyntaxKind.SubtractAssignmentExpression
        );

    private static bool IsNameOf(SyntaxNode node) =>
        node is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } };
}
