using static Darp.CodeEditor.Loading.ColorValue;

namespace Darp.CodeEditor.Loading;

/// <summary>
/// The keys of VS Code color themes that the editor reads, each with VS Code's defaults for dark and light themes as
/// VS Code's color registry declares them: a color, another key, <see cref="ColorValue.Transparent"/>,
/// <see cref="ColorValue.IfDefinedThenElse"/>, <see cref="ColorValue.OneOf"/>, or none for an
/// <see cref="OptionalColorKey"/>. Colors are written as
/// VS Code writes them, with the alpha last. A key comes after the keys that its defaults name.
/// </summary>
internal static class ColorKeys
{
    // Base colors.
    public static readonly ColorKey Foreground = new("foreground", dark: "#CCCCCC", light: "#616161");
    public static readonly ColorKey ErrorForeground = new("errorForeground", dark: "#F48771", light: "#A1260D");
    public static readonly ColorKey FocusBorder = new("focusBorder", dark: "#007FD4", light: "#0090F1");
    public static readonly ColorKey TextLinkForeground = new("textLink.foreground", dark: "#3794FF", light: "#006AB1");
    public static readonly ColorKey TextCodeBlockBackground = new(
        "textCodeBlock.background",
        dark: "#0a0a0a66",
        light: "#dcdcdc66"
    );

    // The text area.
    public static readonly ColorKey EditorBackground = new("editor.background", dark: "#1E1E1E", light: "#ffffff");
    public static readonly ColorKey EditorForeground = new("editor.foreground", dark: "#BBBBBB", light: "#333333");
    public static readonly ColorKey EditorSelectionBackground = new(
        "editor.selectionBackground",
        dark: "#264F78",
        light: "#ADD6FF"
    );
    public static readonly ColorKey EditorCursorForeground = new(
        "editorCursor.foreground",
        dark: "#AEAFAD",
        light: "#000000"
    );
    public static readonly ColorKey EditorLineNumberForeground = new(
        "editorLineNumber.foreground",
        dark: "#858585",
        light: "#237893"
    );
    public static readonly OptionalColorKey EditorLineHighlightBackground = new("editor.lineHighlightBackground");
    public static readonly ColorKey EditorLineHighlightBorder = new(
        "editor.lineHighlightBorder",
        dark: "#282828",
        light: "#eeeeee"
    );
    public static readonly ColorKey EditorBracketMatchBackground = new("editorBracketMatch.background", "#0064001a");
    public static readonly ColorKey EditorBracketMatchBorder = new(
        "editorBracketMatch.border",
        dark: "#888",
        light: "#B9B9B9"
    );
    public static readonly ColorKey EditorWhitespaceForeground = new(
        "editorWhitespace.foreground",
        dark: "#e3e4e229",
        light: "#33333333"
    );
    public static readonly ColorKey EditorErrorForeground = new(
        "editorError.foreground",
        dark: "#F14C4C",
        light: "#E51400"
    );
    public static readonly ColorKey EditorWarningForeground = new(
        "editorWarning.foreground",
        dark: "#CCA700",
        light: "#BF8803"
    );
    public static readonly ColorKey EditorInfoForeground = new(
        "editorInfo.foreground",
        dark: "#59a4f9",
        light: "#0063d3"
    );
    public static readonly ColorKey EditorHintForeground = new(
        "editorHint.foreground",
        dark: Transparent("#eeeeee", 0.7),
        light: "#6c6c6c"
    );

    // Search matches.
    public static readonly ColorKey EditorFindMatchBackground = new(
        "editor.findMatchBackground",
        dark: "#515C6A",
        light: "#A8AC94"
    );
    public static readonly OptionalColorKey EditorFindMatchBorder = new("editor.findMatchBorder");
    public static readonly ColorKey EditorFindMatchHighlightBackground = new(
        "editor.findMatchHighlightBackground",
        "#EA5C0055"
    );
    public static readonly OptionalColorKey EditorFindMatchHighlightBorder = new("editor.findMatchHighlightBorder");

    // Snippets' stops.
    public static readonly ColorKey EditorSnippetTabstopHighlightBackground = new(
        "editor.snippetTabstopHighlightBackground",
        dark: "#7C7C7C4D",
        light: "#0A326433"
    );
    public static readonly OptionalColorKey EditorSnippetTabstopHighlightBorder = new(
        "editor.snippetTabstopHighlightBorder"
    );
    public static readonly OptionalColorKey EditorSnippetFinalTabstopHighlightBackground = new(
        "editor.snippetFinalTabstopHighlightBackground"
    );
    public static readonly ColorKey EditorSnippetFinalTabstopHighlightBorder = new(
        "editor.snippetFinalTabstopHighlightBorder",
        dark: "#525252",
        light: "#0A326480"
    );

