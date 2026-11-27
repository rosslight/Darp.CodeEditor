using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Sample.Settings;
using Sample.Shell;

namespace Sample;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The app owns its language servers and its samples for as long as it runs, and disposes them when it
            // exits: the samples' documents first, then the servers that serve them.
            var servers = new LanguageServers();
            var viewModel = new MainViewModel(servers, new AppSettings());
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            desktop.Exit += (_, _) =>
            {
                viewModel.Dispose();
                servers.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
