using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Text;
using Darp.CodeEditor.CSharpScript.Protocol;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Document = Microsoft.CodeAnalysis.Document;

namespace Darp.CodeEditor.CSharpScript.Server;

/// <summary>
/// What one script environment compiles against, loaded once and shared by the documents in that environment: .NET,
/// the globals, the assemblies scripts may name, and, under a private alias, what those depend on; the compiler's
/// settings, and the analyzers that check its scripts with the files they read.
/// </summary>
internal sealed class ScriptContext
{
    /// <summary>
    /// The alias of assemblies that scripts may not name: without an <c>extern alias</c> their types are out of reach,
    /// and the compiler still reads them for the signatures and base types of the assemblies scripts do see.
    /// </summary>
    private const string DependencyAlias = "script_dependency";

    /// <summary>The .NET SDK's implicit usings, which scripts always get.</summary>
    private static readonly string[] s_implicitImports =
    [
        "System",
        "System.Collections.Generic",
        "System.IO",
        "System.Linq",
        "System.Net.Http",
        "System.Threading",
        "System.Threading.Tasks",
    ];

    /// <summary>As the .NET SDK does: a library built for an older .NET binds against this one without a warning.</summary>
    private static readonly KeyValuePair<string, ReportDiagnostic>[] s_quietUnification =
    [
        new("CS1701", ReportDiagnostic.Suppress),
        new("CS1702", ReportDiagnostic.Suppress),
    ];

    /// <summary>.NET's assemblies, from the runtime that runs the server, which is the one that runs the script.</summary>
    private static readonly string[] s_frameworkPaths = (
        AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? ""
    )
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Where(path => Path.GetDirectoryName(path) == Path.GetDirectoryName(typeof(object).Assembly.Location))
        .ToArray();

    private static readonly AdhocWorkspace s_workspace = new();

    private readonly CSharpParseOptions _parseOptions;
    private readonly CSharpCompilationOptions _compilationOptions;
    private readonly ImmutableArray<MetadataReference> _references;
    private readonly Type? _globals;

    /// <summary>Why the environment could not be fully loaded, each an error at the start of its documents.</summary>
    private readonly ImmutableArray<string> _errors;

    /// <summary>What the compiler said about the arguments, such as an option it doesn't know.</summary>
    private readonly ImmutableArray<Diagnostic> _argumentDiagnostics;

    private readonly ImmutableArray<DiagnosticAnalyzer> _analyzers;
    private readonly ImmutableArray<(string Path, SourceText Text)> _additionalFiles = [];
    private readonly ImmutableArray<(string Path, SourceText Text)> _analyzerConfigs = [];

