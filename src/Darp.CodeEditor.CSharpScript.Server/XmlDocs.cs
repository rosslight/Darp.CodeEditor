using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace Darp.CodeEditor.CSharpScript.Server;

/// <summary>
/// A symbol's XML docs as Markdown: its summary, the description of one of its parameters or type parameters, or all of
/// its sections, as hover shows them. A reference reads as the name it refers to, and it, a keyword, a parameter's name
/// and <c>&lt;c&gt;</c> are code spans; a reference to a web page is a link, <c>&lt;code&gt;</c> is a code block, and
/// paragraphs, examples and list items stay on lines of their own. With <c>&lt;inheritdoc/&gt;</c>, what the docs leave
/// out comes from the member they inherit from, as in hover, its parameters and type parameters by their place, as an
/// override or implementation may rename them; inside a section, it reads as that section of the member.
/// </summary>
internal sealed class XmlDocs
{
    /// <summary>How a <c>cref</c> reads: by its name and its containing types, with its parameters' types.</summary>
    private static readonly SymbolDisplayFormat s_reference = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeParameters,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes
    );

    /// <summary>How many <c>&lt;inheritdoc/&gt;</c> are followed one after another, as a cycle of them would never end.</summary>
    private const int MaxInherited = 8;

    /// <summary>
    /// Where code starts and ends in the text as it is written, so that code next to code becomes one code span
    /// (<see cref="Spans"/>): two spans side by side would read as stray backticks. The docs' own text leaves them out.
    /// </summary>
    private const char CodeStart = '';

    private const char CodeEnd = '';

    /// <summary>Starts each line of a code block in the text as it is written: the line stays as it is.</summary>
    private const char CodeLine = '';

    private readonly ISymbol _symbol;
    private readonly XElement? _docs;
    private readonly XmlDocs? _inherited;
    private readonly SemanticModel _model;
    private readonly int _position;

    private XmlDocs(ISymbol symbol, XElement? docs, XmlDocs? inherited, SemanticModel model, int position)
    {
        _symbol = symbol;
        _docs = docs;
        _inherited = inherited;
        _model = model;
        _position = position;
    }

    /// <summary>
    /// The docs of <paramref name="symbol"/>, with references named as the code at <paramref name="position"/> names
    /// them. A constructor without docs, as one that the compiler declares, has its type's.
    /// </summary>
    public static XmlDocs Of(ISymbol symbol, SemanticModel model, int position, CancellationToken cancellationToken)
    {
        XmlDocs docs = Of(symbol, model, position, MaxInherited, cancellationToken);
        return docs._docs is null && symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor
            ? Of(constructor.ContainingType, model, position, MaxInherited, cancellationToken)
            : docs;
    }

    private static XmlDocs Of(
        ISymbol symbol,
        SemanticModel model,
        int position,
        int inheriting,
        CancellationToken cancellationToken
    )
    {
        string xml =
            symbol.GetDocumentationCommentXml(expandIncludes: true, cancellationToken: cancellationToken) ?? "";
        XElement? docs;
        try
        {
            docs = xml.Length == 0 ? null : XElement.Parse(xml);
        }
        // A comment that is not well-formed says nothing.
        catch (XmlException)
        {
            docs = null;
        }
        XmlDocs? inherited =
            inheriting > 0
            && docs?.Descendants("inheritdoc").FirstOrDefault() is { } inheritdoc
            && InheritedFrom(symbol, inheritdoc, model.Compilation) is { } from
                ? Of(from, model, position, inheriting - 1, cancellationToken)
                : null;
        return new XmlDocs(symbol, docs, inherited, model, position);
    }

    /// <summary>The member that <c>&lt;inheritdoc/&gt;</c> names, or else the one it overrides or implements.</summary>
    private static ISymbol? InheritedFrom(ISymbol symbol, XElement inheritdoc, Compilation compilation)
    {
        if ((string?)inheritdoc.Attribute("cref") is { } cref)
            return DocumentationCommentId.GetFirstSymbolForDeclarationId(cref, compilation);
        ISymbol? overridden = symbol switch
        {
            IMethodSymbol method => method.OverriddenMethod,
            IPropertySymbol property => property.OverriddenProperty,
            INamedTypeSymbol type => type.BaseType,
            _ => null,
        };
        return overridden
            ?? symbol
                .ContainingType?.AllInterfaces.SelectMany(type => type.GetMembers(symbol.Name))
                .FirstOrDefault(member =>
                    SymbolEqualityComparer.Default.Equals(
                        symbol.ContainingType.FindImplementationForInterfaceMember(member),
                        symbol
                    )
                );
    }

    public string? Summary => Section("summary");

    /// <summary>
    /// All the docs, a section each: the summary; the parameters, type parameters and exceptions as lists; what it
    /// returns, its value, the remarks and examples; and what to see also. Null for none.
    /// </summary>
    public string? Documentation
    {
        get
        {
            string[] sections =
            [
                .. new[]
                {
                    Summary,
                    Labelled("Parameters", Items(ParametersOf(_symbol).Select(p => Described(p, Parameter(p.Name))))),
                    Labelled(
                        "Type parameters",
                        Items(TypeParametersOf(_symbol).Select(t => Described(t, TypeParameter(t.Name))))
                    ),
                    Labelled("Returns", Section("returns")),
                    Labelled("Value", Section("value")),
                    Labelled("Exceptions", Exceptions),
                    Labelled("Remarks", Section("remarks")),
                    Labelled("Example", Section("example")),
                    Labelled("See also", SeeAlso),
                }.OfType<string>(),
            ];
            return sections.Length == 0 ? null : string.Join("\n\n", sections);
        }
    }

    public string? Parameter(string name) =>
        Text(Named("param", name))
        ?? (Fallback is { } inherited ? inherited.Parameter(InheritedName(name, inherited, ParametersOf)) : null);

    public string? TypeParameter(string name) =>
        Text(Named("typeparam", name))
        ?? (
            Fallback is { } inherited ? inherited.TypeParameter(InheritedName(name, inherited, TypeParametersOf)) : null
        );

    /// <summary>
    /// The docs that what these leave out comes from: those of the inherited member, with an
    /// <c>&lt;inheritdoc/&gt;</c> of their own, not one inside a section.
    /// </summary>
    private XmlDocs? Fallback => _docs?.Element("inheritdoc") is null ? null : _inherited;

    /// <summary>The exceptions that the docs name, each with when it is thrown.</summary>
    private string? Exceptions =>
        Items(
            (_docs?.Elements("exception") ?? []).Select(exception =>
                Lines(Reference(exception)) is { } name ? Item(name, Text(exception)) : null
            )
        ) ?? Fallback?.Exceptions;

    /// <summary>What the docs' <c>&lt;seealso&gt;</c> name, one after another.</summary>
    private string? SeeAlso =>
        (_docs?.Elements("seealso") ?? []).Select(reference => Text([reference])).OfType<string>().ToList()
            is { Count: > 0 } all
            ? string.Join(", ", all)
            : Fallback?.SeeAlso;

    /// <summary>The text of the docs' sections named <paramref name="tag"/>, a paragraph each; null for none.</summary>
    private string? Section(string tag) =>
        (_docs?.Elements(tag) ?? []).Select(Text).OfType<string>().ToList() is { Count: > 0 } sections
            ? string.Join("\n\n", sections)
            : Fallback?.Section(tag);

    /// <summary>
    /// The inherited member's docs, and their section in the place of <paramref name="section"/>, one of these docs'
    /// sections; null for none.
    /// </summary>
    private (XmlDocs Docs, XElement Section)? Counterpart(XElement section)
    {
        if (_inherited is not { } inherited)
            return null;
        string tag = section.Name.LocalName;
        XElement? counterpart = (string?)section.Attribute("name") is { } name
            ? inherited.Named(tag, InheritedName(name, inherited, tag == "typeparam" ? TypeParametersOf : ParametersOf))
            : inherited._docs?.Element(tag);
        return counterpart is null ? null : (inherited, counterpart);
    }

    /// <summary>The name that <paramref name="inherited"/> gives the parameter in the place of <paramref name="name"/>.</summary>
    private string InheritedName(string name, XmlDocs inherited, Func<ISymbol, IReadOnlyList<ISymbol>> parametersOf)
    {
        IReadOnlyList<ISymbol> own = parametersOf(_symbol);
        IReadOnlyList<ISymbol> theirs = parametersOf(inherited._symbol);
        for (int place = 0; place < Math.Min(own.Count, theirs.Count); place++)
        {
            if (own[place].Name == name)
                return theirs[place].Name;
        }
        return name;
    }

    private static IReadOnlyList<ISymbol> ParametersOf(ISymbol symbol) =>
        symbol switch
        {
            IMethodSymbol method => method.Parameters,
            IPropertySymbol property => property.Parameters,
            _ => [],
        };

    private static IReadOnlyList<ISymbol> TypeParametersOf(ISymbol symbol) =>
        symbol switch
        {
            IMethodSymbol method => method.TypeParameters,
            INamedTypeSymbol type => type.TypeParameters,
            _ => [],
        };

    private XElement? Named(string tag, string name) =>
        _docs?.Elements(tag).FirstOrDefault(element => (string?)element.Attribute("name") == name);

    /// <summary>The list item of a parameter with its <paramref name="description"/>; null for none.</summary>
    private static string? Described(ISymbol parameter, string? description) =>
        description is null ? null : Item(Markdown.Code(parameter.Name), description);

    /// <summary>A list item: <paramref name="head"/>, then <paramref name="text"/>, its lines indented to stay in it.</summary>
    private static string Item(string head, string? text) =>
        "- " + (text is null ? head : Joined(head, " — ", text)).Replace("\n", "\n  ", StringComparison.Ordinal);

    /// <summary>The <paramref name="items"/> there are, as a list; null for none.</summary>
    private static string? Items(IEnumerable<string?> items) =>
        items.OfType<string>().ToList() is { Count: > 0 } list ? string.Join('\n', list) : null;

    /// <summary><paramref name="text"/> after its label in bold; null for no text.</summary>
    private static string? Labelled(string label, string? text) =>
        text is null ? null : Joined($"**{label}:**", " ", text);

    /// <summary>
    /// <paramref name="text"/> after <paramref name="head"/>, on the same line unless it starts with a list or a code
    /// block, which start on lines of their own.
    /// </summary>
    private static string Joined(string head, string separator, string text) =>
        text.StartsWith("- ", StringComparison.Ordinal) || text.StartsWith("```", StringComparison.Ordinal)
            ? $"{head}\n\n{text}"
            : head + separator + text;

    /// <summary>The text of <paramref name="element"/>; null for none.</summary>
    private string? Text(XElement? element) => element is null ? null : Text(element.Nodes());

    /// <summary>The text of <paramref name="nodes"/>; null for none.</summary>
    private string? Text(IEnumerable<XNode> nodes)
    {
        var text = new StringBuilder();
        Append(text, nodes);
        return Lines(text.ToString());
    }

    /// <summary>
    /// <paramref name="text"/> as it is written as Markdown: lines without the spaces at their ends, but for the lines
    /// of code blocks, and paragraphs one blank line apart. Null for none.
    /// </summary>
    private static string? Lines(string? text)
    {
        if (text is null)
            return null;
        var lines = new List<string>();
        foreach (string written in Spans(text).Split('\n'))
        {
            if (written.StartsWith(CodeLine))
            {
                lines.Add(written[1..]);
                continue;
            }
            string line = written.Trim();
            if (line.Length > 0 || (lines.Count > 0 && lines[^1].Length > 0))
                lines.Add(line);
        }
        string joined = string.Join('\n', lines).TrimEnd();
        return joined.Length == 0 ? null : joined;
    }

    private void Append(StringBuilder text, IEnumerable<XNode> nodes)
    {
        foreach (XNode node in nodes)
        {
            switch (node)
            {
                case XText plain:
                    foreach (char c in plain.Value)
                    {
                        // Whitespace, line breaks included, reads as one space.
                        if (c is CodeStart or CodeEnd or CodeLine)
                            continue;
                        if (!char.IsWhiteSpace(c))
                            Markdown.AppendEscaped(text, c);
                        else if (text.Length > 0 && text[^1] is not (' ' or '\n'))
                            text.Append(' ');
                    }
                    break;
                case XElement { Name.LocalName: "c" } code when OneLine(code.Value) is { Length: > 0 } inline:
                    text.Append(Code(inline));
                    break;
                case XElement { Name.LocalName: "code" } code:
                    text.Append("\n\n").Append(CodeBlock(code.Value)).Append("\n\n");
                    break;
                case XElement { Name.LocalName: "example" } example:
                    int before = text.Length;
                    text.Append("\n\n**Example:** ");
                    int start = text.Length;
                    Append(text, example.Nodes());
                    // An example without text leaves no label behind.
                    if (Enumerable.Range(start, text.Length - start).All(i => char.IsWhiteSpace(text[i])))
                        text.Length = before;
                    else
                        text.Append("\n\n");
                    break;
                case XElement { Name.LocalName: "inheritdoc" } inheritdoc
                    when inheritdoc.Ancestors().FirstOrDefault(section => section.Parent == _docs) is { } section
                        && Counterpart(section) is var (inherited, counterpart):
                    inherited.Append(text, counterpart.Nodes());
                    break;
                case XElement { Name.LocalName: "para" or "list" } block:
                    text.Append("\n\n");
                    Append(text, block.Nodes());
                    text.Append("\n\n");
                    break;
                case XElement { Name.LocalName: "item" } item:
                    text.Append("\n• ");
                    Append(text, item.Nodes());
                    break;
                case XElement { Name.LocalName: "br" }:
                    text.Append('\n');
                    break;
                case XElement { Name.LocalName: "paramref" or "typeparamref" } reference
                    when (string?)reference.Attribute("name") is { Length: > 0 } name:
                    text.Append(Code(name));
                    break;
                case XElement { Name.LocalName: "see" or "seealso" } reference
                    when WebPage((string?)reference.Attribute("href")) is { } page:
                    text.Append('[');
                    int label = text.Length;
                    Append(text, reference.Nodes());
                    if (text.Length == label)
                        text.Append(Markdown.Escape(Plain((string?)reference.Attribute("href") ?? "")));
                    text.Append("](").Append(page).Append(')');
                    break;
                case XElement { Name.LocalName: "see" or "seealso" } reference when !reference.Nodes().Any():
                    text.Append(Reference(reference));
                    break;
                case XElement other:
                    Append(text, other.Nodes());
                    break;
            }
        }
    }

    /// <summary>
    /// What a reference without text of its own reads as: its keyword or its symbol as code, or its link as text.
    /// </summary>
    private string? Reference(XElement see)
    {
        if ((string?)see.Attribute("langword") is { Length: > 0 } keyword)
            return Code(keyword);
        if ((string?)see.Attribute("cref") is not { Length: > 0 } cref)
            return (string?)see.Attribute("href") is { } link ? Markdown.Escape(Plain(link)) : null;
        return Code(
            DocumentationCommentId.GetFirstSymbolForDeclarationId(cref, _model.Compilation) is { } symbol
                ? symbol.ToMinimalDisplayString(_model, _position, s_reference)
                // As written, without the kind before the colon.
                : cref[(cref.IndexOf(':') + 1)..]
        );
    }

    /// <summary>
    /// <paramref name="href"/> as the target of a Markdown link when it is a web page, which the editor opens; null for
    /// anything else.
    /// </summary>
    private static string? WebPage(string? href) =>
        Uri.TryCreate(href is null ? null : Plain(href).Trim(), UriKind.Absolute, out Uri? uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            // Parentheses would end the link early.
            ? uri
                .AbsoluteUri.Replace("(", "%28", StringComparison.Ordinal)
                .Replace(")", "%29", StringComparison.Ordinal)
            : null;

    /// <summary>
    /// <paramref name="code"/> as a fenced code block, without the blank lines at its ends and the indentation that all
    /// its lines share, as a doc comment indents it; nothing for no code.
    /// </summary>
    private static string CodeBlock(string code)
    {
        string[] lines = Plain(code).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int first = Array.FindIndex(lines, line => !string.IsNullOrWhiteSpace(line));
        if (first < 0)
            return "";
        int last = Array.FindLastIndex(lines, line => !string.IsNullOrWhiteSpace(line));
        int indent = lines[first..(last + 1)]
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Min(line => line.Length - line.TrimStart().Length);
        // Fenced by more backticks than any run of them inside.
        int longest = 0;
        int run = 0;
        foreach (char c in code)
        {
            run = c == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        string fence = new('`', Math.Max(3, longest + 1));
        var block = new StringBuilder().Append(CodeLine).Append(fence).Append("csharp");
        foreach (string line in lines[first..(last + 1)])
            block.Append('\n').Append(CodeLine).Append(line.Length > indent ? line[indent..].TrimEnd() : "");
        return block.Append('\n').Append(CodeLine).Append(fence).ToString();
    }

    /// <summary><paramref name="code"/> marked as code in the text as it is written; nothing for no code.</summary>
    private static string Code(string code) =>
        Plain(code) is { Length: > 0 } plain ? $"{CodeStart}{plain}{CodeEnd}" : "";

    /// <summary><paramref name="text"/> of the docs without the characters that mark code.</summary>
    private static string Plain(string text) =>
        text.Replace(CodeStart.ToString(), "", StringComparison.Ordinal)
            .Replace(CodeEnd.ToString(), "", StringComparison.Ordinal)
            .Replace(CodeLine.ToString(), "", StringComparison.Ordinal);

    /// <summary><paramref name="text"/> with its marked code as Markdown code spans, code next to code as one.</summary>
    private static string Spans(string text)
    {
        text = text.Replace($"{CodeEnd}{CodeStart}", "");
        var markdown = new StringBuilder(text.Length);
        int at = 0;
        while (text.IndexOf(CodeStart, at) is var start and >= 0)
        {
            int end = text.IndexOf(CodeEnd, start);
            markdown.Append(text, at, start - at).Append(Markdown.Code(text[(start + 1)..end]));
            at = end + 1;
        }
        return markdown.Append(text, at, text.Length - at).ToString();
    }

    /// <summary><paramref name="text"/> with each run of whitespace, line breaks included, as one space.</summary>
    private static string OneLine(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
