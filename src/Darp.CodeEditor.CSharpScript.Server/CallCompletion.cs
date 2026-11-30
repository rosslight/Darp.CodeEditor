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
/// generic method whose arguments can't give its type arguments goes in with angle brackets before its parentheses, and
/// the caret between them first (<see cref="Call"/>). A call goes in where one fits, the same place for all items of a
/// list (<see cref="Fits"/>), and only as the item inserts and replaces the same text: inside a word, the rest of the
/// word would follow the parentheses.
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

    /// <summary>
    /// The characters that commit a call that names its type arguments: only "<", which the client then types once.
    /// "(" would go in between the angle brackets.
    /// </summary>
    public static readonly string[] TypeArgumentCommitCharacters = ["<"];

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

    /// <summary>
    /// The call of the methods among the overloads that a method's item names, as it goes in; null when they are no
    /// methods. A generic method's item, <c>Pick&lt;&gt;</c>, names its type arguments when none of its overloads
    /// infers them; the other item never does.
    /// </summary>
    /// <param name="overloads">The symbols that the item names.</param>
    /// <param name="generic">Whether the item is a generic method's.</param>
    public static Call? Of(IEnumerable<ISymbol> overloads, bool generic)
    {
        bool found = false;
        bool takesArguments = false;
        bool namesTypeArguments = generic;
        foreach (ISymbol symbol in overloads)
        {
            if (symbol is not IMethodSymbol method)
                continue;
            found = true;
            takesArguments |= method.Parameters.Length > 0;
            if (namesTypeArguments && InfersTypeArguments(method))
                namesTypeArguments = false;
        }
        return found ? new Call(takesArguments, namesTypeArguments) : null;
    }

    /// <summary>
    /// Whether C# can infer <paramref name="method"/>'s type arguments from its arguments: it infers them from
    /// parameters alone, so each type parameter must be in a parameter's type, of an extension method also in its
    /// receiver's.
    /// </summary>
    private static bool InfersTypeArguments(IMethodSymbol method)
    {
        IMethodSymbol form = method.ReducedFrom ?? method;
        foreach (ITypeParameterSymbol type in form.TypeParameters)
        {
            if (!form.Parameters.Any(parameter => Names(parameter.Type, type)))
                return false;
        }
        return true;
    }

    /// <summary>Whether <paramref name="type"/> is <paramref name="parameter"/> or is made of it.</summary>
    private static bool Names(ITypeSymbol type, ITypeParameterSymbol parameter) =>
        type switch
        {
            ITypeParameterSymbol other => SymbolEqualityComparer.Default.Equals(other, parameter),
            IArrayTypeSymbol array => Names(array.ElementType, parameter),
            IPointerTypeSymbol pointer => Names(pointer.PointedAtType, parameter),
            INamedTypeSymbol named => named.TypeArguments.Any(argument => Names(argument, parameter))
                || (named.ContainingType is { } outer && Names(outer, parameter)),
            _ => false,
        };

    private static bool IsNameOf(SyntaxNode node) =>
        node is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } };
}

/// <summary>How a method's call goes in.</summary>
/// <param name="TakesArguments">
/// Whether one of its overloads takes an argument: the caret goes between its parentheses, and its parameter hints
/// open. Otherwise it goes after them.
/// </param>
/// <param name="NamesTypeArguments">
/// Whether it names its type arguments, which its arguments can't give: angle brackets go before its parentheses, and
/// the caret between them first, from where Tab goes on.
/// </param>
internal readonly record struct Call(bool TakesArguments, bool NamesTypeArguments);
