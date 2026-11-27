using Darp.CodeEditor;
using Sample.Shell;

namespace Sample.Samples;

/// <summary>Built-in languages, which need nothing but their name, and INI as a language of the app's own.</summary>
public sealed class LanguagesSample : SampleBase
{
    /// <summary>
    /// INI: a TextMate grammar and VS Code's language configuration, which the app ships as Avalonia resources, so a
    /// NativeAOT app needs no loose files. The language starts loading them in the background when it is created.
    /// </summary>
    public static CodeLanguage Ini { get; } =
        new(
            "ini",
            grammar: new Uri("avares://Darp.CodeEditor.Sample/Languages/ini.tmLanguage.json"),
            configuration: new Uri("avares://Darp.CodeEditor.Sample/Languages/ini.language-configuration.json")
        );

    public LanguagesSample()
        : base(
            strings => strings.SampleLanguages,
            strings => strings.SampleLanguagesDescription,
            "LanguagesSample.cs",
            "Languages.cs.txt",
            SamplePanels.None
        )
    {
        // Documents without a server: colors and editing rules, and nothing that a server knows.
        Add(Document("Notes.txt", "Text", CodeLanguage.PlainText));
        Add(Document("Layout.xml", "XML", CodeLanguage.Xml));
        Add(Document("settings.ini", "INI", Ini));
    }

    private static SampleDocument Document(string fileName, string languageName, CodeLanguage language) =>
        new(fileName, languageName, CodeDocument.Create(language, ReadText(fileName)));
}
