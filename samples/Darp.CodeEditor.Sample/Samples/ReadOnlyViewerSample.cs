using Darp.CodeEditor;
using Sample.Shell;

namespace Sample.Samples;

/// <summary>
/// JSON that the app produced, such as a run log: colored and searchable, not editable. The editor is read-only while
/// it shows the document, through <c>CodeEditor.IsReadOnly</c>; the document itself has no such setting.
/// </summary>
public sealed class ReadOnlyViewerSample : SampleBase
{
    public ReadOnlyViewerSample()
        : base(
            strings => strings.SampleReadOnlyViewer,
            strings => strings.SampleReadOnlyViewerDescription,
            "ReadOnlyViewerSample.cs",
            "ReadOnlyViewer.cs.txt",
            SamplePanels.None
        )
    {
        // No language server: the app knows what it wrote.
        Add(
            new SampleDocument(
                "last-run.json",
                "JSON",
                CodeDocument.Create(CodeLanguage.Json, ReadText("last-run.json"))
            )
            {
                IsReadOnly = true,
            }
        );
    }
}
