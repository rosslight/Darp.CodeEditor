using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace Darp.CodeEditor;

/// <summary>
/// The editor's styles. Add them once to the app's styles, after its theme:
/// <code><![CDATA[
/// <Application.Styles>
///   <FluentTheme />
///   <ce:CodeEditorStyles />
/// </Application.Styles>
/// ]]></code>
/// </summary>
/// <remarks>
/// <para>
/// They hold the editor's control theme, the themes of its popups' and scroll bars' controls, AvaloniaEdit's control
/// templates, and the
/// <c>CodeEditorColorTheme</c> resource: <see cref="CodeEditorColorTheme.LightPlus"/> for light theme variants and
/// <see cref="CodeEditorColorTheme.DarkPlus"/> for dark ones. Override that resource in the app's theme dictionaries to
/// give every editor other colors.
/// </para>
/// <para>
/// Completion, hover, signature help and the text's scroll bars are the editor's own, in the color theme's colors, under
/// any app theme. The search bar takes its look from the app's theme.
/// </para>
/// </remarks>
public sealed partial class CodeEditorStyles : Styles
{
    /// <summary>Creates the styles.</summary>
    public CodeEditorStyles()
    {
        AvaloniaXamlLoader.Load(this);
        Resources.ThemeDictionaries[ThemeVariant.Light] = ColorTheme(CodeEditorColorTheme.LightPlus);
        Resources.ThemeDictionaries[ThemeVariant.Dark] = ColorTheme(CodeEditorColorTheme.DarkPlus);
    }

    private static ResourceDictionary ColorTheme(CodeEditorColorTheme theme) =>
        new() { ["CodeEditorColorTheme"] = theme };
}
