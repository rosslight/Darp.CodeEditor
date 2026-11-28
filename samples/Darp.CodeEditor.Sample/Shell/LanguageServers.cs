using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using Darp.CodeEditor;
using Darp.CodeEditor.CSharpScript;

namespace Sample.Shell;

/// <summary>
/// The app's language servers: those from npm that it finds on PATH when it starts, and its C# script server. Each one
/// starts with its first document. The app disposes them when it exits.
/// </summary>
public sealed class LanguageServers : IDisposable
{
    public LanguageServers()
    {
        Json = FromPath("JSON", "vscode-json-language-server", "vscode-langservers-extracted");
        Yaml = FromPath("YAML", "yaml-language-server", "yaml-language-server");
        Python = FromPath("Python", "pyright-langserver", "pyright");
        CSharp = new AppServer("C#", "built in", Scripts, () => Scripts.State);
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

    /// <summary>
    /// The server whose executable is in a folder on PATH, where npm installs it, or an entry that says it is not
    /// installed. On Windows, npm installs a <c>.cmd</c> script, which starts only by its full name.
    /// </summary>
    private static AppServer FromPath(string name, string executable, string package)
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
            return new AppServer(name, executable) { InstallCommand = $"npm install -g {package}" };
        var server = new LanguageServer(
            new LanguageServerOptions
            {
                FileName = path,
                Arguments = ["--stdio"],
                Settings = ServerSettings,
                // Servers explain their failures there: into the app's log, with Avalonia's messages.
                StandardError = line => Trace.WriteLine(line, executable),
            }
        );
        return new AppServer(name, executable, server, () => server.State) { Server = server };
    }

    /// <summary>
    /// The settings of <paramref name="request"/>'s section, or all of them, in sections as VS Code's settings are;
    /// called on any thread. VS Code's JSON server checks documents only when a setting says so, and reads its settings
    /// only when the client sends all of them. Other sections, such as the YAML server's <c>yaml</c> and Pyright's
    /// <c>python</c>, have no settings: the servers' defaults apply.
    /// </summary>
    private static JsonNode? ServerSettings(LanguageServerSettingsRequest request) =>
        request.Section switch
        {
            null => new JsonObject { ["json"] = JsonSettings() },
            "json" => JsonSettings(),
            _ => null,
        };

    private static JsonObject JsonSettings() => new() { ["validate"] = new JsonObject { ["enable"] = true } };
}

/// <summary>
/// A language server as the status bar and the settings page show it: its name, its executable, and its state, or
/// that it is not installed. Its state changes on the UI thread, where the servers raise it.
/// </summary>
public sealed class AppServer : ObservableObject
{
    private readonly Func<LanguageServerState>? _state;

    /// <param name="name">The language, such as JSON.</param>
    /// <param name="executable">The executable that the app looks for on PATH, or that ships with the app.</param>
    /// <param name="server">The server, which raises <c>PropertyChanged</c> for its state; null for one not installed.</param>
    /// <param name="state">The server's state; null for one not installed.</param>
    public AppServer(
        string name,
        string executable,
        INotifyPropertyChanged? server = null,
        Func<LanguageServerState>? state = null
    )
    {
        Name = name;
        Executable = executable;
        _state = state;
        // Servers last as long as the app, as these entries do.
        if (server is not null)
            server.PropertyChanged += (_, _) => OnPropertyChanged(string.Empty);
    }

    public string Name { get; }

    public string Executable { get; }

    /// <summary>The npm server; null for the C# script server and for one that is not installed.</summary>
    public LanguageServer? Server { get; init; }

    public bool IsInstalled => _state is not null;

    /// <summary>The command that installs the server, for one that is not installed; null otherwise.</summary>
    public string? InstallCommand { get; init; }

    /// <summary>Where the server is in its life: Ready before its first document, then Running.</summary>
    public string StateText =>
        _state?.Invoke() switch
        {
            null => "Not installed",
            LanguageServerState.NotStarted => "Ready",
            LanguageServerState.Starting => "Starting",
            LanguageServerState.Running => "Running",
            LanguageServerState.Restarting => "Restarting",
            LanguageServerState.Failed => "Failed",
            _ => "Stopped",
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
}
