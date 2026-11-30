using System.Reflection;
using System.Runtime.InteropServices;
using Darp.CodeEditor.CSharpScript.Protocol;

namespace Darp.CodeEditor.CSharpScript;

/// <summary>
/// What the build puts next to the app for its scripts: the server, and the lists of the assemblies scripts may use.
/// </summary>
internal sealed class ScriptAppFiles
{
    private const string ServerName = "Darp.CodeEditor.CSharpScript.Server";
    private const string RunnerName = "Darp.CodeEditor.CSharpScript.Runner.Process";

    private static readonly string s_app = AppFolder(
        Environment.ProcessPath,
        Assembly.GetEntryAssembly()?.GetName().Name,
        OperatingSystem.IsWindows() ? ".exe" : "",
        AppContext.BaseDirectory
    );

    private static readonly string s_helpers = Path.Combine(s_app, "helpers");

    /// <summary>The folders of the shared frameworks that run the app, by name: none for a self-contained or NativeAOT app.</summary>
    private static readonly Dictionary<string, string> s_frameworks = Frameworks(
        AppContext.GetData("APP_CONTEXT_DEPS_FILES") as string,
        AppContext.BaseDirectory
    );

    /// <summary>The marked assemblies' paths, by assembly name.</summary>
    private readonly Dictionary<string, string> _marked;

    /// <summary>The names of .NET's assemblies, which scripts can always use.</summary>
    private readonly HashSet<string> _framework;

    private ScriptAppFiles(Dictionary<string, string> marked, HashSet<string> framework)
    {
        _marked = marked;
        _framework = framework;
    }

    /// <summary>
    /// How to start the server, with the shared frameworks' XML docs from the folders that a development build names, or
    /// from <c>helpers/framework-docs</c>, where a published app has them, and their assemblies from the frameworks that
    /// run the app.
    /// </summary>
    public static (string FileName, string[] Arguments) ServerCommand() =>
        ServerCommand([
            .. Lines("script-framework-docs.txt") is { Length: > 0 } docs
                ? docs
                : [Path.Combine(s_helpers, "framework-docs")],
            .. s_frameworks.Values,
        ]);

    /// <summary>How to start the server with the shared frameworks' XML docs and assemblies in <paramref name="frameworkFolders"/>.</summary>
    internal static (string FileName, string[] Arguments) ServerCommand(params string[] frameworkFolders)
    {
        (string fileName, string[] arguments) = HelperCommand("csharp-server", ServerName);
        return (fileName, [.. arguments, .. frameworkFolders]);
    }

    /// <summary>How to start a session's runner.</summary>
    public static (string FileName, string[] Arguments) RunnerCommand() => HelperCommand("csharp-runner", RunnerName);

    /// <summary>
    /// The assembly whose dependency manifest describes what a runner loads: the untrimmed publish of the marked
    /// references next to a single-file, NativeAOT or trimmed app, or else the app itself, which holds them.
    /// </summary>
    public static string ScriptApiRoot()
    {
        string published = Path.Combine(s_helpers, "script-api", "CSharpScriptApiRoot.dll");
        return File.Exists(published)
            ? published
            : Path.Combine(s_app, Assembly.GetEntryAssembly()?.GetName().Name + ".dll");
    }

    /// <summary>
    /// Where a runner finds the assemblies that the script API's manifest leaves to the app's other shared frameworks.
    /// </summary>
    public static IEnumerable<string> FrameworkFolders() => s_frameworks.Values;

    /// <summary>
    /// How to start a helper. A published app with a <c>dotnet</c> folder has the helper's app host, which runs on the
    /// runtime there. Otherwise the helper runs on the <c>dotnet</c> host of the installation whose runtime runs the app,
    /// never on one from <c>PATH</c>, which may lack that runtime, and on that very runtime, also when the app rolled
    /// forward to a newer one.
    /// </summary>
    private static (string FileName, string[] Arguments) HelperCommand(string folder, string name)
    {
        string helper = Path.Combine(s_helpers, folder, name);
        string extension = OperatingSystem.IsWindows() ? ".exe" : "";
        string appHost = helper + extension;
        string runtime = RuntimeEnvironment.GetRuntimeDirectory();
        return !File.Exists(appHost) && InstalledHost(runtime, extension) is { } host
            ? (host, ["exec", "--fx-version", new DirectoryInfo(runtime).Name, helper + ".dll"])
            : (appHost, []);
    }