    /// <summary>
    /// Loads <paramref name="environment"/> on <paramref name="framework"/>, with what the shared frameworks have in the
    /// folders <paramref name="frameworkFolders"/>, and its analyzers from <paramref name="analyzers"/>. What can't be
    /// loaded, as a file that changed since the app checked it, becomes an error on each of its documents rather than
    /// the end of the server, and so does what is wrong with the compiler's arguments.
    /// </summary>
    public ScriptContext(
        ScriptEnvironmentData environment,
        ImmutableArray<MetadataReference> framework,
        string[] frameworkFolders,
        ScriptAnalyzers analyzers
    )
    {
        var errors = new List<string>();
        bool knownVersion = LanguageVersionFacts.TryParse(environment.LanguageVersion, out _);
        if (!knownVersion)
            errors.Add($"'{environment.LanguageVersion}' is not a C# language version.");
        // The interactive parser rejects most options, and takes what follows a file as the script's own arguments.
        // The ordinary one wants a source file, which it only names: the script's text is what compiles. The settings
        // come first, so that the app's arguments win. Their debug settings stay as csc reads them, so that -embed and
        // -sourcelink are valid where they are for csc, and go unused: the emitted PDB is the server's.
        CSharpCommandLineArguments arguments = CSharpCommandLineParser.Default.Parse(
            [
                $"Script_{Guid.NewGuid():N}.csx",
                .. knownVersion ? [$"-langversion:{environment.LanguageVersion}"] : Array.Empty<string>(),
                environment.Nullable ? "-nullable:enable" : "-nullable:disable",
                .. environment.CompilerArguments,
            ],
            environment.AppBaseDirectory,
            sdkDirectory: null
        );
        _argumentDiagnostics = arguments.Errors;
        if (!arguments.MetadataReferences.IsEmpty)
            errors.Add(
                "CompilerArguments can't add references: mark the app's reference to the assembly with"
                    + " CSharpScriptReference=\"true\"."
            );
        if (arguments.SourceFiles.Length != 1)
            errors.Add("CompilerArguments can't add source files: a script compiles its own text alone.");
        // A script stays a script, and keeps its server's output: an unsigned library for any platform, which the
        // runner's process loads, without a main type or a module name of its own, and without files that its
        // directives would reach, which scripts can't use.
        _parseOptions = arguments
            .ParseOptions.WithKind(SourceCodeKind.Script)
            .WithDocumentationMode(DocumentationMode.Parse);
        _compilationOptions = arguments
            .CompilationOptions.WithOutputKind(OutputKind.DynamicallyLinkedLibrary)
            .WithPlatform(Platform.AnyCpu)
            .WithModuleName(null)
            .WithMainTypeName(null)
            .WithCryptoKeyFile(null)
            .WithCryptoKeyContainer(null)
            .WithCryptoPublicKey([])
            .WithDelaySign(null)
            .WithPublicSign(false)
            .WithMetadataReferenceResolver(null)
            .WithSourceReferenceResolver(null)
            .WithUsings(s_implicitImports.Concat(environment.Imports))
            .WithSpecificDiagnosticOptions(
                arguments.CompilationOptions.SpecificDiagnosticOptions.SetItems(s_quietUnification)
            );
        try
        {
            _references = [.. framework, .. LoadReferences(environment, frameworkFolders)];
            _globals = LoadGlobals(environment, frameworkFolders);
        }
        // Whatever is wrong with the app's files is the script's error to show.
        catch (Exception e)
        {
            _references = _references.IsDefault ? framework : _references;
            errors.Add($"The script environment could not be loaded: {e.Message}");
        }
        try
        {
            _additionalFiles = ReadFiles(arguments.AdditionalFiles.Select(file => file.Path));
            _analyzerConfigs = ReadFiles(arguments.AnalyzerConfigPaths);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            errors.Add($"A file of the compiler's arguments could not be read: {e.Message}");
        }
        (_analyzers, ImmutableArray<string> analyzerErrors) = analyzers.Load(
            arguments.AnalyzerReferences.Select(reference =>
                Path.GetFullPath(reference.FilePath, environment.AppBaseDirectory)
            )
        );
        // As in csc, -skipanalyzers+ leaves only the suppressors running, so an environment can opt out of the
        // analyzers that every environment gets.
        if (arguments.SkipAnalyzers)
            _analyzers = [.. _analyzers.OfType<DiagnosticSuppressor>()];
        _errors = [.. errors, .. analyzerErrors];
    }

    /// <summary>The texts of the files at <paramref name="paths"/>, each once.</summary>
    private static ImmutableArray<(string Path, SourceText Text)> ReadFiles(IEnumerable<string> paths) =>
        [
            .. paths
                .Distinct()
                .Select(path =>
                {
                    using FileStream stream = File.OpenRead(path);
                    return (path, SourceText.From(stream));
                }),
        ];

    /// <summary>.NET's assemblies, with their XML docs from one of the folders <paramref name="docs"/>, for every environment.</summary>
    public static ImmutableArray<MetadataReference> Framework(string[] docs)
    {
        var provider = new FrameworkDocs(docs, s_frameworkPaths);
        return [.. s_frameworkPaths.Select(path => MetadataReference.CreateFromFile(path, documentation: provider))];
    }

    /// <summary>
    /// A new script in this environment, in a solution of its own, with the additional files and analyzer configs that
    /// its analyzers read.
    /// </summary>
    public ScriptSnapshot Open(string text, int version)
    {
        var projectId = ProjectId.CreateNewId();
        var documentId = DocumentId.CreateNewId(projectId);
        SourceText source = SourceText.From(text, Encoding.UTF8);
        Solution solution = s_workspace
            .CurrentSolution.AddProject(
                ProjectInfo.Create(
                    projectId,
                    VersionStamp.Default,
                    "Script",
                    "Script",
                    LanguageNames.CSharp,
                    parseOptions: _parseOptions,
                    compilationOptions: _compilationOptions,
                    metadataReferences: _references,
                    isSubmission: true,
                    hostObjectType: _globals
                )
            )
            .AddDocument(documentId, "Script.csx", source, filePath: "Script.csx")
            .WithDocumentSourceCodeKind(documentId, SourceCodeKind.Script);
        foreach ((string path, SourceText contents) in _additionalFiles)
        {
            solution = solution.AddAdditionalDocument(
                DocumentId.CreateNewId(projectId),
                Path.GetFileName(path),
                contents,
                filePath: path
            );
        }
        foreach ((string path, SourceText contents) in _analyzerConfigs)
        {
            solution = solution.AddAnalyzerConfigDocument(
                DocumentId.CreateNewId(projectId),
                Path.GetFileName(path),
                contents,
                filePath: path
            );
        }
        Document document =
            solution.GetDocument(documentId) ?? throw new InvalidOperationException("The document was just added.");
        return new ScriptSnapshot(
            document,
            source,
            LineMap.Of(source, text),
            version,
            _errors,
            _argumentDiagnostics,
            _analyzers
        );
    }

