using Avalonia.Input;
using Darp.CodeEditor;

namespace Sample.Settings;

/// <summary>One of the editor's commands with its keys, as the settings page lists them.</summary>
/// <param name="Command">The command's name.</param>
/// <param name="Keys">The command's keys, such as <c>Ctrl+Y, Ctrl+Shift+Z</c>.</param>
public sealed record EditorKey(string Command, string Keys)
{
    /// <summary>The commands in the list's order, with short names: their ids are VS Code's.</summary>
    private static readonly (string Id, string Name)[] s_commands =
    [
        (CodeEditorCommands.Undo, "Undo"),
        (CodeEditorCommands.Redo, "Redo"),
        (CodeEditorCommands.Cut, "Cut"),
        (CodeEditorCommands.Copy, "Copy"),
        (CodeEditorCommands.Paste, "Paste"),
        (CodeEditorCommands.SelectAll, "Select all"),
        (CodeEditorCommands.Find, "Find"),
        (CodeEditorCommands.Replace, "Replace"),
        (CodeEditorCommands.FindNext, "Find next"),
        (CodeEditorCommands.FindPrevious, "Find previous"),
        (CodeEditorCommands.CommentLine, "Toggle comment"),
        (CodeEditorCommands.MoveLinesUp, "Move lines up"),
        (CodeEditorCommands.MoveLinesDown, "Move lines down"),
        (CodeEditorCommands.CopyLinesUp, "Copy lines up"),
        (CodeEditorCommands.CopyLinesDown, "Copy lines down"),
        (CodeEditorCommands.DeleteLines, "Delete lines"),
        (CodeEditorCommands.InsertLineAfter, "Insert line below"),
        (CodeEditorCommands.InsertLineBefore, "Insert line above"),
        (CodeEditorCommands.IndentLines, "Indent lines"),
        (CodeEditorCommands.OutdentLines, "Outdent lines"),
        (CodeEditorCommands.ExpandLineSelection, "Select line"),
        (CodeEditorCommands.TriggerSuggest, "Show suggestions"),
        (CodeEditorCommands.ToggleSuggestionDetails, "Toggle suggestion details"),
        (CodeEditorCommands.AcceptSelectedSuggestion, "Accept suggestion (insert)"),
        (CodeEditorCommands.AcceptAlternativeSelectedSuggestion, "Accept suggestion (replace)"),
        (CodeEditorCommands.TriggerParameterHints, "Show parameter hints"),
        (CodeEditorCommands.ShowPrevParameterHint, "Previous signature"),
        (CodeEditorCommands.ShowNextParameterHint, "Next signature"),
        (CodeEditorCommands.ShowHover, "Show hover"),
        (CodeEditorCommands.NextMarker, "Next problem"),
        (CodeEditorCommands.PreviousMarker, "Previous problem"),
    ];

    /// <summary>
    /// The editor's commands with their keys: the editor's own <paramref name="bindings"/>, each of which names its
    /// command in <c>CommandParameter</c>. Ctrl+/ and the number pad's read as one.
    /// </summary>
    public static IReadOnlyList<EditorKey> List(IEnumerable<KeyBinding> bindings) =>
        [
            .. s_commands.Select(command => new EditorKey(
                command.Name,
                string.Join(
                    ", ",
                    bindings
                        .Where(binding => Equals(binding.CommandParameter, command.Id))
                        .Select(binding => binding.Gesture)
                        .OfType<KeyGesture>()
                        .Select(gesture => gesture.ToString("p", null))
                        .Distinct()
                )
            )),
        ];
}
