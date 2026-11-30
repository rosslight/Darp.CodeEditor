using Avalonia;
using Avalonia.Media;

namespace Sample;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    // Also used by the XAML previewer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder
            .Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            // Inter where FluentAvalonia takes the system's font: Windows has Segoe UI, other systems vary.
            .With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" })
            // The editor reports languages and color themes that fail to load to Avalonia's log.
            .LogToTrace();
}
