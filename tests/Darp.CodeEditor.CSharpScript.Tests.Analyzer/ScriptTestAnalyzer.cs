using System.Collections.Immutable;
using System.Composition;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ScriptTests.Analyzer;

/// <summary>
/// Warns at each token <c>ScriptAnalyzerMarker</c>, so that a test sees that the analyzer ran, and at each token
/// <c>ScriptAnalyzerDependency</c> with the version of the assembly that it gets for its dependency.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ScriptTestAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The ID of the marker's rule.</summary>
    public const string Id = "SCRIPTTEST01";

    /// <summary>The ID of the dependency's rule.</summary>
    public const string DependencyId = "SCRIPTTEST02";

    private static readonly DiagnosticDescriptor s_rule = new(
        Id,
        "Script marker",
        "Found the script marker",
        "Test",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    private static readonly DiagnosticDescriptor s_dependency = new(
        DependencyId,
        "Script analyzer's dependency",
        "The analyzer's dependency is {0}",
        "Test",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [s_rule, s_dependency];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(tree =>
        {
            foreach (SyntaxToken token in tree.Tree.GetRoot(tree.CancellationToken).DescendantTokens())
            {
                if (token.ValueText == "ScriptAnalyzerMarker")
                    tree.ReportDiagnostic(Diagnostic.Create(s_rule, token.GetLocation()));
                if (token.ValueText == "ScriptAnalyzerDependency")
                {
                    AssemblyName dependency = typeof(ExportAttribute).Assembly.GetName();
                    tree.ReportDiagnostic(
                        Diagnostic.Create(s_dependency, token.GetLocation(), $"{dependency.Name} {dependency.Version}")
                    );
                }
            }
        });
    }
}

/// <summary>Suppresses CS0219, a value that is never used, of each variable named <c>SuppressedByScriptAnalyzer</c>.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ScriptTestSuppressor : DiagnosticSuppressor
{
    private static readonly SuppressionDescriptor s_suppression = new(
        "SCRIPTTEST03",
        "CS0219",
        "The tests' variable is never used"
    );

    /// <inheritdoc />
    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions => [s_suppression];

    /// <inheritdoc />
    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        foreach (Diagnostic diagnostic in context.ReportedDiagnostics)
        {
            if (
                diagnostic.Location.SourceTree is { } tree
                && tree.GetText(context.CancellationToken).ToString(diagnostic.Location.SourceSpan)
                    == "SuppressedByScriptAnalyzer"
            )
                context.ReportSuppression(Suppression.Create(s_suppression, diagnostic));
        }
    }
}

/// <summary>
/// A generator beside the analyzer, which neither the app's compilation nor a script may run: its code doesn't compile.
/// </summary>
[Generator]
public sealed class ScriptTestGenerator : IIncrementalGenerator
{
    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterPostInitializationOutput(output =>
            output.AddSource("ScriptTestGenerated.cs", "#error The generator of a script analyzer ran.")
        );
}
