using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;

namespace Darp.CodeEditor.Tests;

/// <summary>The caret, 2 pixels wide and between the characters, as VS Code draws it.</summary>
[Collection(UiFixture.Collection)]
public sealed class CaretLayerTests(UiFixture ui)
{
    /// <summary><c>editorCursor.foreground</c> of the tests' theme.</summary>
    private static readonly Color s_caret = Color.Parse("#0080FF");

    private readonly UiFixture _ui = ui;

    /// <summary>
    /// The caret starts a pixel before the character after it, so that it stands out from that character's box; at the
    /// start of a line there is no room for that. In device pixels it is as wide as VS Code's.
    /// </summary>
    [Theory]
    [InlineData("a(|)", 1, 1, 2)]
    [InlineData("|()", 1, 0, 2)]
    [InlineData("a\n|()", 1, 0, 2)]
    [InlineData("a(|)", 1.25, 1, 2)]
    [InlineData("a(|)", 1.5, 1, 3)]
    [InlineData("a(|)", 2, 1, 4)]
    public Task It_is_two_pixels_wide_and_between_the_characters(
        string marked,
        double scale,
        double before,
        int devicePixels
    ) =>
        _ui.Run(async () =>
        {
            using EditorWindow window = Show(marked);
            window.Window.SetRenderScaling(scale);
            PixelRect caret = await CaretAsync(window);
            Rect character = window.CharacterArea(window.Editor.Selection.Caret);
            caret.X.ShouldBe((int)Math.Round((character.X - before) * scale));
            caret.Width.ShouldBe(devicePixels);
            // As high as the line, to a device pixel.
            ((double)caret.Y).ShouldBe(character.Top * scale, tolerance: 1);
            ((double)caret.Bottom).ShouldBe(character.Bottom * scale, tolerance: 1);
        });

    [Fact]
    public Task It_keeps_its_width_at_the_edges_of_a_scrolled_view() =>
        _ui.Run(async () =>
        {
            using EditorWindow window = Show("|" + new string('a', 500));
            window.Press(Key.End);
            (await CaretAsync(window)).Width.ShouldBe(2);
            window.TextView.HorizontalOffset.ShouldBeGreaterThan(0);

            // Back until the view scrolls with the caret, to its left edge.
            double scrolled = window.TextView.HorizontalOffset;
            while (window.TextView.HorizontalOffset == scrolled)
            {
                window.Press(Key.Left);
                window.Layout();
            }

            PixelRect caret = await CaretAsync(window);
            caret.X.ShouldBe((int)Math.Round(window.CharacterArea(window.Editor.Selection.Caret).X));
            caret.Width.ShouldBe(2);
        });

    /// <summary>A caret that a posted job moves would be a frame late, and take a second frame for each key.</summary>
    [Fact]
    public Task The_frame_that_shows_a_typed_character_has_the_caret_after_it() =>
        _ui.Run(async () =>
        {
            using EditorWindow window = Show("a|b");
            PixelRect before = await CaretAsync(window);

            // Not the headless window's input, which runs the jobs that wait.
            EditorWindow
                .PartOf(window.Editor)
                .TextArea.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "x" });
            PixelRect next = window.FindInNextFrame(s_caret).ShouldNotBeNull();

            window.Editor.Document.ShouldNotBeNull().Text.ShouldBe("axb");
            next.X.ShouldBeGreaterThan(before.X);
            next.ShouldBe(await CaretAsync(window));
        });

    [Fact]
    public Task It_blinks() =>
        _ui.Run(async () =>
        {
            using EditorWindow window = Show("a|b");
            await Wait.UntilAsync(() => window.RenderAndFind(s_caret) is not null);
            await Wait.UntilAsync(() => window.RenderAndFind(s_caret) is null);
            await Wait.UntilAsync(() => window.RenderAndFind(s_caret) is not null);
        });

    [Fact]
    public Task It_shows_in_the_document_that_a_focused_editor_changes_to() =>
        _ui.Run(async () =>
        {
            using EditorWindow window = Show("a|b");
            window.Editor.Document = CodeDocument.Create(CodeLanguage.PlainText, "other");
            await Wait.UntilAsync(() => window.RenderAndFind(s_caret) is not null);

            window.Editor.Document = null;
            window.RenderAndFind(s_caret).ShouldBeNull();
        });

    /// <summary>Without the keyboard there is no caret, but for the place where dragged text would drop.</summary>
    [Fact]
    public Task Without_the_keyboard_it_shows_only_where_dragged_text_would_drop() =>
        _ui.Run(async () =>
        {
            var other = new TextBox();
            CodeEditor editor = Editor("abc");
            editor.Height = 300;
            using var window = new EditorWindow(editor, new StackPanel { Children = { editor, other } });
            await Wait.UntilAsync(() => window.RenderAndFind(s_caret) is not null);
            other.Focus();
            window.RenderAndFind(s_caret).ShouldBeNull();

            using var data = new DataTransfer();
            var item = new DataTransferItem();
            item.Set(DataFormat.Text, "x");
            data.Add(item);
            Rect target = window.CharacterArea(2);
            Point at = target.Center.WithX(target.X + 1);
            window.Window.DragDrop(at, RawDragEventType.DragEnter, data, DragDropEffects.Copy);
            window.Window.DragDrop(at, RawDragEventType.DragOver, data, DragDropEffects.Copy);
            await Wait.UntilAsync(() =>
                window.RenderAndFind(s_caret) is { } caret && caret.X == (int)Math.Round(target.X - 1)
            );

            window.Window.DragDrop(at, RawDragEventType.DragLeave, data, DragDropEffects.Copy);
            window.RenderAndFind(s_caret).ShouldBeNull();
        });

    /// <summary>Where the caret is drawn, once a frame has it.</summary>
    private static async Task<PixelRect> CaretAsync(EditorWindow window)
    {
        PixelRect? caret = null;
        await Wait.UntilAsync(() => (caret = window.RenderAndFind(s_caret)) is not null);
        return caret.ShouldNotBeNull();
    }

    /// <summary>
    /// AvaloniaEdit moves a caret out of a combined character, and ends the selection, when it is asked for the caret's
    /// place: a match that the search bar selects must stay selected.
    /// </summary>
    [Fact]
    public Task Without_the_keyboard_a_selection_that_ends_inside_a_combined_character_stays() =>
        _ui.Run(() =>
        {
            var other = new TextBox();
            CodeEditor editor = Editor("cafe\u0301");
            using var window = new EditorWindow(editor, new StackPanel { Children = { editor, other } });
            other.Focus();

            editor.Selection = new TextSelection(0, 4);
            window.Render();

            editor.Selection.ShouldBe(new TextSelection(0, 4));
        });

    private static EditorWindow Show(string marked)
    {
        (string text, TextSelection selection) = MarkedText.Parse(marked);
        var window = new EditorWindow(Editor(text));
        window.Editor.Selection = selection;
        return window;
    }

    private static CodeEditor Editor(string text) =>
        new()
        {
            Document = CodeDocument.Create(CodeLanguage.PlainText, text),
            ColorTheme = new CodeEditorColorTheme
            {
                Source = new Uri("avares://Darp.CodeEditor.Tests/Themes/marks.json"),
            },
        };
}
