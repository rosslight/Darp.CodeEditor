#:project ../../src/Darp.CodeEditor.Json/Darp.CodeEditor.Json.csproj
#:project ../../src/Darp.CodeEditor.Yaml/Darp.CodeEditor.Yaml.csproj
#:package Avalonia.Desktop
#:package Avalonia.Themes.Fluent

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Darp.CodeEditor;
using Darp.CodeEditor.BundledServers;
using Darp.CodeEditor.Json;
using Darp.CodeEditor.Yaml;

AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);

sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(new CodeEditorStyles());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            throw new InvalidOperationException("This example needs a desktop app.");

        string folder = Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, "assets");
        string documents = Path.Combine(Path.GetTempPath(), "darp-codeeditor-example");

        // --8<-- [start:json]
        LanguageServer json = JsonLanguageServer.Create([
            new JsonSchema(new Uri(Path.Combine(folder, "config.schema.json"))) { FileMatch = ["config.json"] },
        ]);
        CodeDocument config = json.CreateDocument(
            CodeLanguage.Json,
            """{ "name": "example", "port": "8080" }""",
            Path.Combine(documents, "config.json")
        );
        // --8<-- [end:json]

        // --8<-- [start:schemas]
        string pluginSchema = """{ "properties": { "enabled": { "type": "boolean" } } }""";
        LanguageServer yaml = YamlLanguageServer.Create([
            // A file: the server reads it when it needs it.
            new JsonSchema(new Uri(Path.Combine(folder, "config.schema.json"))) { FileMatch = ["config.yaml"] },
            // Text of the app's own, under a URI of its choice.
            new JsonSchema(new Uri("https://example.com/plugin.schema.json"))
            {
                Content = pluginSchema,
                FileMatch = ["*.plugin.yaml"],
            },
        ]);
        // --8<-- [end:schemas]
        CodeDocument service = yaml.CreateDocument(
            CodeLanguage.Yaml,
            "name: example\nport: 8080\n",
            Path.Combine(documents, "config.yaml")
        );

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        CodeDocument[] all = [config, service];
        for (int i = 0; i < all.Length; i++)
        {
            var editor = new CodeEditor { Document = all[i] };
            Grid.SetColumn(editor, i);
            grid.Children.Add(editor);
        }

        var window = new Window
        {
            Title = "Bundled language servers",
            Width = 960,
            Height = 420,
            Content = grid,
        };
        window.Closed += (_, _) =>
        {
            foreach (CodeDocument document in all)
                document.Dispose();
            json.Dispose();
            yaml.Dispose();
        };
        desktop.MainWindow = window;

        base.OnFrameworkInitializationCompleted();
    }
}
