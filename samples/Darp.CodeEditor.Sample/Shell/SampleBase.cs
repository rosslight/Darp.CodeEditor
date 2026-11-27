using System.Collections.ObjectModel;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using Darp.CodeEditor;
using Darp.CodeEditor.CSharpScript;
using Sample.Localization;

namespace Sample.Shell;

/// <summary>
/// A sample of the catalog: documents that show one part of the editor, a read-only tab of its own with how the app
/// uses the editor for them, and the panel that fits them. A sample's own class shows what matters for the editor; this
/// class has what the shell needs from every sample. The app owns its samples for as long as it runs.
/// </summary>
public abstract partial class SampleBase : ObservableObject, IDisposable
{
    private readonly Func<Strings, string> _title;
    private readonly Func<Strings, string> _description;
    private readonly List<SampleDocument> _tabs = [];

    /// <param name="title">The sample's name in the pane.</param>
    /// <param name="description">What the sample shows, for the pane's tooltip.</param>
    /// <param name="codeFile">The file of the sample's class, which names the last tab.</param>
    /// <param name="summary">
    /// The file in <c>Samples/Summaries</c> that the last tab shows: how the sample uses the editor, in short C#.
    /// </param>
    /// <param name="panels">The tabs of the panel below the editor; none for no panel.</param>
    protected SampleBase(
        Func<Strings, string> title,
        Func<Strings, string> description,
        string codeFile,
        string summary,
        SamplePanels panels
    )
    {
        _title = title;
        _description = description;
        Panels = panels;
        PanelTab = Enum.GetValues<SamplePanels>()
            .FirstOrDefault(panel => panel != SamplePanels.None && panels.HasFlag(panel));
        // The app ships the summaries as resources, which it does not compile, so a NativeAOT app shows them too.
        var code = new SampleDocument(
            codeFile,
            "C#",
            CodeDocument.Create(CodeLanguage.CSharp, ReadResource($"Samples/Summaries/{summary}")),
            strings => strings.ReadOnlyAppCode
        )
        {
            IsAppCode = true,
        };
        _tabs.Add(code);
        Current = code;
        // Samples and strings last as long as the app.
        Strings.Default.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(Description));
        };
    }

    public string Title => _title(Strings.Default);

    public string Description => _description(Strings.Default);

    /// <summary>The sample's documents, and last how the app uses the editor for them.</summary>
    public IReadOnlyList<SampleDocument> Tabs => _tabs;

    /// <summary>The tab the page shows. The sample opens on its first document.</summary>
    [ObservableProperty]
    public partial SampleDocument Current { get; set; }

    public SamplePanels Panels { get; }

    public bool HasPanel => Panels != SamplePanels.None;

    public bool HasOutput => Panels.HasFlag(SamplePanels.Output);

    public bool HasProblems => Panels.HasFlag(SamplePanels.Problems);

    public bool HasBridge => Panels.HasFlag(SamplePanels.Bridge);

    /// <summary>The panel's tab that shows, one of <see cref="Panels"/>.</summary>
    [ObservableProperty]
    public partial SamplePanels PanelTab { get; set; }

    /// <summary>What the sample's scripts printed, and what the app says about their runs. The UI thread owns it.</summary>
    public ObservableCollection<OutputLine> Output { get; } = [];

    /// <summary>Every call from the sample's scripts to the app. The UI thread owns it.</summary>
    public ObservableCollection<BridgeCall> Bridge { get; } = [];

    /// <summary>A message above the editor, with the user's choices; null for none.</summary>
    [ObservableProperty]
    public partial SampleBar? Bar { get; protected set; }

    /// <summary>Whether one of the sample's scripts runs, for a dot in the pane.</summary>
    public bool IsRunning => _tabs.Any(tab => tab.IsRunning);

    /// <summary>The caption of <see cref="Commands"/> in the title bar's ⋯ menu.</summary>
    public virtual string? CommandsCaption => null;

    /// <summary>The sample's own commands in the title bar's ⋯ menu, as they are when the menu opens.</summary>
    public virtual IReadOnlyList<SampleCommand> Commands => [];

    /// <summary>Raised with a short message for the user, which the window shows for a moment.</summary>
    public event Action<string>? Notified;

    /// <summary>
    /// Saves <paramref name="document"/> in its <see cref="SampleDocument.File"/>. Only samples that give documents a
    /// file save them.
    /// </summary>
    /// <exception cref="IOException">The file can't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The app may not write the file.</exception>
    public virtual Task SaveAsync(SampleDocument document) =>
        throw new InvalidOperationException($"{document.Name} has no file.");

    /// <summary>Disposes the documents, and with them their part in the language servers.</summary>
    public virtual void Dispose()
    {
        foreach (SampleDocument tab in _tabs)
            tab.Dispose();
    }

    /// <summary>Adds a document as a tab, before the tab with the sample's code.</summary>
    protected SampleDocument Add(SampleDocument document)
    {
        _tabs.Insert(_tabs.Count - 1, document);
        if (_tabs.Count == 2)
            Current = document;
        return document;
    }

    protected void Notify(string message) => Notified?.Invoke(message);

    partial void OnCurrentChanged(SampleDocument value)
    {
        foreach (SampleDocument tab in _tabs)
            tab.IsCurrent = tab == value;
    }

    /// <summary>The text of one of the sample texts that the app ships, in <c>Samples/Texts</c>.</summary>
    protected static string ReadText(string fileName) => ReadResource($"Samples/Texts/{fileName}");

    /// <summary>
    /// A path next to the app for a document that lives in memory: servers match settings, such as a schema, by file
    /// names, and see a document without a path only as <c>untitled:Untitled-1</c>. Nothing reads or writes it.
    /// </summary>
    protected static string ExamplePath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "Examples", fileName);

    private static string ReadResource(string path)
    {
        using var reader = new StreamReader(AssetLoader.Open(new Uri($"avares://Darp.CodeEditor.Sample/{path}")));
        return reader.ReadToEnd();
    }
}

/// <summary>The tabs of the panel below a sample's editor.</summary>
[Flags]
public enum SamplePanels
{
    None = 0,

    /// <summary>What scripts print, and how their runs end.</summary>
    Output = 1,

    /// <summary>The shown document's diagnostics.</summary>
    Problems = 2,

    /// <summary>The calls from scripts to the app.</summary>
    Bridge = 4,
}

/// <summary>A message above a sample's editor, with the user's choices.</summary>
public sealed record SampleBar(string Message, IReadOnlyList<SampleCommand> Actions);

/// <summary>A command of a sample, in its bar or in the title bar's ⋯ menu.</summary>
/// <param name="Text">The command's name.</param>
/// <param name="Run">
/// Does it. A command of the ⋯ menu may throw <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>,
/// which the window shows.
/// </param>
public sealed record SampleCommand(string Text, Action Run);
