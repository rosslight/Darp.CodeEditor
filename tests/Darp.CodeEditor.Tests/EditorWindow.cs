using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Darp.CodeEditor.Highlighting;

namespace Darp.CodeEditor.Tests;

/// <summary>A shown window with an editor, and what tests read from it: the rendered lines, their colors and pixels.</summary>
internal sealed class EditorWindow : IDisposable
{
    /// <summary>
    /// Shows <paramref name="editor"/>, inside <paramref name="content"/> if given, in a new window, and gives it the
    /// keyboard focus.
    /// </summary>
    public EditorWindow(CodeEditor editor, Control? content = null, double width = 800, double height = 600)
    {
        Editor = editor;
        Window = new Window
        {
            Width = width,
            Height = height,
            Content = content ?? editor,
        };
        Window.Show();
        Layout();
        editor.Focus();
    }

    /// <summary>
    /// The key that commands hold: Cmd on macOS and Ctrl elsewhere, as AvaloniaEdit decides by the operating system.
    /// The headless platform reports Ctrl on every system, so its hotkey settings can't tell.
    /// </summary>
    public static KeyModifiers Command { get; } = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    public Window Window { get; }

    public CodeEditor Editor { get; }

    /// <summary>AvaloniaEdit's text view in <paramref name="editor"/>.</summary>
    public static TextView TextViewOf(CodeEditor editor) => PartOf(editor).TextArea.TextView;

    /// <summary>AvaloniaEdit's editor in <paramref name="editor"/>'s template.</summary>
    public static TextEditor PartOf(CodeEditor editor) => editor.GetVisualDescendants().OfType<TextEditor>().Single();

    public TextView TextView => TextViewOf(Editor);

    /// <summary>Runs pending jobs and a layout pass, without rendering.</summary>
    public void Layout()
    {
        Dispatcher.UIThread.RunJobs();
        Window.UpdateLayout();
    }

    /// <summary>
    /// Waits until the editor has its language's grammar and the tokens of every line, which it loads and tokenizes in
    /// the background: what keys do by brackets, strings and comments would otherwise depend on how soon that runs. At
    /// once for a language without a grammar.
    /// </summary>
    public Task TokensKnownAsync()
    {
        if (Editor.Document?.Language.Grammar is null)
            return Task.CompletedTask;
        BackgroundTextMateHighlighter highlighter = TextView
            .LineTransformers.OfType<BackgroundTextMateHighlighter>()
            .Single();
        TextDocument text = TextView.Document;
        return Wait.UntilAsync(() =>
            highlighter.Grammar is not null
            && Enumerable
                .Range(1, text.LineCount)
                .All(line => highlighter.ExactTokensOf(line, tokenizeNow: false) is not null)
        );
    }

