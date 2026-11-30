using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Darp.CodeEditor.CSharpScript.Server;

/// <summary>
/// The symbols that the items of a completion list name: for their order; for the types that their rows show, as Rider
/// shows them, a variable's, field's or property's type, and a method's return type; and for whether a method's call
/// takes arguments (<see cref="CallCompletion"/>). Roslyn's items don't say which symbol they are, so an item's symbols
/// are those of its name among what its word can name: the members of an object initializer's type in the place of a
/// member's name; after a dot, the members that the receiver reaches, a type its static ones and a value its instance
/// and extension ones; and what is in scope otherwise. A generic method's item, <c>Pick&lt;&gt;</c>, names the generic
/// methods of its name and the other item the rest. Of a method's overloads, the first names the type.
/// </summary>
internal sealed class CompletionSymbols
{
    /// <summary>Names without namespaces, special types as keywords, and nullable references with their <c>?</c>.</summary>
    private static readonly SymbolDisplayFormat s_format =
        SymbolDisplayFormat.MinimallyQualifiedFormat.AddMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
        );

    private readonly Dictionary<string, List<ISymbol>> _byName = [];

    /// <summary>The type whose own methods come first; null for none.</summary>
    private readonly ITypeSymbol? _receiver;

    /// <param name="symbols">What the word can name.</param>
    /// <param name="receiver">
    /// The type whose members the word names: the receiver's after a dot, the base type after <c>base.</c>, the
    /// initialized type in an initializer, and the enclosing type otherwise.
    /// </param>
    private CompletionSymbols(IEnumerable<ISymbol> symbols, ITypeSymbol? receiver)
    {
        _receiver = receiver?.OriginalDefinition;
        foreach (ISymbol symbol in symbols)
        {
            if (!_byName.TryGetValue(symbol.Name, out List<ISymbol>? named))
                _byName[symbol.Name] = named = [];
            named.Add(symbol);
        }
    }

    /// <summary>What the word that starts at <paramref name="position"/> can name.</summary>
    public static CompletionSymbols At(SemanticModel model, int position, CancellationToken cancellationToken)
    {
        SyntaxToken before = SignatureCandidates.TokenBefore(model.SyntaxTree.GetRoot(cancellationToken), position);
        INamedTypeSymbol? enclosing = model.GetEnclosingSymbol(position, cancellationToken) switch
        {
            INamedTypeSymbol type => type,
            { } symbol => symbol.ContainingType,
            null => null,
        };
        // An entry of an initializer, after its "{" or a ",".
        if (
            before.Kind() is SyntaxKind.OpenBraceToken or SyntaxKind.CommaToken
            && before.Parent is InitializerExpressionSyntax initializer
            && Entries(model, initializer, position, cancellationToken) is ({ } entries, var initialized)
        )
        {
            return new(entries, initialized ?? enclosing);
        }
        // Through "base", its protected members are reachable too, and its static ones are not.
        if (before.Parent is MemberAccessExpressionSyntax { Expression: BaseExpressionSyntax })
            return new(model.LookupBaseMembers(position).Where(symbol => !symbol.IsStatic), enclosing?.BaseType);
        if (SignatureCandidates.ReceiverOf(before.Parent) is { } receiver)
        {
            ITypeSymbol? type = SignatureCandidates.ReceiverTypeOf(model, before.Parent, cancellationToken);
            return new(
                type is null
                    ? []
                    : SignatureCandidates.OfReceiver(
                        model,
                        receiver,
                        model.LookupSymbols(position, type, includeReducedExtensionMethods: true),
                        cancellationToken
                    ),
                type
            );
        }
        return new(model.LookupSymbols(position), enclosing);
    }

    /// <summary>
    /// What an entry of <paramref name="initializer"/> names: the members of an object initializer's type, or of a
    /// <c>with</c> expression's, also of one that Roslyn parses as a collection initializer until its first <c>=</c>, as
    /// <c>new C { Na</c>, for a type that is no collection; and for a collection's entries, values in scope and then its
    /// members. Null for any other initializer. The type is the initialized one for an object's entries, and null for a
    /// collection's, which are values in scope.
    /// </summary>
    private static (IEnumerable<ISymbol> Entries, ITypeSymbol? Type)? Entries(
        SemanticModel model,
        InitializerExpressionSyntax initializer,
        int position,
        CancellationToken cancellationToken
    )
    {
        bool isObject =
            initializer.Kind() is SyntaxKind.ObjectInitializerExpression or SyntaxKind.WithInitializerExpression;
        if (!isObject && !initializer.IsKind(SyntaxKind.CollectionInitializerExpression))
            return null;
        ITypeSymbol? type = initializer.Parent is WithExpressionSyntax with
            ? model.GetTypeInfo(with.Expression, cancellationToken).Type
            : SignatureCandidates.InitializedType(model, initializer, cancellationToken);
        IEnumerable<ISymbol> members = type is null
            ? []
            : model.LookupSymbols(position, type).Where(symbol => !symbol.IsStatic);
        return isObject || (type is not null && !IsCollection(type))
            ? (members, type)
            : (model.LookupSymbols(position).Concat(members), null);
    }

    private static bool IsCollection(ITypeSymbol type) =>
        type.SpecialType == SpecialType.System_Collections_IEnumerable
        || type.AllInterfaces.Any(@interface => @interface.SpecialType == SpecialType.System_Collections_IEnumerable);

    /// <summary><paramref name="type"/> as a row shows it.</summary>
    public static string Display(ITypeSymbol type) => type.ToDisplayString(s_format);

    /// <summary>The type that the row of <paramref name="item"/>, a variable or a member, shows; null for none.</summary>
    public string? TypeOf(CompletionItem item) =>
        Of(item).Select(TypeOf).FirstOrDefault(type => type is not null) is { } type ? Display(type) : null;

    /// <summary>
    /// Whether <paramref name="item"/> is a script's variable: Roslyn makes those of a script's top level fields of its
    /// class.
    /// </summary>
    public bool IsScriptVariable(CompletionItem item) =>
        Of(item).Any(symbol => symbol is IFieldSymbol { ContainingType.IsScriptClass: true });

    /// <summary>
    /// The call of the methods that <paramref name="item"/> names (<see cref="CallCompletion.Of"/>): a reduced
    /// extension method's receiver is no argument. Null when it names no method.
    /// </summary>
    public Call? CallOf(CompletionItem item) => CallCompletion.Of(Of(item), item.DisplayTextSuffix == "<>");

    /// <summary>
    /// Whose method <paramref name="item"/> names: the receiver's own, also an override, an inherited one, one that every
    /// object has, also as a base type's override, or an extension method. Of several methods of its name, the first of
    /// these; null for an item of no known method.
    /// </summary>
    public MethodOwner? OwnerOf(CompletionItem item)
    {
        MethodOwner? owner = null;
        foreach (ISymbol symbol in Of(item))
        {
            if (symbol is IMethodSymbol method && OwnerOf(method) is var next && (owner is null || next < owner))
                owner = next;
        }
        return owner;
    }

    private MethodOwner OwnerOf(IMethodSymbol method)
    {
        // A static class's extension methods are its own where it is the receiver, as in "Enumerable.".
        if (SymbolEqualityComparer.Default.Equals(method.ContainingType?.OriginalDefinition, _receiver))
            return MethodOwner.Own;
        // Classic extension methods, and the members of C# 14's extension blocks.
        if (
            method.ReducedFrom is not null
            || method.IsExtensionMethod
            || method.ContainingType is { IsExtension: true }
        )
            return MethodOwner.Extension;
        return IsObjects(method) ? MethodOwner.Object : MethodOwner.Inherited;
    }

    /// <summary>The symbols of <paramref name="item"/>'s name, its generic methods for a generic method's item.</summary>
    private IReadOnlyList<ISymbol> Of(CompletionItem item)
    {
        // An item of a name that is a keyword escapes it, as "@class".
        if (!_byName.TryGetValue(item.DisplayText.TrimStart('@'), out List<ISymbol>? named))
            return [];
        bool generic = item.DisplayTextSuffix == "<>";
        List<ISymbol> matching = named.FindAll(symbol => IsGeneric(symbol) == generic);
        return matching.Count > 0 ? matching : named;
    }

    /// <summary>
    /// Whether <paramref name="symbol"/> is a generic method, also as an extension method whose type arguments come
    /// from its receiver, as Roslyn's items name them.
    /// </summary>
    private static bool IsGeneric(ISymbol symbol) =>
        symbol is IMethodSymbol method && (method.ReducedFrom ?? method).Arity > 0;

    private static bool IsObjects(IMethodSymbol method)
    {
        IMethodSymbol overridden = method;
        while (overridden.OverriddenMethod is { } next)
            overridden = next;
        return overridden.ContainingType?.SpecialType == SpecialType.System_Object;
    }

    private static ITypeSymbol? TypeOf(ISymbol symbol) =>
        symbol switch
        {
            ILocalSymbol local => local.Type,
            IParameterSymbol parameter => parameter.Type,
            IFieldSymbol field => field.Type,
            IPropertySymbol property => property.Type,
            IEventSymbol @event => @event.Type,
            IMethodSymbol method => method.ReturnType,
            // A range variable's type is not public.
            _ => null,
        };
}

/// <summary>
/// Whose method an item of a completion list names, in the order of the list
/// (<see cref="CompletionSymbols.OwnerOf(CompletionItem)"/>).
/// </summary>
internal enum MethodOwner
{
    /// <summary>The receiver's type, also as an override.</summary>
    Own,

    /// <summary>A base type of the receiver's, or another type that it reaches.</summary>
    Inherited,

    /// <summary><see cref="object"/>, also as a base type's override.</summary>
    Object,

    /// <summary>An extension method.</summary>
    Extension,
}
