using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Darp.CodeEditor.CSharpScript.Server;

/// <summary>
/// The analyzers that check scripts: those of the references that the app marks with <c>CSharpScriptAnalyzer</c>,
/// which every environment gets, and those that an environment's arguments name. Only their diagnostic analyzers
/// load: a submission takes one syntax tree, so the generators beside them never run. Each file loads once, and the
/// files of a folder load together, before the server's own assemblies, but for Roslyn and .NET, which they share.
/// </summary>
internal sealed class ScriptAnalyzers
{
    /// <summary>The server's Roslyn: an analyzer built for a newer one loads nothing.</summary>
    private static readonly Version s_compilerVersion =
        typeof(AnalyzerFileReference).Assembly.GetName().Version ?? new Version();

    /// <summary>The marked analyzers' files, which the build listed in <c>helpers/script-analyzers.txt</c>.</summary>
    private readonly string[] _marked;

    /// <summary>What each file gave, by its full path: its analyzers, and what failed to load.</summary>
    private readonly Dictionary<
        string,
        (ImmutableArray<DiagnosticAnalyzer> Analyzers, ImmutableArray<string> Errors)
    > _files = [];

    private readonly FolderLoader _loader = new();
    private readonly Lock _lock = new();

    /// <summary>
    /// Reads the build's list in <c>helpers/</c>, above the server's folder, whose lines are paths relative to the app's
    /// folder; without the list, only an environment's arguments name analyzers.
    /// </summary>
    public ScriptAnalyzers()
    {
        string helpers = Path.GetFullPath("..", AppContext.BaseDirectory);
        string list = Path.Combine(helpers, "script-analyzers.txt");
        string app = Path.GetFullPath("..", helpers);
        _marked = File.Exists(list)
            ? [.. File.ReadLines(list).Where(line => line.Length > 0).Select(line => Path.GetFullPath(line, app))]
            : [];
    }

    /// <summary>
    /// The marked analyzers and those in the files <paramref name="named"/>, each file once, with a message for each
    /// file that does not load as a whole: a file that is missing, that holds an analyzer that can't be created, or
    /// that was built for a newer Roslyn, which would otherwise check nothing without a word.
    /// </summary>
    /// <param name="named">The full paths of the files that an environment's arguments name.</param>
    public (ImmutableArray<DiagnosticAnalyzer> Analyzers, ImmutableArray<string> Errors) Load(IEnumerable<string> named)
    {
        var analyzers = ImmutableArray.CreateBuilder<DiagnosticAnalyzer>();
        var errors = ImmutableArray.CreateBuilder<string>();
        lock (_lock)
        {
            foreach (string file in _marked.Concat(named).Distinct())
            {
                if (!_files.TryGetValue(file, out var loaded))
                    _files[file] = loaded = LoadFile(file);
                analyzers.AddRange(loaded.Analyzers);
                errors.AddRange(loaded.Errors);
            }
        }
        return (analyzers.ToImmutable(), errors.ToImmutable());
    }

    private (ImmutableArray<DiagnosticAnalyzer>, ImmutableArray<string>) LoadFile(string file)
    {
        if (!File.Exists(file))
            return ([], [$"The script analyzer '{file}' is missing."]);
        var reference = new AnalyzerFileReference(file, _loader);
        var failures = ImmutableArray.CreateBuilder<string>();
        reference.AnalyzerLoadFailed += (_, failure) =>
        {
            switch (failure.ErrorCode)
            {
                // A file without analyzers is a dependency of those beside it, or holds only generators.
                case AnalyzerLoadFailureEventArgs.FailureErrorCode.NoAnalyzers:
                    break;
                case AnalyzerLoadFailureEventArgs.FailureErrorCode.ReferencesNewerCompiler:
                    failures.Add(
                        $"The script analyzer '{file}' is built for Roslyn {failure.ReferencedCompilerVersion}, which"
                            + $" is newer than the C# script server's {s_compilerVersion}, so it checks nothing. Use a"
                            + $" version of it that is built for Roslyn {s_compilerVersion} or older."
                    );
                    break;
                case AnalyzerLoadFailureEventArgs.FailureErrorCode.UnableToCreateAnalyzer:
                    failures.Add(
                        $"The script analyzer {failure.TypeName} in '{file}' could not be created: {failure.Message}"
                    );
                    break;
                default:
                    failures.Add($"The script analyzer '{file}' could not be loaded: {failure.Message}");
                    break;
            }
        };
        try
        {
            ImmutableArray<DiagnosticAnalyzer> analyzers = reference.GetAnalyzers(LanguageNames.CSharp);
            return (analyzers, failures.ToImmutable());
        }
        // Whatever is wrong with the file is the scripts' error to show.
        catch (Exception e)
        {
            return ([], [$"The script analyzer '{file}' could not be loaded: {e.Message}"]);
        }
    }

    /// <summary>
    /// Loads the files of each folder into a context of their own, so that the analyzers of two packages may depend on
    /// two versions of one assembly, and an analyzer on another version of one that the server has.
    /// </summary>
    private sealed class FolderLoader : IAnalyzerAssemblyLoader
    {
        private readonly Dictionary<string, FolderContext> _folders = [];

        /// <inheritdoc />
        public void AddDependencyLocation(string fullPath) { }

        /// <inheritdoc />
        public Assembly LoadFromPath(string fullPath)
        {
            string folder = Path.GetDirectoryName(fullPath) ?? "";
            FolderContext? context;
            lock (_folders)
            {
                if (!_folders.TryGetValue(folder, out context))
                    _folders[folder] = context = new FolderContext(folder);
            }
            // By name, as the analyzers' references load: a file of the folder loads once, and Roslyn is the server's.
            return context.LoadFromAssemblyName(new AssemblyName(Path.GetFileNameWithoutExtension(fullPath)));
        }
    }

    /// <summary>
    /// The files of one folder, which come before the server's assemblies, but for those of Roslyn, whose types the
    /// analyzers and the server share, and of .NET. What the folder doesn't have comes from the server.
    /// </summary>
    private sealed class FolderContext(string folder) : AssemblyLoadContext($"Script analyzers in {folder}")
    {
        /// <summary>The names of the assemblies that the server shares: its Roslyn and .NET's.</summary>
        private static readonly HashSet<string> s_shared = new(
            (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Where(path =>
                    Path.GetDirectoryName(path) == Path.GetDirectoryName(typeof(object).Assembly.Location)
                    || Path.GetFileName(path).StartsWith("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase)
                )
                .Select(Path.GetFileNameWithoutExtension)
                .OfType<string>(),
            StringComparer.OrdinalIgnoreCase
        );

        /// <inheritdoc />
        protected override Assembly? Load(AssemblyName assemblyName) =>
            assemblyName.Name is { } name
            && !s_shared.Contains(name)
            && Path.Combine(folder, name + ".dll") is var path
            && File.Exists(path)
                ? LoadFromAssemblyPath(path)
                : null;
    }
}
