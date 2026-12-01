using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit.Rendering;
using BenchmarkDotNet.Attributes;

namespace Darp.CodeEditor.Benchmarks;

/// <summary>
/// The first colored frame of a new editor of 5,000 lines of JSON: from creating the editor until a rendered frame shows
/// its visible lines in syntax colors, without a language server. The budget is 100 ms (design, section 1.2).
/// </summary>
[InvocationCount(1)]
[WarmupCount(2)]
[IterationCount(10)]
public class FirstFrameBenchmarks
{
    private CodeDocument? _document;
    private Window? _window;

    /// <summary>The app, with its language and theme loaded at startup.</summary>
    [GlobalSetup]
    public void SetUp()
    {
        HeadlessEditor.SetUpApp();
        _ = CodeLanguage.Json.Loaded.Result;
        _ = CodeEditorColorTheme.LightPlus.Loaded.Result;
    }

    [IterationSetup]
    public void CreateDocument() => _document = CodeDocument.Create(CodeLanguage.Json, HeadlessEditor.Json(5000));

    [Benchmark]
    [Core]
    [Budget(LatencyBudget.HighlightedText)]
    public void FirstColoredFrame()
    {
        var editor = new CodeEditor { Document = _document };
        _window = HeadlessEditor.Show(editor);
        HeadlessEditor.RenderUntilColored(_window, editor, HeadlessEditor.JsonKey);
    }

    [IterationCleanup]
    public void Close()
    {
        _window?.Close();
        _document?.Dispose();
        Dispatcher.UIThread.RunJobs();
    }
}

/// <summary>
/// One keystroke on the UI thread, with the layout and the frame that follow it: the cost the user feels while typing.
/// Each call types a character or deletes it again, so the text stays the same. Iterations of a fixed 16 keystrokes,
/// instead of as many as BenchmarkDotNet's pilot finds for half a second, with the warmup that the pilot gave.
/// </summary>
[InvocationCount(16)]
[WarmupCount(12)]
[IterationCount(10)]
public class TypingBenchmarks
{
    private Window? _window;
    private CodeDocument? _document;
    private bool _typed;

    /// <summary>In the middle of 5,000 lines of JSON, at the start of a key.</summary>
    [GlobalSetup(Target = nameof(KeystrokeIn5000Lines))]
    public void ShowJson() =>
        Show(HeadlessEditor.Json(5000), new TextPosition(2500, 4), HeadlessEditor.JsonKey, wordWrap: false);

    /// <summary>
    /// Near the start of a wrapped line of 2,900 characters, just under the editor's limit of 3,000: a JSON string of
    /// ASCII letters, in which Avalonia's wrapping finds no break and searches far ahead for every row.
    /// </summary>
    [GlobalSetup(Target = nameof(KeystrokeOnAWrapped2900CharacterLine))]
    public void ShowLongLine() =>
        Show(
            "{\n  \"long\": \"" + new string('x', 2_887) + "\",\n  \"after\": 1\n}",
            new TextPosition(2, 100),
            // The line's key, in its color once the background has tokenized the line.
            HeadlessEditor.Expect("\"long\"", Color.Parse("#0451A5")),
            wordWrap: true
        );

    [Benchmark]
    [Core]
    public void KeystrokeIn5000Lines() => TypeOrDelete();

    [Benchmark]
    [Core]
    public void KeystrokeOnAWrapped2900CharacterLine() => TypeOrDelete();

    [GlobalCleanup]
    public void Close() => _window?.Close();

    private void Show(string json, TextPosition caret, HeadlessEditor.Expected colored, bool wordWrap)
    {
        HeadlessEditor.SetUpApp();
        CodeDocument document = CodeDocument.Create(CodeLanguage.Json, json);
        _document = document;
        var editor = new CodeEditor { Document = document, WordWrap = wordWrap };
        _window = HeadlessEditor.Show(editor);
        HeadlessEditor.RenderUntilColored(_window, editor, colored);
        editor.Selection = new TextSelection(document.CurrentSnapshot.GetOffset(caret));
        editor.Focus();
    }

    private void TypeOrDelete()
    {
        Window window = _window ?? throw new InvalidOperationException("Not set up.");
        CodeDocument document = _document ?? throw new InvalidOperationException("Not set up.");
        int length = document.CurrentSnapshot.Length;
        _typed = !_typed;
        if (_typed)
            window.KeyTextInput("1");
        else
        {
            window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
            window.KeyRelease(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
        }
        HeadlessEditor.Render(window);
        // A keystroke that edits nothing would look fast.
        if (document.CurrentSnapshot.Length != length + (_typed ? 1 : -1))
            throw new InvalidOperationException("The keystroke did not edit the text.");
    }
}

/// <summary>
/// One page down through 5,000 lines of JSON, just opened, on the UI thread, with the layout and the frame that follow:
/// each page shows lines that are not tokenized yet. An iteration goes through the document once; five of them, 750
/// pages, give a process mean far steadier than the comparison's margin.
/// </summary>
[InvocationCount(Pages)]
[WarmupCount(2)]
[IterationCount(5)]
public class ScrollingBenchmarks
{
    /// <summary>About 150 pages of 31 lines: the view shows 31 lines.</summary>
    private const int Pages = 150;

    private CodeDocument? _document;
    private Window? _window;

    [GlobalSetup]
    public void SetUp() => HeadlessEditor.SetUpApp();

    [IterationSetup]
    public void Open()
    {
        _document = CodeDocument.Create(CodeLanguage.Json, HeadlessEditor.Json(5000));
        var editor = new CodeEditor { Document = _document };
        _window = HeadlessEditor.Show(editor);
        HeadlessEditor.RenderUntilColored(_window, editor, HeadlessEditor.JsonKey);
        editor.Focus();
    }

    [Benchmark]
    [Core]
    public void PageDown()
    {
        Window window = _window ?? throw new InvalidOperationException("Not set up.");
        window.KeyPress(Key.PageDown, RawInputModifiers.None, PhysicalKey.PageDown, null);
        window.KeyRelease(Key.PageDown, RawInputModifiers.None, PhysicalKey.PageDown, null);
        HeadlessEditor.Render(window);
    }

    [IterationCleanup]
    public void Close()
    {
        _window?.Close();
        _document?.Dispose();
        Dispatcher.UIThread.RunJobs();
    }
}
