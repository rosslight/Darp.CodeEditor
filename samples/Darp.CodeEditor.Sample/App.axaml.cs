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
            var servers = new LanguageServers();
            var viewModel = new MainViewModel(servers, new AppSettings());
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            // The samples' documents first, then the servers that serve them.
            desktop.Exit += (_, _) =>
            {
                viewModel.Dispose();
                servers.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