    // Occurrences of the symbol or word at the caret.
    public static readonly ColorKey EditorWordHighlightBackground = new(
        "editor.wordHighlightBackground",
        dark: "#575757B8",
        light: "#57575740"
    );
    public static readonly ColorKey EditorWordHighlightStrongBackground = new(
        "editor.wordHighlightStrongBackground",
        dark: "#004972B8",
        light: "#0e639c40"
    );
    public static readonly ColorKey EditorWordHighlightTextBackground = new(
        "editor.wordHighlightTextBackground",
        EditorWordHighlightBackground
    );
    public static readonly OptionalColorKey EditorWordHighlightBorder = new("editor.wordHighlightBorder");
    public static readonly OptionalColorKey EditorWordHighlightStrongBorder = new("editor.wordHighlightStrongBorder");
    public static readonly OptionalColorKey EditorWordHighlightTextBorder = new(
        "editor.wordHighlightTextBorder",
        EditorWordHighlightBorder
    );

    // The marks beside the vertical scroll bar.
    public static readonly ColorKey EditorOverviewRulerBorder = new("editorOverviewRuler.border", "#7f7f7f4d");
    public static readonly ColorKey EditorOverviewRulerErrorForeground = new(
        "editorOverviewRuler.errorForeground",
        "#FF1212B3"
    );
    public static readonly ColorKey EditorOverviewRulerWarningForeground = new(
        "editorOverviewRuler.warningForeground",
        EditorWarningForeground
    );
    public static readonly ColorKey EditorOverviewRulerInfoForeground = new(
        "editorOverviewRuler.infoForeground",
        EditorInfoForeground
    );
    public static readonly ColorKey EditorOverviewRulerFindMatchForeground = new(
        "editorOverviewRuler.findMatchForeground",
        "#d186167e"
    );
    public static readonly ColorKey EditorOverviewRulerSelectionHighlightForeground = new(
        "editorOverviewRuler.selectionHighlightForeground",
        "#A0A0A0CC"
    );
    public static readonly ColorKey EditorOverviewRulerWordHighlightForeground = new(
        "editorOverviewRuler.wordHighlightForeground",
        "#A0A0A0CC"
    );
    public static readonly ColorKey EditorOverviewRulerWordHighlightStrongForeground = new(
        "editorOverviewRuler.wordHighlightStrongForeground",
        "#C0A0C0CC"
    );
    public static readonly ColorKey EditorOverviewRulerWordHighlightTextForeground = new(
        "editorOverviewRuler.wordHighlightTextForeground",
        EditorOverviewRulerSelectionHighlightForeground
    );

    // Scroll bars' sliders.
    public static readonly ColorKey ScrollbarSliderBackground = new(
        "scrollbarSlider.background",
        dark: Transparent("#797979", 0.4),
        light: Transparent("#646464", 0.4)
    );
    public static readonly ColorKey ScrollbarSliderHoverBackground = new(
        "scrollbarSlider.hoverBackground",
        Transparent("#646464", 0.7)
    );
    public static readonly ColorKey ScrollbarSliderActiveBackground = new(
        "scrollbarSlider.activeBackground",
        dark: Transparent("#BFBFBF", 0.4),
        light: Transparent("#000000", 0.6)
    );

    // Widgets, such as the search bar.
    public static readonly ColorKey EditorWidgetBackground = new(
        "editorWidget.background",
        dark: "#252526",
        light: "#F3F3F3"
    );
    public static readonly ColorKey EditorWidgetForeground = new("editorWidget.foreground", Foreground);
    public static readonly ColorKey EditorWidgetBorder = new(
        "editorWidget.border",
        Transparent(EditorWidgetForeground, 0.2)
    );
    public static readonly OptionalColorKey EditorWidgetResizeBorder = new("editorWidget.resizeBorder");
    public static readonly ColorKey WidgetShadow = new(
        "widget.shadow",
        dark: Transparent("#000000", 0.36),
        light: Transparent("#000000", 0.16)
    );
    public static readonly OptionalColorKey WidgetBorder = new("widget.border");
    public static readonly ColorKey ToolbarHoverBackground = new(
        "toolbar.hoverBackground",
        dark: "#5a5d5e50",
        light: "#b8b8b850"
    );

