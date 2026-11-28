using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Sample.Settings;

/// <summary>
/// The user's choices: the theme and the editor's keys on the settings page, and the view's options in the title bar.
/// They last as long as the app runs.
/// </summary>
public sealed partial class AppSettings : ObservableObject
{
    public AppSettings() => AppTheme = AppThemes[0];

    public IReadOnlyList<ThemeChoice> AppThemes { get; } =
    [new(ThemeVariant.Default, "Use system setting"), new(ThemeVariant.Light, "Light"), new(ThemeVariant.Dark, "Dark")];

    /// <summary>The theme variant of the whole app. Editors follow it with Light+ or Dark+.</summary>
    [ObservableProperty]
    public partial ThemeChoice AppTheme { get; set; }

    /// <summary>The keys of the editor's commands.</summary>
    public EditorHotkeys Hotkeys { get; } = new();

    [ObservableProperty]
    public partial bool WordWrap { get; set; }

    [ObservableProperty]
    public partial bool ShowLineNumbers { get; set; } = true;

    public IReadOnlyList<double> FontSizes { get; } = [10, 11, 12, 13, 14, 16, 18, 20, 24];

    [ObservableProperty]
    public partial double FontSize { get; set; } = 14;
}

/// <summary>A theme variant to choose from, with its name.</summary>
/// <param name="Variant">The variant; <see cref="ThemeVariant.Default"/> follows the system.</param>
public sealed record ThemeChoice(ThemeVariant Variant, string Name);
