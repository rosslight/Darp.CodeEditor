using System.Text.RegularExpressions;
using Avalonia.Threading;
using Darp.CodeEditor;
using Sample.Localization;
using Sample.Shell;

namespace Sample.Samples;

/// <summary>
/// A document saved to a file of the app's own: unsaved changes, saving, and what happens when another program changes
/// or deletes the file. The editor watches no files: reloading is the app's job.
/// </summary>
public sealed partial class FilesSample : SampleBase
{
    private const string FileName = "settings.json";

    private readonly string _path;
    private readonly SampleDocument _settings;
    private readonly FileSystemWatcher _watcher;

    /// <summary>
    /// Waits until the file has been quiet for a moment: a program's write raises several events, and the file may be
    /// half written at the first.
    /// </summary>
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(150) };

    /// <summary>
    /// The text that the file had when the app last read or wrote it. A change to another text is another program's;
    /// the app's own saves are not.
    /// </summary>
    private string _diskText;

    public FilesSample(AppServer json)
        : base(
            strings => strings.SampleFiles,
            strings => strings.SampleFilesDescription,
            "FilesSample.cs",
            "Files.cs.txt",
            SamplePanels.None
        )
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.Create
            ),
            "Darp.CodeEditor.Sample"
        );
        _path = Path.Combine(folder, FileName);
        Directory.CreateDirectory(folder);
        if (!File.Exists(_path))
            File.WriteAllText(_path, ReadText(FileName));
        _diskText = File.ReadAllText(_path);
        _settings = Add(
            new SampleDocument(FileName, "JSON", json.CreateDocument(CodeLanguage.Json, _diskText, _path))
            {
                Server = json,
                File = _path,
            }
        );

        // The watcher raises its events on the thread pool; the document belongs to the UI thread.
        _watcher = new FileSystemWatcher(folder, FileName);
        _watcher.Changed += (_, _) => Dispatcher.UIThread.Post(Settle);
        _watcher.Created += (_, _) => Dispatcher.UIThread.Post(Settle);
        _watcher.Deleted += (_, _) => Dispatcher.UIThread.Post(Settle);
        _watcher.Renamed += (_, _) => Dispatcher.UIThread.Post(Settle);
        _watcher.EnableRaisingEvents = true;
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            ReadDisk();
        };
    }

    public override string? CommandsCaption => Strings.Default.AsAnotherProgram;

    /// <summary>What another program might do to the file, to try what the app does then.</summary>
    public override IReadOnlyList<SampleCommand> Commands =>
        File.Exists(_path)
            ?
            [
                new(Strings.Default.FormatChangeOnDisk(FileName), ChangeFontSizeOnDisk),
                new(Strings.Default.FormatDeleteOnDisk(FileName), () => File.Delete(_path)),
            ]
            : [new(Strings.Default.FormatCreateOnDisk(FileName), () => File.WriteAllText(_path, _diskText))];

    /// <summary>
    /// Writes the text as it is now, then makes it the unmodified point. Typing during the write keeps the document
    /// modified: <c>MarkUnmodified</c> then returns false.
    /// </summary>
    public override async Task SaveAsync(SampleDocument document)
    {
        TextSnapshot snapshot = _settings.Document.CurrentSnapshot;
        string text = snapshot.GetText();
        // Before writing: the watcher then knows the write as the app's own.
        _diskText = text;
        await File.WriteAllTextAsync(_path, text);
        _settings.Document.MarkUnmodified(snapshot);
        _settings.IsDeletedOnDisk = false;
        Bar = null;
    }

    public override void Dispose()
    {
        _watcher.Dispose();
        _settle.Stop();
        base.Dispose();
    }

    /// <summary>Waits for the file to be quiet, from the latest event on.</summary>
    private void Settle()
    {
        _settle.Stop();
        _settle.Start();
    }

    /// <summary>Compares the file with what the app knows of it, once another program has changed it.</summary>
    private void ReadDisk()
    {
        CodeDocument document = _settings.Document;
        if (!File.Exists(_path))
        {
            _settings.IsDeletedOnDisk = true;
            Bar = new SampleBar(Strings.Default.FormatFileDeleted(FileName), []);
            return;
        }
        string text;
        try
        {
            text = File.ReadAllText(_path);
        }
        catch (IOException)
        {
            // Another program still writes the file; its next event comes once it has.
            return;
        }
        _settings.IsDeletedOnDisk = false;
        if (text == _diskText)
        {
            // The app's own save, or the file is back as it was.
            Bar = null;
            return;
        }
        _diskText = text;
        if (text == document.Text)
        {
            document.MarkUnmodified(document.CurrentSnapshot);
            Bar = null;
        }
        else if (document.IsModified)
        {
            // The user decides which text wins.
            Bar = new SampleBar(
                Strings.Default.FormatFileChanged(FileName),
                [new(Strings.Default.Reload, () => Reload(_diskText)), new(Strings.Default.KeepMine, () => Bar = null)]
            );
        }
        else
        {
            Reload(text);
            Notify(Strings.Default.FormatReloaded(FileName));
        }
    }

    /// <summary>Shows the file's text, in one step that Ctrl+Z undoes, and makes it the unmodified point.</summary>
    private void Reload(string text)
    {
        CodeDocument document = _settings.Document;
        document.Text = text;
        document.MarkUnmodified(document.CurrentSnapshot);
        Bar = null;
    }

    /// <summary>Changes the file's <c>fontSize</c>, as another program would; a file without one gets the default text.</summary>
    private void ChangeFontSizeOnDisk()
    {
        string text = File.ReadAllText(_path);
        File.WriteAllText(
            _path,
            FontSize().IsMatch(text)
                ? FontSize().Replace(text, size => $"{int.Parse(size.Value) + 1}", count: 1)
                : ReadText(FileName)
        );
    }

    [GeneratedRegex("""(?<="fontSize"\s*:\s*)\d{1,9}\b""")]
    private static partial Regex FontSize();
}
