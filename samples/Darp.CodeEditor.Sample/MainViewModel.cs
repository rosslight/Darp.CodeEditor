using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Sample.Localization;
using Sample.Samples;
using Sample.Settings;
using Sample.Shell;

namespace Sample;

/// <summary>
/// What the main window shows: the samples, in three groups, and one of them or the settings, in the app's language.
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
        EditingSamples = [new FilesSample(servers.Json), new LanguagesSample(), new ReadOnlyViewerSample()];
        ServerSamples = [new SchemasSample(servers.Yaml, servers.Json), new PythonSample(servers.Python)];
        ScriptSamples =
        [
            new ScriptSample(
                strings => strings.SampleTypedGlobals,
                strings => strings.SampleTypedGlobalsDescription,
                "TypedGlobals.cs.txt",
                SamplePanels.Problems,
                servers,
                "Report.csx"
            ),
            new ScriptSample(
                strings => strings.SampleTalkToApp,
                strings => strings.SampleTalkToAppDescription,
                "TalkToTheApp.cs.txt",
                SamplePanels.Bridge,
                servers,
                "Greet.csx"
            ),
            new ScriptSample(
                strings => strings.SampleFailures,
                strings => strings.SampleFailuresDescription,
                "Failures.cs.txt",
                SamplePanels.None,
                servers,
                "Throws.csx",
                "IgnoresStop.csx"
            ),
        ];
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
        Selected = EditingSamples[0];
    }

    public LanguageServers Servers { get; }

    public AppSettings Settings { get; }

    public Strings Strings => Strings.Default;

    public IReadOnlyList<SampleBase> EditingSamples { get; }

    public IReadOnlyList<SampleBase> ServerSamples { get; }

    public IReadOnlyList<SampleBase> ScriptSamples { get; }

    private IEnumerable<SampleBase> AllSamples => [.. EditingSamples, .. ServerSamples, .. ScriptSamples];

    /// <summary>The sample the page shows. It stays while the settings show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageDocument), nameof(ShownDocument))]
    public partial SampleBase Selected { get; set; }

    /// <summary>Whether the settings page shows instead of the selected sample.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownDocument))]
    public partial bool ShowsSettings { get; set; }

    /// <summary>The tab of the selected sample that the page's editor shows, also while the settings show.</summary>
    public SampleDocument PageDocument => Selected.Current;

    /// <summary>
    /// The document that the title bar's commands act on and the status bar describes; null while the settings show.
    /// </summary>
    public SampleDocument? ShownDocument => ShowsSettings ? null : Selected.Current;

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
