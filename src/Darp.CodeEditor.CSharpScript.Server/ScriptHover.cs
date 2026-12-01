using System.Text;
using Darp.CodeEditor.Lsp;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.QuickInfo;

namespace Darp.CodeEditor.CSharpScript.Server;

/// <summary>
/// Hover from Roslyn's quick info: the symbol as code, then its documentation in Markdown. The documentation comes from
/// the symbol's XML docs, all of their sections, as Roslyn's quick info leaves out examples, what to see also and the
/// parameters of a member; where the symbol has none, as a local, it is Roslyn's.
/// </summary>
internal static class ScriptHover
{
    /// <summary>The sections of Roslyn's quick info that tell what the symbol's XML docs say.</summary>
    private static readonly HashSet<string> s_documentation =
    [
        QuickInfoSectionKinds.DocumentationComments,
        QuickInfoSectionKinds.RemarksDocumentationComments,
        QuickInfoSectionKinds.ReturnsDocumentationComments,
        QuickInfoSectionKinds.ValueDocumentationComments,
        QuickInfoSectionKinds.Exception,
    ];

    /// <summary>The hover at <paramref name="position"/>; null where there is nothing to say.</summary>
    public static async Task<LspHover?> GetAsync(
        ScriptSnapshot script,
        LspPosition position,
        CancellationToken cancellationToken
    )
    {
        if (QuickInfoService.GetService(script.Document) is not { } service)
            return null;
        int offset = script.Lines.ToOffset(position);
        QuickInfoItem? info = await service
            .GetQuickInfoAsync(script.Document, offset, cancellationToken)
            .ConfigureAwait(false);
        if (info is null || info.Sections.IsEmpty)
            return null;
        // Of the token that the quick info is about.
        string? documentation = await DocumentationAsync(script.Document, info.Span.Start, cancellationToken)
            .ConfigureAwait(false);
        var markdown = new StringBuilder();
        foreach (QuickInfoSection section in info.Sections)
        {
            if (documentation is not null && s_documentation.Contains(section.Kind))
                continue;
            if (markdown.Length > 0)
                markdown.Append("\n\n");
            if (section.Kind != QuickInfoSectionKinds.Description)
            {
                markdown.Append(Markdown.Of(section.TaggedParts));
                continue;
            }
            markdown.Append("```csharp\n").Append(section.Text).Append("\n```");
            if (documentation is not null)
                markdown.Append("\n\n").Append(documentation);
        }
        return new LspHover(
            new LspMarkupContent("markdown", markdown.ToString()),
            new LspRange(script.Lines.ToPosition(info.Span.Start), script.Lines.ToPosition(info.Span.End))
        );
    }

    /// <summary>
    /// What the XML docs say of the symbol at <paramref name="offset"/>: of a parameter or type parameter, what its
    /// member's docs say of it. Null for no docs.
    /// </summary>
    private static async Task<string?> DocumentationAsync(
        Document document,
        int offset,
        CancellationToken cancellationToken
    )
    {
        if (
            await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is not { } model
            || await SymbolFinder
                .FindSymbolAtPositionAsync(model, offset, document.Project.Solution.Workspace, cancellationToken)
                .ConfigureAwait(false)
                is not { } symbol
        )
            return null;
        return symbol switch
        {
            IParameterSymbol { ContainingSymbol: { } member } parameter => XmlDocs
                .Of(member.OriginalDefinition, model, offset, cancellationToken)
                .Parameter(parameter.Name),
            ITypeParameterSymbol { ContainingSymbol: { } member } typeParameter => XmlDocs
                .Of(member.OriginalDefinition, model, offset, cancellationToken)
                .TypeParameter(typeParameter.Name),
            // Quick info shows an attribute as its type, where the symbol is the constructor that it calls.
            IMethodSymbol { MethodKind: MethodKind.Constructor, ContainingType: { } type }
                when IsAttributeName(model, offset, cancellationToken) => XmlDocs
                .Of(type.OriginalDefinition, model, offset, cancellationToken)
                .Documentation,
            _ => XmlDocs.Of(symbol.OriginalDefinition, model, offset, cancellationToken).Documentation,
        };
    }

    private static bool IsAttributeName(SemanticModel model, int offset, CancellationToken cancellationToken) =>
        model.SyntaxTree.GetRoot(cancellationToken).FindToken(offset).Parent?.FirstAncestorOrSelf<AttributeSyntax>()
            is { } attribute
        && attribute.Name.Span.Contains(offset);
}