    /// <summary>
    /// The assemblies scripts may name, with their XML docs, then what they depend on, found next to them, under the
    /// private alias. A file that is no .NET assembly, such as a native library of the same name, is left out. What a
    /// shared framework of the app has, its XML docs too, is in one of the folders <paramref name="frameworkFolders"/>.
    /// </summary>
    private static IEnumerable<MetadataReference> LoadReferences(
        ScriptEnvironmentData environment,
        string[] frameworkFolders
    )
    {
        var loaded = new HashSet<string>(s_frameworkPaths.Select(Path.GetFileNameWithoutExtension).OfType<string>());
        var pending = new Queue<(string Path, bool IsVisible)>();
        foreach (string path in environment.References.Prepend(environment.GlobalsAssembly))
        {
            if (loaded.Add(Path.GetFileNameWithoutExtension(path)))
                pending.Enqueue((path, true));
        }
        while (pending.TryDequeue(out (string Path, bool IsVisible) next))
        {
            if (!IsAssembly(next.Path))
            {
                Console.Error.WriteLine($"Left out {next.Path}: it is no .NET assembly.");
                continue;
            }
            AssemblyMetadata metadata = AssemblyMetadata.CreateFromFile(next.Path);
            string? xml = frameworkFolders
                .Select(folder => Path.Combine(folder, Path.GetFileNameWithoutExtension(next.Path) + ".xml"))
                .Prepend(Path.ChangeExtension(next.Path, ".xml"))
                .FirstOrDefault(File.Exists);
            yield return metadata.GetReference(
                xml is null ? null : XmlDocumentationProvider.CreateFromFile(xml),
                next.IsVisible ? default : [DependencyAlias],
                filePath: next.Path
            );
            MetadataReader reader = metadata.GetModules()[0].GetMetadataReader();
            string directory = Path.GetDirectoryName(next.Path) ?? "";
            foreach (AssemblyReferenceHandle handle in reader.AssemblyReferences)
            {
                string name = reader.GetString(reader.GetAssemblyReference(handle).Name);
                string? dependency = frameworkFolders
                    .Prepend(directory)
                    .Select(folder => Path.Combine(folder, name + ".dll"))
                    .FirstOrDefault(File.Exists);
                if (dependency is not null && loaded.Add(name))
                    pending.Enqueue((dependency, false));
            }
        }
    }

    /// <summary>Whether <paramref name="path"/> is a file with .NET metadata.</summary>
    private static bool IsAssembly(string path)
    {
        try
        {
            using var reader = new PEReader(File.OpenRead(path));
            return reader.HasMetadata;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads the globals type, which Roslyn takes as a <see cref="Type"/>. It loads apart from the server's own
    /// assemblies, and none of its code runs. What it builds on comes from next to it or from the app's shared
    /// frameworks in <paramref name="frameworkFolders"/>, past the reference assemblies of a development build's
    /// reference packs.
    /// </summary>
    private static Type LoadGlobals(ScriptEnvironmentData environment, string[] frameworkFolders)
    {
        var context = new AssemblyLoadContext(environment.GlobalsType);
        string directory = Path.GetDirectoryName(environment.GlobalsAssembly) ?? "";
        context.Resolving += (loader, name) =>
            frameworkFolders
                .Prepend(directory)
                .Select(folder => Path.Combine(folder, name.Name + ".dll"))
                .FirstOrDefault(path => File.Exists(path) && !IsReferenceAssembly(path))
                is { } path
                ? loader.LoadFromAssemblyPath(path)
                : null;
        return context
                .LoadFromAssemblyPath(environment.GlobalsAssembly)
                .GetType(environment.GlobalsType, throwOnError: true)
            ?? throw new InvalidOperationException($"The globals type '{environment.GlobalsType}' was not found.");
    }

    /// <summary>
    /// Whether <paramref name="path"/> is a reference assembly, which a context can't load. Trying would also keep the
    /// context from loading the runtime's assembly of the same name.
    /// </summary>
    private static bool IsReferenceAssembly(string path)
    {
        using var pe = new PEReader(File.OpenRead(path));
        MetadataReader metadata = pe.GetMetadataReader();
        return metadata
            .GetAssemblyDefinition()
            .GetCustomAttributes()
            .Select(handle => metadata.GetCustomAttribute(handle).Constructor)
            .Where(constructor => constructor.Kind == HandleKind.MemberReference)
            .Select(constructor => metadata.GetMemberReference((MemberReferenceHandle)constructor).Parent)
            .Where(type => type.Kind == HandleKind.TypeReference)
            .Select(type => metadata.GetTypeReference((TypeReferenceHandle)type))
            .Any(type =>
                metadata.StringComparer.Equals(type.Namespace, "System.Runtime.CompilerServices")
                && metadata.StringComparer.Equals(type.Name, "ReferenceAssemblyAttribute")
            );
    }
}
