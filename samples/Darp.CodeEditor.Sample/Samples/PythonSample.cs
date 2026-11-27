using Darp.CodeEditor;
using Sample.Shell;

namespace Sample.Samples;

/// <summary>Python as a language of the app's own, served by Pyright: hover, completion, signature help and problems.</summary>
public sealed class PythonSample : SampleBase
{
    /// <summary>
    /// Python, from the files of VS Code's Python extension, which the app ships as Avalonia resources, so a NativeAOT
    /// app needs no loose files. The language starts loading them in the background when it is created.
    /// </summary>
    public static CodeLanguage Python { get; } =
        new(
            "python",
            grammar: new Uri("avares://Darp.CodeEditor.Sample/Languages/MagicPython.tmLanguage.json"),
            configuration: new Uri("avares://Darp.CodeEditor.Sample/Languages/python.language-configuration.json")
        );

    public PythonSample(AppServer pyright)
        : base(
            strings => strings.SamplePython,
            strings => strings.SamplePythonDescription,
            "PythonSample.cs",
            "Python.cs.txt",
            SamplePanels.Problems
        )
    {
        CodeDocument report = pyright.CreateDocument(Python, ReadText("Report.py"), ExamplePath("Report.py"));
        Add(new SampleDocument("Report.py", "Python", report) { Server = pyright });
    }
}
