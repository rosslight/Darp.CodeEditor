using System.Collections.Immutable;
using Darp.CodeEditor.Lsp;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Darp.CodeEditor.CSharpScript.Server;

/// <summary>
/// A script's errors and warnings, as the compiler and its analyzers report them, its directives that scripts can't
/// use, and what is wrong with its environment, at its start.
/// </summary>
internal static class ScriptDiagnostics
{
    public const int Error = 1;
    private const int Warning = 2;
    private const int Information = 3;
    private const int Hint = 4;

    /// <summary>What every diagnostic of the server names as its source.</summary>
    private const string Source = "csharp";

    /// <summary>The diagnostics of <paramref name="script"/>.</summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static async Task<IReadOnlyList<LspDiagnostic>> GetAsync(
        ScriptSnapshot script,
        CancellationToken cancellationToken
    ) => (await AnalyzeAsync(script, cancellationToken).ConfigureAwait(false)).Diagnostics;

    /// <summary>
    /// The diagnostics of <paramref name="script"/>, and the errors among the compiler's and analyzers' that are
    /// suppressed, such as a warning that the arguments or configs make an error and that a suppressor suppressed.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static async Task<(
        IReadOnlyList<LspDiagnostic> Diagnostics,
        IReadOnlyList<Diagnostic> SuppressedErrors
    )> AnalyzeAsync(ScriptSnapshot script, CancellationToken cancellationToken)
    {
        var diagnostics = new List<LspDiagnostic>();
        var suppressedErrors = new List<Diagnostic>();
        foreach (string environmentError in script.EnvironmentErrors)
            diagnostics.Add(new LspDiagnostic(ToRange(script, default), environmentError, Error, Source: Source));
        diagnostics.AddRange(script.ArgumentDiagnostics.Select(diagnostic => ToLsp(script, diagnostic)));
        var rejected = new List<TextSpan>();
        if (await script.Document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is { } root)
        {
            foreach (DirectiveTriviaSyntax directive in UnsupportedDirectives(root))
            {
                string message = $"The #{directive.DirectiveNameToken.Text} directive is not available in scripts.";
                diagnostics.Add(new LspDiagnostic(ToRange(script, directive.Span), message, Error, Source: Source));
                rejected.Add(directive.Span);
            }
        }
        if (
            await script.Document.Project.GetCompilationAsync(cancellationToken).ConfigureAwait(false) is
            { } compilation
        )
        {
            foreach (
                Diagnostic diagnostic in await GetCompilationDiagnosticsAsync(script, compilation, cancellationToken)
                    .ConfigureAwait(false)
            )
            {
                if (diagnostic.IsSuppressed)
                {
                    if (diagnostic.Severity == DiagnosticSeverity.Error)
                        suppressedErrors.Add(diagnostic);
                    continue;
                }
                // The compiler's information and hidden diagnostics, such as an unnecessary using, stay out; an
                // analyzer's are information and hints.
                if (
                    diagnostic.Severity < DiagnosticSeverity.Warning
                    && diagnostic.Descriptor.CustomTags.Contains(WellKnownDiagnosticTags.Compiler)
                )
                    continue;
                // A directive that scripts can't use has one error, its own: the compiler's, such as that #r is not
                // supported or comes too late, would say the same twice.
                if (
                    diagnostic.Location.IsInSource
                    && rejected.Any(span => span.Contains(diagnostic.Location.SourceSpan))
                )
                    continue;
                diagnostics.Add(ToLsp(script, diagnostic));
            }
        }
        return (diagnostics, suppressedErrors);
    }

    /// <summary>
    /// The compiler's diagnostics and, with analyzers, theirs, with those that their suppressors suppress, which may
    /// also be the compiler's warnings. The analyzers run beside the project rather than in it: its analyzer references
    /// would also run generators, whose trees a submission can't take beside its own. The project still gives its files
    /// and configs.
    /// </summary>
    private static async Task<ImmutableArray<Diagnostic>> GetCompilationDiagnosticsAsync(
        ScriptSnapshot script,
        Compilation compilation,
        CancellationToken cancellationToken
    )
    {
        if (script.Analyzers.IsEmpty)
            return compilation.GetDiagnostics(cancellationToken);
        var analysis = new CompilationWithAnalyzers(
            compilation,
            script.Analyzers,
            new CompilationWithAnalyzersOptions(
                script.Document.Project.AnalyzerOptions,
                onAnalyzerException: null,
                concurrentAnalysis: true,
                logAnalyzerExecutionTime: false,
                reportSuppressedDiagnostics: true
            )
        );
        return await analysis.GetAllDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A diagnostic of the compiler or an analyzer in the client's positions, its code linked to the page its descriptor
    /// names.
    /// </summary>
    public static LspDiagnostic ToLsp(ScriptSnapshot script, Diagnostic diagnostic) =>
        new(
            ToRange(script, diagnostic.Location.IsInSource ? diagnostic.Location.SourceSpan : default),
            diagnostic.GetMessage(),
            diagnostic.Severity switch
            {
                DiagnosticSeverity.Error => Error,
                DiagnosticSeverity.Warning => Warning,
                DiagnosticSeverity.Info => Information,
                _ => Hint,
            },
            diagnostic.Id,
            Source,
            Uri.IsWellFormedUriString(diagnostic.Descriptor.HelpLinkUri, UriKind.Absolute)
                ? new LspCodeDescription(diagnostic.Descriptor.HelpLinkUri)
                : null
        );

    private static IEnumerable<DirectiveTriviaSyntax> UnsupportedDirectives(SyntaxNode root)
    {
        for (
            DirectiveTriviaSyntax? directive = root.GetFirstDirective(IsUnsupported);
            directive is not null;
            directive = directive.GetNextDirective(IsUnsupported)
        )
        {
            yield return directive;
        }
    }

    private static bool IsUnsupported(DirectiveTriviaSyntax directive) =>
        directive.IsActive
        && directive
            is ReferenceDirectiveTriviaSyntax
                or LoadDirectiveTriviaSyntax
                or LineDirectiveTriviaSyntax
                or LineSpanDirectiveTriviaSyntax;

    private static LspRange ToRange(ScriptSnapshot script, TextSpan span) =>
        new(script.Lines.ToPosition(span.Start), script.Lines.ToPosition(span.End));
}