    // Input boxes and their toggles.
    public static readonly ColorKey InputBackground = new("input.background", dark: "#3C3C3C", light: "#FFFFFF");
    public static readonly ColorKey InputForeground = new("input.foreground", Foreground);
    public static readonly OptionalColorKey InputBorder = new("input.border");
    public static readonly ColorKey InputPlaceholderForeground = new(
        "input.placeholderForeground",
        Transparent(Foreground, 0.5)
    );
    public static readonly ColorKey InputOptionActiveBackground = new(
        "inputOption.activeBackground",
        dark: Transparent(FocusBorder, 0.4),
        light: Transparent(FocusBorder, 0.2)
    );
    public static readonly ColorKey InputOptionActiveBorder = new("inputOption.activeBorder", "#007ACC");
    public static readonly ColorKey InputOptionActiveForeground = new(
        "inputOption.activeForeground",
        dark: "#FFFFFF",
        light: "#000000"
    );
    public static readonly ColorKey InputOptionHoverBackground = new(
        "inputOption.hoverBackground",
        dark: "#5a5d5e80",
        light: "#b8b8b850"
    );

    // Lists.
    public static readonly ColorKey ListActiveSelectionBackground = new(
        "list.activeSelectionBackground",
        dark: "#04395E",
        light: "#0060C0"
    );
    public static readonly ColorKey ListActiveSelectionForeground = new("list.activeSelectionForeground", "#FFFFFF");
    public static readonly OptionalColorKey ListActiveSelectionIconForeground = new(
        "list.activeSelectionIconForeground"
    );
    public static readonly ColorKey ListHoverBackground = new(
        "list.hoverBackground",
        dark: "#2A2D2E",
        light: "#F0F0F0"
    );
    public static readonly ColorKey ListHighlightForeground = new(
        "list.highlightForeground",
        dark: "#2AAAFF",
        light: "#0066BF"
    );
    public static readonly ColorKey ListFocusHighlightForeground = new(
        "list.focusHighlightForeground",
        dark: ListHighlightForeground,
        light: IfDefinedThenElse(ListActiveSelectionBackground, ListHighlightForeground, "#BBE7FF")
    );

    // The quick input's list, whose focused item the selected completion item looks like.
    /// <summary>The deprecated name of <see cref="QuickInputListFocusBackground"/>, which themes may still set.</summary>
    public static readonly OptionalColorKey QuickInputListFocusBackgroundDeprecated = new(
        "quickInput.list.focusBackground"
    );
    public static readonly ColorKey QuickInputListFocusBackground = new(
        "quickInputList.focusBackground",
        OneOf(QuickInputListFocusBackgroundDeprecated, ListActiveSelectionBackground)
    );
    public static readonly ColorKey QuickInputListFocusForeground = new(
        "quickInputList.focusForeground",
        ListActiveSelectionForeground
    );
    public static readonly OptionalColorKey QuickInputListFocusIconForeground = new(
        "quickInputList.focusIconForeground",
        ListActiveSelectionIconForeground
    );
    public static readonly ColorKey QuickInputListFocusHighlightForeground = new(
        "quickInputList.focusHighlightForeground",
        ListFocusHighlightForeground
    );

    // Completion's list.
    public static readonly ColorKey EditorSuggestWidgetBackground = new(
        "editorSuggestWidget.background",
        EditorWidgetBackground
    );
    public static readonly ColorKey EditorSuggestWidgetBorder = new("editorSuggestWidget.border", EditorWidgetBorder);
    public static readonly ColorKey EditorSuggestWidgetForeground = new(
        "editorSuggestWidget.foreground",
        EditorForeground
    );
    public static readonly ColorKey EditorSuggestWidgetSelectedForeground = new(
        "editorSuggestWidget.selectedForeground",
        QuickInputListFocusForeground
    );
    public static readonly OptionalColorKey EditorSuggestWidgetSelectedIconForeground = new(
        "editorSuggestWidget.selectedIconForeground",
        QuickInputListFocusIconForeground
    );
    public static readonly ColorKey EditorSuggestWidgetSelectedBackground = new(
        "editorSuggestWidget.selectedBackground",
        QuickInputListFocusBackground
    );
    public static readonly ColorKey EditorSuggestWidgetHighlightForeground = new(
        "editorSuggestWidget.highlightForeground",
        ListHighlightForeground
    );
    public static readonly ColorKey EditorSuggestWidgetFocusHighlightForeground = new(
        "editorSuggestWidget.focusHighlightForeground",
        IfDefinedThenElse(
            EditorSuggestWidgetSelectedBackground,
            ListFocusHighlightForeground,
            QuickInputListFocusHighlightForeground
        )
    );

