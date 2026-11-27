using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Darp.CodeEditor;
using Darp.CodeEditor.CSharpScript;
using Sample.Localization;
using Sample.ScriptApi;

namespace Sample.Shell;

/// <summary>
/// A tab of a sample: a document, what the title and status bars say about it, and where the editor left it. The
/// sample owns it.
/// </summary>
public sealed partial class SampleDocument : ObservableObject, IDisposable
{
    private readonly Func<Strings, string>? _readOnlyNote;

    /// <param name="name">The tab's name, such as the file name.</param>
    /// <param name="languageName">The language's name for the status bar.</param>
    /// <param name="document">The text, with its undo history.</param>
    /// <param name="readOnlyNote">Why the user can't edit the document; null for a document the user edits.</param>
    public SampleDocument(
        string name,
        string languageName,
        CodeDocument document,
        Func<Strings, string>? readOnlyNote = null
    )
    {
        Name = name;
        LanguageName = languageName;
        Document = document;
        _readOnlyNote = readOnlyNote;
        // Documents and strings last as long as the app.
        Document.PropertyChanged += OnDocumentChanged;
        Strings.Default.PropertyChanged += (_, _) => OnPropertyChanged(nameof(ReadOnlyNote));
    }

    public string Name { get; }

    public string LanguageName { get; }

    /// <summary>The text, with its undo history. The page's editor shows it.</summary>
    public CodeDocument Document { get; }

    /// <summary>The document's language server, for the status bar; null for documents without one.</summary>
    public AppServer? Server { get; init; }

    /// <summary>The file the app saves the document to; null for a document that lives only in memory.</summary>
    public string? File { get; init; }

    /// <summary>Whether the document is the summary of the sample's code, in the sample's last tab.</summary>
    public bool IsAppCode { get; init; }

    public bool IsReadOnly => _readOnlyNote is not null;

    /// <summary>Why the user can't edit the document, above the editor; null for a document the user edits.</summary>
    public string? ReadOnlyNote => _readOnlyNote?.Invoke(Strings.Default);

    /// <summary>Whether the sample shows the document: it is the sample's current tab.</summary>
    [ObservableProperty]
    public partial bool IsCurrent { get; internal set; }

    /// <summary>Whether another program deleted the document's file.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State))]
    public partial bool IsDeletedOnDisk { get; set; }

    /// <summary>What the title bar says after the document's name.</summary>
    public DocumentState State =>
        IsReadOnly ? DocumentState.ReadOnly
        : File is null ? DocumentState.NoFile
        : IsDeletedOnDisk ? DocumentState.DeletedOnDisk
        : Document.IsModified ? DocumentState.Unsaved
        : DocumentState.Saved;

    /// <summary>Whether the run button runs the document: it is one of the app's C# scripts.</summary>
    public bool IsScript => Document is CSharpScriptDocument<ReportGlobals>;

    /// <summary>Whether the script runs, and whether the user pressed Stop.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    public partial RunState RunState { get; set; }

    public bool IsRunning => RunState != RunState.Idle;

    /// <summary>
    /// Where the editor was in the document when it switched to another one: the caret, the selection and the scroll
    /// position. The document itself holds no view state.
    /// </summary>
    public CodeEditorViewState? ViewState { get; set; }

    /// <inheritdoc />
    public void Dispose() => Document.Dispose();

    private void OnDocumentChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CodeDocument.IsModified))
            OnPropertyChanged(nameof(State));
    }
}

/// <summary>What the title bar says about a document after its name.</summary>
public enum DocumentState
{
    /// <summary>The user can't edit the text.</summary>
    ReadOnly,

    /// <summary>The text is only in memory.</summary>
    NoFile,

    /// <summary>The file holds an older text: there are unsaved changes.</summary>
    Unsaved,

    /// <summary>The file holds the text.</summary>
    Saved,

    /// <summary>Another program deleted the file; saving creates it again.</summary>
    DeletedOnDisk,
}

/// <summary>Where a script's run is, for the run button.</summary>
public enum RunState
{
    /// <summary>The script doesn't run: the button runs it.</summary>
    Idle,

    /// <summary>The script runs: the button stops it.</summary>
    Running,

    /// <summary>The user pressed Stop and the run has not ended: the button forces the stop.</summary>
    Stopping,
}
