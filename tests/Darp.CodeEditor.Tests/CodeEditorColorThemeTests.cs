using Avalonia.Logging;
using Avalonia.Media;
using Darp.CodeEditor.Highlighting;
using Darp.CodeEditor.Loading;

namespace Darp.CodeEditor.Tests;

/// <summary>Themes load VS Code's color themes with the themes they include, or fail with an error in the log.</summary>
public sealed class CodeEditorColorThemeTests
{
    public static TheoryData<string, string, string, string> BuiltIn =>
        new()
        {
            // The theme, its editor background (from the included theme), a token color of each file, and its own
            // semantic color, which overrides the included one.
            { nameof(CodeEditorColorTheme.DarkPlus), "#1E1E1E", "#6A9955", "#C586C0" },
            { nameof(CodeEditorColorTheme.LightPlus), "#FFFFFF", "#008000", "#AF00DB" },
        };

    [Theory]
    [MemberData(nameof(BuiltIn))]
    public async Task Built_in_themes_load_with_the_themes_they_include(
        string name,
        string background,
        string comment,
        string newOperator
    )
    {
        CodeEditorColorTheme theme =
            name == nameof(CodeEditorColorTheme.DarkPlus)
                ? CodeEditorColorTheme.DarkPlus
                : CodeEditorColorTheme.LightPlus;

        ColorThemeFile file = (await theme.Loaded).ShouldNotBeNull();

        file.Colors["editor.background"].ShouldBe(Color.Parse(background));
        file.SemanticTokenColors["newOperator"].Foreground.ShouldBe(Color.Parse(newOperator));
        // Comments are colored by a rule of the included theme.
        var textMateTheme = TextMateSharp.Themes.Theme.CreateFromRawTheme(file.TokenRules, null);
        textMateTheme
            .Match(["comment"])
            .ShouldContain(rule =>
                textMateTheme.GetColor(rule.foreground).Equals(comment, StringComparison.OrdinalIgnoreCase)
            );
    }

    [Theory]
    // Its background decides, over its declared type.
    [InlineData("""{ "type": "dark", "colors": { "editor.background": "#FFFFFF" } }""", false)]
    [InlineData("""{ "type": "light" }""", false)]
    [InlineData("""{ "type": "hcLight" }""", false)]
    [InlineData("""{ "type": "dark", "colors": { "editor.foreground": "#000000" } }""", true)]
    [InlineData("""{ "type": "hc" }""", true)]
    // Without either, dark text makes a light theme, as dark text on a dark background is unreadable.
    [InlineData("""{ "colors": { "editor.foreground": "#000000" } }""", false)]
    [InlineData("""{ "colors": { "editor.foreground": "#CCCCCC" } }""", true)]
    // Without any of them, VS Code's default theme is dark.
    [InlineData("{}", true)]
    public async Task A_theme_without_a_background_is_dark_or_light_by_its_type_or_its_foreground(
        string content,
        bool dark
    )
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        string file = Path.Combine(directory, "theme.json");
        await File.WriteAllTextAsync(file, content, TestContext.Current.CancellationToken);

        var theme = new CodeEditorColorTheme { Source = new Uri(file) };
        ColorThemeFile loaded = (await theme.Loaded).ShouldNotBeNull();

        TextAreaColors.IsDark(loaded).ShouldBe(dark);
        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public async Task An_included_theme_declares_the_type_unless_the_theme_declares_its_own()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        await File.WriteAllTextAsync(
            Path.Combine(directory, "base.json"),
            """{ "type": "light" }""",
            TestContext.Current.CancellationToken
        );
        await File.WriteAllTextAsync(
            Path.Combine(directory, "inherits.json"),
            """{ "include": "./base.json" }""",
            TestContext.Current.CancellationToken
        );
        await File.WriteAllTextAsync(
            Path.Combine(directory, "overrides.json"),
            """{ "include": "./base.json", "type": "dark" }""",
            TestContext.Current.CancellationToken
        );

        var inherits = new CodeEditorColorTheme { Source = new Uri(Path.Combine(directory, "inherits.json")) };
        var overrides = new CodeEditorColorTheme { Source = new Uri(Path.Combine(directory, "overrides.json")) };

        TextAreaColors.IsDark((await inherits.Loaded).ShouldNotBeNull()).ShouldBeFalse();
        TextAreaColors.IsDark((await overrides.Loaded).ShouldNotBeNull()).ShouldBeTrue();
        Directory.Delete(directory, recursive: true);
    }

    [Theory]
    [InlineData("missing.json", null)]
    [InlineData("invalid.json", "{ \"colors\": ")]
    [InlineData("self.json", "{ \"include\": \"./self.json\" }")]
    public async Task A_missing_or_invalid_theme_fails_and_logs_an_error(string fileName, string? content)
    {
        TestLog.Install();
        string directory = Directory.CreateTempSubdirectory().FullName;
        string file = Path.Combine(directory, fileName);
        if (content is not null)
            await File.WriteAllTextAsync(file, content, TestContext.Current.CancellationToken);

        var theme = new CodeEditorColorTheme { Source = new Uri(file) };

        (await theme.Loaded).ShouldBeNull();
        TestLog.EntriesOf(theme).ShouldBe([(LogEventLevel.Error, "CodeEditor")]);
        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public async Task Semantic_styles_set_clear_and_inherit_each_property()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        await File.WriteAllTextAsync(
            Path.Combine(directory, "base.json"),
            """
            { "semanticTokenColors": {
                "variable": { "foreground": "#ff0000", "bold": true },
                "number": { "underline": true } } }
            """,
            TestContext.Current.CancellationToken
        );
        await File.WriteAllTextAsync(
            Path.Combine(directory, "theme.json"),
            """
            { "include": "./base.json", "semanticTokenColors": {
                "variable": { "italic": true, "bold": false },
                "keyword": { "fontStyle": "italic" },
                "string": { "fontStyle": "bold\titalic\n underline", "bold": false, "strikethrough": true } } }
            """,
            TestContext.Current.CancellationToken
        );

        var theme = new CodeEditorColorTheme { Source = new Uri(Path.Combine(directory, "theme.json")) };
        IReadOnlyDictionary<string, SemanticTokenStyle> styles = (await theme.Loaded)
            .ShouldNotBeNull()
            .SemanticTokenColors;

        // The included foreground stays; bold is cleared, italic set, the rest left to TextMate.
        styles["variable"].ShouldBe(new SemanticTokenStyle(Color.Parse("#ff0000"), false, true, null, null));
        styles["number"].ShouldBe(new SemanticTokenStyle(null, null, null, true, null));
        // fontStyle sets all four styles.
        styles["keyword"].ShouldBe(new SemanticTokenStyle(null, false, true, false, false));
        // As in VS Code, any whitespace separates its names, and it wins over the flags.
        styles["string"].ShouldBe(new SemanticTokenStyle(null, true, true, true, false));
        Directory.Delete(directory, recursive: true);
    }
}