    // The hover and signature help.
    public static readonly ColorKey EditorHoverWidgetBackground = new(
        "editorHoverWidget.background",
        EditorWidgetBackground
    );
    public static readonly ColorKey EditorHoverWidgetForeground = new(
        "editorHoverWidget.foreground",
        EditorWidgetForeground
    );
    public static readonly ColorKey EditorHoverWidgetBorder = new("editorHoverWidget.border", EditorWidgetBorder);
    public static readonly ColorKey EditorHoverWidgetHighlightForeground = new(
        "editorHoverWidget.highlightForeground",
        ListHighlightForeground
    );
    public static readonly ColorKey ProblemsErrorIconForeground = new(
        "problemsErrorIcon.foreground",
        EditorErrorForeground
    );
    public static readonly ColorKey ProblemsWarningIconForeground = new(
        "problemsWarningIcon.foreground",
        EditorWarningForeground
    );
    public static readonly ColorKey ProblemsInfoIconForeground = new(
        "problemsInfoIcon.foreground",
        EditorInfoForeground
    );

    // Completion items' icons.
    public static readonly ColorKey SymbolIconClassForeground = new(
        "symbolIcon.classForeground",
        dark: "#EE9D28",
        light: "#D67E00"
    );
    public static readonly ColorKey SymbolIconColorForeground = new("symbolIcon.colorForeground", Foreground);
    public static readonly ColorKey SymbolIconConstantForeground = new("symbolIcon.constantForeground", Foreground);
    public static readonly ColorKey SymbolIconConstructorForeground = new(
        "symbolIcon.constructorForeground",
        dark: "#B180D7",
        light: "#652D90"
    );
    public static readonly ColorKey SymbolIconEnumeratorForeground = new(
        "symbolIcon.enumeratorForeground",
        dark: "#EE9D28",
        light: "#D67E00"
    );
    public static readonly ColorKey SymbolIconEnumeratorMemberForeground = new(
        "symbolIcon.enumeratorMemberForeground",
        dark: "#75BEFF",
        light: "#007ACC"
    );
    public static readonly ColorKey SymbolIconEventForeground = new(
        "symbolIcon.eventForeground",
        dark: "#EE9D28",
        light: "#D67E00"
    );
    public static readonly ColorKey SymbolIconFieldForeground = new(
        "symbolIcon.fieldForeground",
        dark: "#75BEFF",
        light: "#007ACC"
    );
    public static readonly ColorKey SymbolIconFileForeground = new("symbolIcon.fileForeground", Foreground);
    public static readonly ColorKey SymbolIconFolderForeground = new("symbolIcon.folderForeground", Foreground);
    public static readonly ColorKey SymbolIconFunctionForeground = new(
        "symbolIcon.functionForeground",
        dark: "#B180D7",
        light: "#652D90"
    );
    public static readonly ColorKey SymbolIconInterfaceForeground = new(
        "symbolIcon.interfaceForeground",
        dark: "#75BEFF",
        light: "#007ACC"
    );
    public static readonly ColorKey SymbolIconKeywordForeground = new("symbolIcon.keywordForeground", Foreground);
    public static readonly ColorKey SymbolIconMethodForeground = new(
        "symbolIcon.methodForeground",
        dark: "#B180D7",
        light: "#652D90"
    );
    public static readonly ColorKey SymbolIconModuleForeground = new("symbolIcon.moduleForeground", Foreground);
    public static readonly ColorKey SymbolIconOperatorForeground = new("symbolIcon.operatorForeground", Foreground);
    public static readonly ColorKey SymbolIconPropertyForeground = new("symbolIcon.propertyForeground", Foreground);
    public static readonly ColorKey SymbolIconReferenceForeground = new("symbolIcon.referenceForeground", Foreground);
    public static readonly ColorKey SymbolIconSnippetForeground = new("symbolIcon.snippetForeground", Foreground);
    public static readonly ColorKey SymbolIconStructForeground = new("symbolIcon.structForeground", Foreground);
    public static readonly ColorKey SymbolIconTextForeground = new("symbolIcon.textForeground", Foreground);
    public static readonly ColorKey SymbolIconTypeParameterForeground = new(
        "symbolIcon.typeParameterForeground",
        Foreground
    );
    public static readonly ColorKey SymbolIconUnitForeground = new("symbolIcon.unitForeground", Foreground);
    public static readonly ColorKey SymbolIconVariableForeground = new(
        "symbolIcon.variableForeground",
        dark: "#75BEFF",
        light: "#007ACC"
    );
}
