using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Sample.Samples;
using Sample.Settings;
using Sample.Shell;

namespace Sample;

/// <summary>
/// What the main window shows: the samples, in three groups, and one of them or the settings.
/// It owns the samples, and disposes them when the app exits.
/// </summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    /// <summary>Hides a notification after a moment.</summary>
    private readonly DispatcherTimer _notificationTimer = new() { Interval = TimeSpan.FromSeconds(4) };

    public MainViewModel(LanguageServers servers, AppSettings settings)
    {
        Servers = servers;
        Settings = settings;
        SampleGroup editing = new(
            "Editing",
            [new FilesSample(servers.Json), new LanguagesSample(), new ReadOnlyViewerSample()]
        );
        SampleGroup languageServers = new(
            "Language servers",
            [new SchemasSample(servers.Yaml, servers.Json), new PythonSample(servers.Python)]
        );
        SampleGroup scripts = new(
            "C# scripts",
            [
                new ScriptSample(
                    "Typed globals",
                    "The app's script API, Entries and Report, without a using.",
                    "TypedGlobals.cs.txt",
                    SamplePanels.Problems,
                    servers,
                    "Report.csx"
                ),
                new ScriptSample(
                    "Talk to the app",
                    "A script asks the app a question and reports its progress.",
                    "TalkToTheApp.cs.txt",
                    SamplePanels.Bridge,
                    servers,
                    "Greet.csx"
                ),
                new ScriptSample(
                    "Failures",
                    "One script throws; one ignores Stop, so only a forced stop ends it.",
                    "Failures.cs.txt",
                    SamplePanels.None,
                    servers,
                    "Throws.csx",
                    "IgnoresStop.csx"
                ),
            ]
        );
        Groups = [editing, languageServers, scripts];
        PaneItems = [.. Groups.SelectMany<SampleGroup, object>(group => [group, .. group.Samples])];
        // The samples live as long as this view model.
        foreach (SampleBase sample in AllSamples)
        {
            sample.PropertyChanged += OnSampleChanged;
            sample.Notified += ShowNotification;
        }
        _notificationTimer.Tick += (_, _) =>
        {
            _notificationTimer.Stop();
            Notification = null;
        };
        Selected = editing.Samples[0];
    }

    public LanguageServers Servers { get; }

    public AppSettings Settings { get; }

    /// <summary>The samples, in groups.</summary>
    public IReadOnlyList<SampleGroup> Groups { get; }

    /// <summary>The pane's rows: each group, then its samples.</summary>
    public IReadOnlyList<object> PaneItems { get; }

    private IEnumerable<SampleBase> AllSamples => Groups.SelectMany(group => group.Samples);

    /// <summary>The sample the page shows. It stays while the settings show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageDocument), nameof(ShownDocument), nameof(PaneSample))]
    public partial SampleBase Selected { get; set; }

    /// <summary>Whether the settings page shows instead of the selected sample.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownDocument), nameof(PaneSample))]
    public partial bool ShowsSettings { get; set; }

    /// <summary>
    /// The sample that the pane marks: the selected one, and none while the settings show. Picking a sample in the
    /// pane shows it; null changes nothing.
    /// </summary>
    public SampleBase? PaneSample
    {
        get => ShowsSettings ? null : Selected;
        set
        {
            if (value is null)
                return;
            Selected = value;
            ShowsSettings = false;
        }
    }

    /// <summary>The tab of the selected sample that the page's editor shows, also while the settings show.</summary>
    public SampleDocument PageDocument => Selected.Current;

    /// <summary>
    /// The document that the title bar's commands act on and the status bar describes; null while the settings show.
    /// </summary>
    public SampleDocument? ShownDocument => ShowsSettings ? null : Selected.Current;

    /// <summary>The editor's commands with their keys, for the settings page.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<EditorKey> EditorKeys { get; set; } = [];

    /// <summary>Whether the panel below the editor shows its content, or only its tabs.</summary>
    [ObservableProperty]
    public partial bool IsPanelOpen { get; set; } = true;

    /// <summary>A short message that shows for a moment; null for none.</summary>
    [ObservableProperty]
    public partial string? Notification { get; private set; }

    /// <inheritdoc />
    public void Dispose()
    {
        _notificationTimer.Stop();
        foreach (SampleBase sample in AllSamples)
            sample.Dispose();
    }

    private void OnSampleChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender != Selected || e.PropertyName != nameof(SampleBase.Current))
            return;
        OnPropertyChanged(nameof(PageDocument));
        OnPropertyChanged(nameof(ShownDocument));
    }

    private void ShowNotification(string message)
    {
        Notification = message;
        _notificationTimer.Stop();
        _notificationTimer.Start();
    }
}
