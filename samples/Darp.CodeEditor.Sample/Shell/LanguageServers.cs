using System.ComponentModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using Darp.CodeEditor;
using Darp.CodeEditor.CSharpScript;

namespace Sample.Shell;

/// <summary>
/// The app's language servers: those from npm that it finds on PATH when it starts, and its C# script server. The app
/// owns them for as long as it runs, and disposes them when it exits. Each one starts with its first document.
/// </summary>
public sealed class LanguageServers : IDisposable
{
    public LanguageServers()
    {
        Json = AppServer.FromPath("JSON", "vscode-json-language-server", "vscode-langservers-extracted");
        Yaml = AppServer.FromPath("YAML", "yaml-language-server", "yaml-language-server");
        Python = AppServer.FromPath("Python", "pyright-langserver", "pyright");
        CSharp = AppServer.BuiltIn("C#", Scripts);
        All = [Json, Yaml, Python, CSharp];
    }

    public AppServer Json { get; }

    public AppServer Yaml { get; }

    public AppServer Python { get; }

    /// <summary>The C# script server, as the status bar and the settings show it.</summary>
    public AppServer CSharp { get; }

    /// <summary>The server of the app's C# scripts, which compiles them too. It ships with the app.</summary>
    public CSharpScriptServer Scripts { get; } =
        new(new CSharpScriptServerOptions { StandardError = line => Trace.WriteLine(line, "C# scripts") });

    /// <summary>Every server, for the settings page.</summary>
    public IReadOnlyList<AppServer> All { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        // The app exits, where only synchronous disposal runs: Dispose ends each server's process at once.
        foreach (AppServer server in All)
            server.Server?.Dispose();
        Scripts.Dispose();
    }
}

/// <summary>
/// A language server as the status bar and the settings page show it: its name, its executable, and its state, or
/// that it is not installed. Its state changes on the UI thread, where the servers raise it.
/// </summary>
public sealed class AppServer : ObservableObject
{
    private readonly string? _executable;
    private readonly Func<LanguageServerState>? _state;

    private AppServer(
        string name,
        string? executable,
        string? package,
        INotifyPropertyChanged? server,
        Func<LanguageServerState>? state
    )
    {
        Name = name;
        _executable = executable;
        Package = package;
        _state = state;
        // Servers last as long as the app, as these entries do.
        if (server is not null)
            server.PropertyChanged += (_, _) => OnPropertyChanged(string.Empty);
    }

    /// <summary>The language, such as JSON.</summary>
    public string Name { get; }

    /// <summary>The executable that the app looks for on PATH, or that the server ships with the app.</summary>
    public string Executable => _executable ?? "built in";

    /// <summary>The npm package with the executable; null for the C# script server.</summary>
    public string? Package { get; }

    /// <summary>The server; null for the C# script server and for one that is not installed.</summary>
    public LanguageServer? Server { get; private init; }

    public bool IsInstalled => _state is not null;

    /// <summary>The command that installs the server, for one that is not installed; null otherwise.</summary>
    public string? InstallCommand => IsInstalled ? null : $"npm install -g {Package}";

    /// <summary>Where the server is in its life, in words: Ready before its first document, then Running.</summary>
    public string StateText =>
        _state?.Invoke() switch
        {
            null => "Not installed",
            LanguageServerState.NotStarted => "Ready",
            LanguageServerState.Starting => "Starting",
            LanguageServerState.Running => "Running",
            LanguageServerState.Restarting => "Restarting",
            LanguageServerState.Failed => "Failed",
            LanguageServerState.Stopped => "Stopped",
            _ => "",
        };

    /// <summary>The status bar's text: the language and the server's state.</summary>
    public string StatusText => $"{Name}: {StateText}";

    /// <summary>
    /// Creates a document of <paramref name="language"/>: the server's, which it serves from then on, if the server is
    /// installed, and else one without a server, which still has its language's colors and editing rules.
    /// </summary>
    /// <param name="language">The document's language.</param>
    /// <param name="text">The document's text.</param>
    /// <param name="filePath">
    /// The document's file: servers match settings, such as a schema, by file names, and see a document without a path
    /// only as <c>untitled:Untitled-1</c>.
    /// </param>
    public CodeDocument CreateDocument(CodeLanguage language, string text, string filePath)
    {
        if (Server is { } server)
            return server.CreateDocument(language, text, filePath);
        CodeDocument document = CodeDocument.Create(language, text);
        document.FilePath = filePath;
        return document;
    }

    /// <summary>
    /// The server whose executable is in a folder on PATH, where npm installs it, or an entry that says it is not
    /// installed. On Windows, npm installs a <c>.cmd</c> script, which starts only by its full name.
    /// </summary>
    internal static AppServer FromPath(string name, string executable, string package)
    {
        string[] fileNames = OperatingSystem.IsWindows() ? [executable + ".exe", executable + ".cmd"] : [executable];
        string[] folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(
            Path.PathSeparator,
            StringSplitOptions.RemoveEmptyEntries
        );
        string? path = folders
            .SelectMany(folder => fileNames.Select(fileName => Path.Combine(folder, fileName)))
            .FirstOrDefault(File.Exists);
        if (path is null)
            return new AppServer(name, executable, package, server: null, state: null);
        var server = new LanguageServer(
            new LanguageServerOptions
            {
                FileName = path,
                Arguments = ["--stdio"],
                Settings = ServerSettings.Get,
                // Servers explain their failures there: into the app's log, with Avalonia's messages.
                StandardError = line => Trace.WriteLine(line, executable),
            }
        );
        return new AppServer(name, executable, package, server, () => server.State) { Server = server };
    }

    /// <summary>The C# script server, which ships with the app: it is always installed.</summary>
    internal static AppServer BuiltIn(string name, CSharpScriptServer scripts) =>
        new(name, executable: null, package: null, scripts, () => scripts.State);
}