    /// <summary>
    /// The host next to the shared framework that runs the app, in <c>&lt;root&gt;/shared/Microsoft.NETCore.App/&lt;version&gt;/</c>;
    /// null for a self-contained or NativeAOT app, whose folder says nothing about a <c>dotnet</c> above it.
    /// </summary>
    internal static string? InstalledHost(string runtimeDirectory, string extension)
    {
        var runtime = new DirectoryInfo(runtimeDirectory);
        return
            runtime.Parent is { Name: "Microsoft.NETCore.App", Parent: { Name: "shared", Parent: { } root } }
            && Path.Combine(root.FullName, "dotnet" + extension) is var host
            && File.Exists(host)
            ? host
            : null;
    }

    /// <summary>
    /// The app's folder: that of <paramref name="process"/> when it is the app's own executable, next to which a
    /// single-file app keeps its helpers even when it extracts its other files to a cache, or else
    /// <paramref name="baseDirectory"/>, that of its assemblies. The name may have dots of its own, as Company.App does.
    /// </summary>
    internal static string AppFolder(string? process, string? app, string extension, string baseDirectory) =>
        process is not null && Path.GetFileName(process) == app + extension
            ? Path.GetDirectoryName(process) ?? baseDirectory
            : baseDirectory;

    /// <summary>Reads the lists that the build wrote; without them, scripts may use only .NET's assemblies.</summary>
    public static ScriptAppFiles Read()
    {
        var marked = new Dictionary<string, string>();
        foreach (string file in Lines("script-references.txt"))
            marked[Path.GetFileNameWithoutExtension(file)] = PathOfListed(file);
        return new ScriptAppFiles(marked, [.. Lines("script-framework.txt")]);
    }

    /// <summary>
    /// The path of a file that the build listed relative to the app, or as <c>shared/&lt;framework&gt;/&lt;file&gt;</c>
    /// when a shared framework of the app has it: then it is in that framework's folder on the runtime that runs the app.
    /// </summary>
    internal static string PathOfListed(string file) =>
        file.Split('/') is ["shared", string framework, string name]
            ? Path.Combine(s_frameworks.GetValueOrDefault(framework, ""), name)
            : Path.Combine(s_app, file);

    /// <summary>
    /// The folders of the shared frameworks in <paramref name="depsFiles"/>, the manifests that the app's host read, by
    /// name. The host joins them with semicolons on every platform, which a path may hold too. A framework's is
    /// <c>shared/&lt;name&gt;/&lt;version&gt;/&lt;name&gt;.deps.json</c>; the app's own, in <paramref name="appFolder"/>,
    /// is none, wherever the app lies.
    /// </summary>
    internal static Dictionary<string, string> Frameworks(string? depsFiles, string appFolder) =>
        (depsFiles ?? "")
            .Split(".deps.json;", StringSplitOptions.RemoveEmptyEntries)
            .Select(file => new FileInfo(
                file.EndsWith(".deps.json", StringComparison.Ordinal) ? file : file + ".deps.json"
            ))
            .Where(file =>
                file.Directory is { Parent: { Parent.Name: "shared" } framework } folder
                && file.Name == framework.Name + ".deps.json"
                && folder.FullName != Path.TrimEndingDirectorySeparator(Path.GetFullPath(appFolder))
            )
            .ToDictionary(file => file.Directory!.Parent!.Name, file => file.DirectoryName!);

    /// <summary>The lines of a file that the build wrote in <c>helpers/</c>; none without it.</summary>
    private static string[] Lines(string name) =>
        Path.Combine(s_helpers, name) is var path && File.Exists(path) ? File.ReadAllLines(path) : [];

    /// <summary>What the server gets of <paramref name="environment"/>, once its references are checked.</summary>
    /// <exception cref="ArgumentException">An assembly is neither .NET's nor marked.</exception>
    public ScriptEnvironmentData Describe<TGlobals>(CSharpScriptEnvironment<TGlobals> environment)
        where TGlobals : class
    {
        string globals = typeof(TGlobals).Assembly.GetName().Name ?? "";
        IEnumerable<string> references = (environment.References ?? [.. _marked.Keys]).Where(n =>
            !_framework.Contains(n)
        );
        return new ScriptEnvironmentData(
            typeof(TGlobals).FullName ?? typeof(TGlobals).Name,
            PathOf(globals),
            [.. references.Select(PathOf)],
            environment.Imports,
            environment.LanguageVersion,
            environment.Nullable
        );
    }

    private string PathOf(string assembly) =>
        _marked.GetValueOrDefault(assembly)
        ?? throw new ArgumentException(
            $"The assembly '{assembly}' is not next to the app. Mark its reference with CSharpScriptReference=\"true\"."
        );
}
