using CommunityToolkit.Mvvm.ComponentModel;
using Sample.Localization;

namespace Sample.Shell;

/// <summary>Samples under one name in the pane, such as the C# scripts.</summary>
public sealed class SampleGroup : ObservableObject
{
    private readonly Func<Strings, string> _title;

    /// <param name="title">The group's name in the pane.</param>
    /// <param name="samples">The group's samples, in the pane's order.</param>
    public SampleGroup(Func<Strings, string> title, IReadOnlyList<SampleBase> samples)
    {
        _title = title;
        Samples = samples;
        // Groups and strings last as long as the app.
        Strings.Default.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Title));
    }

    public string Title => _title(Strings.Default);

    public IReadOnlyList<SampleBase> Samples { get; }
}
