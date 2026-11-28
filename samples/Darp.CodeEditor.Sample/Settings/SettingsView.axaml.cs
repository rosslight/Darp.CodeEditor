using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Sample.Shell;

namespace Sample.Settings;

public sealed partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    private async void OnCopyInstallCommand(object? sender, RoutedEventArgs e)
    {
        if (
            (sender as Control)?.DataContext is AppServer { InstallCommand: { } command }
            && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard
        )
            await clipboard.SetTextAsync(command);
    }
}