    /// <summary>
    /// Lets the dispatcher run what was posted to it so far, such as the rest of an async handler, by waiting for a job
    /// of the lowest priority: the dispatcher runs every job of a higher one first.
    /// </summary>
    public static async Task RunPostedJobsAsync() =>
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);

    /// <summary>Renders a frame, after the jobs and layout before it.</summary>
    public void Render() => Window.CaptureRenderedFrame()?.Dispose();

    /// <summary>Renders a frame, and counts its pixels of <paramref name="color"/>, give or take a little.</summary>
    public int RenderAndCountPixels(Color color, int tolerance = 8)
    {
        using WriteableBitmap frame =
            Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was rendered.");
        return CountPixels(frame, color, tolerance);
    }

    public void Type(string text)
    {
        foreach (char c in text)
            Window.KeyTextInput(c.ToString());
        Dispatcher.UIThread.RunJobs();
    }

    public void Press(Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        Window.KeyPress(key, (RawInputModifiers)modifiers, PhysicalKey.None, null);
        Window.KeyRelease(key, (RawInputModifiers)modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Where the window shows the middle of the character at <paramref name="offset"/>.</summary>
    public Point PointAt(int offset)
    {
        TextView textView = TextView;
        textView.EnsureVisualLines();
        var position = new TextViewPosition(textView.Document.GetLocation(offset));
        Point start = textView.GetVisualPosition(position, VisualYPosition.TextMiddle) - textView.ScrollOffset;
        Point middle = start + new Point(textView.WideSpaceWidth / 2, 0);
        return textView.TranslatePoint(middle, Window)
            ?? throw new InvalidOperationException("The text view is not in the window.");
    }

    /// <summary>Moves the mouse to <paramref name="point"/> of the window.</summary>
    public void MoveMouse(Point point)
    {
        Window.MouseMove(point);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Clicks <paramref name="button"/> at <paramref name="point"/> of the window.</summary>
    public void Click(Point point, MouseButton button)
    {
        Window.MouseDown(point, button);
        Window.MouseUp(point, button);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The text colors that the rendered line of <paramref name="lineNumber"/> uses, if it is rendered.</summary>
    public IReadOnlySet<Color> ColorsOfLine(int lineNumber) =>
        TextView.VisualLinesValid && TextView.GetVisualLine(lineNumber) is { } line
            ? line
                .TextLines.SelectMany(t => t.TextRuns)
                .Select(run => run.Properties?.ForegroundBrush)
                .OfType<ISolidColorBrush>()
                .Select(brush => brush.Color)
                .ToHashSet()
            : new HashSet<Color>();

    /// <summary>
    /// The text color that the rendered line shows at <paramref name="offset"/>, on a line without tabs; null while the
    /// line is not rendered.
    /// </summary>
    public Color? ColorAt(int offset)
    {
        DocumentLine line = TextView.Document.GetLineByOffset(offset);
        if (!TextView.VisualLinesValid || TextView.GetVisualLine(line.LineNumber) is not { } visualLine)
            return null;
        int column = offset - line.Offset;
        foreach (TextRun run in visualLine.TextLines.SelectMany(t => t.TextRuns))
        {
            if (column < run.Length)
                return (run.Properties?.ForegroundBrush as ISolidColorBrush)?.Color;
            column -= run.Length;
        }
        return null;
    }

    /// <summary>The text colors that the rendered lines use.</summary>
    public IReadOnlySet<Color> RenderedColors() =>
        TextView.VisualLinesValid
            ? TextView
                .VisualLines.SelectMany(line => line.TextLines)
                .SelectMany(t => t.TextRuns)
                .Select(run => run.Properties?.ForegroundBrush)
                .OfType<ISolidColorBrush>()
                .Select(brush => brush.Color)
                .ToHashSet()
            : new HashSet<Color>();

    /// <summary>
    /// Renders a frame, and counts its pixels of <paramref name="color"/>, give or take <paramref name="tolerance"/>, where
    /// the text view draws the characters of <paramref name="range"/>, on one line.
    /// </summary>
    public int RenderAndCountPixels(Color color, TextRange range, int tolerance = 8)
    {
        TextView textView = TextView;
        textView.EnsureVisualLines();
        Point start = Position(range.Start);
        Point end = Position(range.End) + new Point(0, textView.DefaultLineHeight);
        using WriteableBitmap frame =
            Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was rendered.");
        return CountPixels(
            frame,
            color,
            tolerance,
            new PixelRect(PixelPoint.FromPoint(start, 1), PixelPoint.FromPoint(end, 1))
        );

        Point Position(int offset) =>
            textView.TranslatePoint(
                textView.GetVisualPosition(
                    new TextViewPosition(textView.Document.GetLocation(offset)),
                    VisualYPosition.LineTop
                ) - textView.ScrollOffset,
                Window
            ) ?? throw new InvalidOperationException("The text view is not in the window.");
    }

    /// <summary>
    /// Renders a frame, and counts its pixels of <paramref name="color"/>, give or take <paramref name="tolerance"/>, in
    /// <paramref name="area"/> of the window.
    /// </summary>
    public int RenderAndCountPixels(Color color, Rect area, int tolerance = 8)
    {
        using WriteableBitmap frame =
            Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was rendered.");
        return CountPixels(frame, color, tolerance, PixelRect.FromRect(area, 1));
    }

    /// <summary>
    /// Where the text view draws the character at <paramref name="offset"/>, in the window: as wide as the text layout
    /// bounds it, also in right-to-left text, and as high as its row.
    /// </summary>
    public Rect CharacterArea(int offset)
    {
        TextView textView = TextView;
        textView.EnsureVisualLines();
        DocumentLine line = textView.Document.GetLineByOffset(offset);
        VisualLine visualLine =
            textView.GetVisualLine(line.LineNumber) ?? throw new InvalidOperationException("The line is not in view.");
        int column = visualLine.GetVisualColumn(offset - line.Offset);
        TextLine row = visualLine.GetTextLine(column);
        Rect[] bounds = [.. row.GetTextBounds(column, 1).Select(b => b.Rectangle)];
        double left = bounds.Min(b => b.Left);
        double top = visualLine.GetTextLineVisualYPosition(row, VisualYPosition.LineTop);
        double bottom = visualLine.GetTextLineVisualYPosition(row, VisualYPosition.LineBottom);
        Point topLeft = new Point(left, top) - textView.ScrollOffset;
        Point origin =
            textView.TranslatePoint(topLeft, Window)
            ?? throw new InvalidOperationException("The text view is not in the window.");
        return new Rect(origin, new Size(bounds.Max(b => b.Right) - left, bottom - top));
    }

    /// <summary>
    /// Renders a frame, and finds the rows of <paramref name="area"/> of the window that have a pixel of
    /// <paramref name="color"/>, give or take <paramref name="tolerance"/>: in the window's pixels, from its top.
    /// </summary>
    public IReadOnlyList<int> RenderAndFindRows(Color color, Rect area, int tolerance = 8)
    {
        using WriteableBitmap frame =
            Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was rendered.");
        PixelRect bounds = PixelRect.FromRect(area, 1);
        var rows = new List<int>();
        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            if (CountPixels(frame, color, tolerance, bounds.WithY(y).WithHeight(1)) > 0)
                rows.Add(y);
        }
        return rows;
    }

    /// <summary>
    /// Renders a frame, and finds the smallest area with every pixel of <paramref name="color"/>, in device pixels; null
    /// without one.
    /// </summary>
    public PixelRect? RenderAndFind(Color color)
    {
        using WriteableBitmap frame =
            Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was rendered.");
        return Find(frame, color);
    }

    /// <summary>
    /// Finds <paramref name="color"/> as <see cref="RenderAndFind"/> does, in the frame that would come next: after a
    /// layout pass, but without the jobs that wait in the dispatcher, which run after that frame.
    /// </summary>
    public PixelRect? FindInNextFrame(Color color)
    {
        Window.UpdateLayout();
        var size = PixelSize.FromSize(Window.ClientSize, 1);
        using var rendered = new RenderTargetBitmap(size);
        rendered.Render(Window);
        using var frame = new WriteableBitmap(size, rendered.Dpi, rendered.Format, rendered.AlphaFormat);
        using (ILockedFramebuffer buffer = frame.Lock())
            rendered.CopyPixels(new PixelRect(size), buffer.Address, buffer.RowBytes * size.Height, buffer.RowBytes);
        return Find(frame, color);
    }

    private static PixelRect? Find(WriteableBitmap frame, Color color)
    {
        PixelRect all = new(frame.PixelSize);
        int[] rows = [.. Enumerable.Range(0, all.Height).Where(y => Any(new PixelRect(0, y, all.Width, 1)))];
        if (rows is not [int top, ..])
            return null;
        int height = rows[^1] - top + 1;
        int[] columns = [.. Enumerable.Range(0, all.Width).Where(x => Any(new PixelRect(x, top, 1, height)))];
        return new PixelRect(columns[0], top, columns[^1] - columns[0] + 1, height);

        bool Any(PixelRect area) => CountPixels(frame, color, area: area) > 0;
    }

    private static int CountPixels(WriteableBitmap frame, Color color, int tolerance = 8, PixelRect? area = null)
    {
        using ILockedFramebuffer buffer = frame.Lock();
        bool bgra = buffer.Format == PixelFormat.Bgra8888;
        PixelRect bounds = area?.Intersect(new PixelRect(buffer.Size)) ?? new PixelRect(buffer.Size);
        var row = new byte[buffer.RowBytes];
        int count = 0;
        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            Marshal.Copy(buffer.Address + y * buffer.RowBytes, row, 0, row.Length);
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                int i = x * 4;
                (byte r, byte b) = bgra ? (row[i + 2], row[i]) : (row[i], row[i + 2]);
                if (
                    Math.Abs(r - color.R) <= tolerance
                    && Math.Abs(row[i + 1] - color.G) <= tolerance
                    && Math.Abs(b - color.B) <= tolerance
                )
                    count++;
            }
        }
        return count;
    }

    public void Dispose() => Window.Close();
}
