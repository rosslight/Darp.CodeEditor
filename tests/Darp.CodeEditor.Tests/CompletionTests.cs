using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Darp.CodeEditor.Completion;
using Darp.CodeEditor.Editing;
using Darp.CodeEditor.Popups;
using Darp.CodeEditor.Search;

namespace Darp.CodeEditor.Tests;

/// <summary>
/// Completion: how it opens, filters and ranks the server's items, commits them as one step, resolves them, asks again,
/// and ends; in the editor's popup with VS Code's icons, inside the window and in the editor's theme variant.
/// </summary>
[Collection(UiFixture.Collection)]
public sealed class CompletionTests(UiFixture ui)
{
    private readonly UiFixture _ui = ui;

    [Fact]
    public Task Ctrl_Space_opens_the_servers_list() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Math", "Console", "Convert"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x = ");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            window.Editor.Selection = new TextSelection(4);

            // Control also on macOS, where Cmd takes its place for other keys.
            window.Press(Key.Space, KeyModifiers.Control);

            (await WaitForLabelsAsync(window)).ShouldBe(["Console", "Convert", "Math"]);
            (await fake.WaitForAsync("completion ")).ShouldEndWith(" 1 - 4");
        });

    [Fact]
    public Task A_trigger_character_opens_the_list() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Length", "Count"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "items");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            window.Editor.Selection = new TextSelection(5);

            window.Type(".");

            (await WaitForLabelsAsync(window)).ShouldBe(["Count", "Length"]);
            (await fake.WaitForAsync("completion ")).ShouldEndWith(" 2 . 6");
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_trigger_character_typed_while_a_list_shows_asks_again_and_its_list_shows(bool byKey) =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument words = await SetCompletionAsync(server, fake, Items("date", "datetime"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, byKey ? "da" : "");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            if (byKey)
                await OpenAsync(window, 2);
            else
                window.Type("da");
            (await WaitForLabelsAsync(window)).ShouldBe(["date", "datetime"]);
            // The server answers the next request only once released: the word's list, filtered for the dot, has
            // nothing left by then.
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");

            window.Type(".");

            string request = await fake.WaitForAsync("completion ", 2);
            request.ShouldEndWith(" 2 . 3");
            // Meanwhile no rows of the word's list show; asked for by key, "Loading…" says why.
            await ranking.RanAsync();
            await EditorWindow.RunPostedJobsAsync();
            Labels(window).ShouldBeEmpty();
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
            List(window)?.Message.ShouldBe(byKey ? "Loading…" : null);
            using CodeDocument members = await SetCompletionAsync(server, fake, Items("today", "year"));
            using CodeDocument release = await CommandAsync(server, fake, "release-completion", "released completion");
            // Ending completion would cancel the request, and its answer would never show.
            string cancel = $"cancel {Id(request)}";
            await Wait.UntilAsync(() => Labels(window).SequenceEqual(["today", "year"]) || fake.Lines.Contains(cancel));
            fake.Lines.ShouldNotContain(cancel);
            Labels(window).ShouldBe(["today", "year"]);
        });

    [Fact]
    public Task A_commit_character_that_is_also_a_trigger_character_commits_and_then_asks_again() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument words = await SetCompletionAsync(
                server,
                fake,
                new JsonObject
                {
                    ["items"] = new JsonArray(
                        new JsonObject { ["label"] = "date", ["commitCharacters"] = new JsonArray(".") }
                    ),
                }
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            window.Type("da");
            (await WaitForLabelsAsync(window)).ShouldBe(["date"]);
            using CodeDocument members = await SetCompletionAsync(server, fake, Items("today", "year"));

            window.Type(".");

            // As in VS Code: the dot commits the item, goes in, and asks again as a trigger character.
            document.Text.ShouldBe("date.");
            (await fake.WaitForAsync("completion ", 2)).ShouldEndWith(" 2 . 5");
            (await WaitForLabelsAsync(window)).ShouldBe(["today", "year"]);
        });

    [Fact]
    public Task Typing_filters_and_ranks_the_list_on_the_client_with_the_matched_characters_in_bold() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse(
                    """
                    { "items": [
                      { "label": "readConsole", "tags": [1] }, { "label": "Console" },
                      { "label": "Convert", "preselect": true }, { "label": "Math", "deprecated": true },
                      { "label": "Cos", "sortText": "0" } ] }
                    """
                )
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x = ");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            window.Editor.Selection = new TextSelection(4);

            window.Press(Key.Space, KeyModifiers.Control);

            // Before anything is typed: by sort text, then label; the preselected item selected.
            (await WaitForLabelsAsync(window)).ShouldBe(["Cos", "Console", "Convert", "Math", "readConsole"]);
            List(window).ShouldNotBeNull().SelectedIndex.ShouldBe(2);
            // Deprecated by its flag or its tag: struck through.
            window.Render();
            LabelOf(window, "Math").TextDecorations.ShouldBeSameAs(TextDecorations.Strikethrough);
            LabelOf(window, "readConsole").TextDecorations.ShouldBeSameAs(TextDecorations.Strikethrough);
            LabelOf(window, "Console").TextDecorations.ShouldBeNull();

            window.Type("Con");

            // Prefixes first, equal scores in their order, the preselected one selected among the best; "Cos" lacks
            // the "n". The client filters: no other request.
            await WaitForLabelsAsync(window, ["Console", "Convert", "readConsole"]);
            List(window).ShouldNotBeNull().SelectedIndex.ShouldBe(1);
            window.Render();
            RowRuns(window, "readConsole").ShouldBe([("read", false), ("Con", true), ("sole", false)]);
            fake.LinesStartingWith("completion ").Count.ShouldBe(1);
        });

    [Fact]
    public Task Typing_filters_the_list_off_the_UI_thread_and_the_list_shows_the_newest_result() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Console", "Convert", "Math"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await OpenAsync(window, 0);

            TypeAlone(window, "C");
            TypeAlone(window, "o");
            TypeAlone(window, "n");

            // The filter of what was typed last: "C" and "Co" match the same items, but highlight less of them. A filter
            // can end before the keystroke's handler does, so what shows meanwhile is not certain.
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return Labels(window).SequenceEqual(["Console", "Convert"])
                    && LabelOf(window, "Console").Inlines?.OfType<Run>().First().Text == "Con";
            });
        });

    [Fact]
    public Task While_a_filter_runs_a_commit_takes_the_shown_item_if_it_still_matches_and_otherwise_waits_or_types() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Console", "Convert"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "Con");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });

            // "Console" shows selected, and still matches "Cons": Enter commits it at once.
            await OpenAsync(window, 3);
            ranking.Hold();
            TypeAlone(window, "s");
            window.Press(Key.Enter);
            document.Text.ShouldBe("Console");
            await ranking.ReleaseAndWaitAsync();

            // It does not match "Conv": Enter commits what the filter of "Conv" selects, once it has run.
            document.Text = "Con";
            await OpenAsync(window, 3);
            ranking.Hold();
            TypeAlone(window, "v");
            window.Press(Key.Enter);
            document.Text.ShouldBe("Conv");
            ranking.Release();
            await Wait.UntilAsync(() => document.Text == "Convert");

            // A commit character, which the server gives every item, goes in as text then.
            document.Text = "Con";
            await OpenAsync(window, 3);
            ranking.Hold();
            TypeAlone(window, "v");
            TypeAlone(window, ";");
            document.Text.ShouldBe("Conv;");
            await ranking.ReleaseAndWaitAsync();
        });

    [Fact]
    public Task Enter_that_waits_for_a_filter_that_matches_nothing_breaks_the_line() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("println"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            window.Type("pri");
            await WaitForLabelsAsync(window, ["println"]);

            // Typed, and Enter pressed, while the filter of "prizzz" is held: "println" does not match it.
            ranking.Hold();
            window.Type("zzz");
            window.Press(Key.Enter);
            await EditorWindow.RunPostedJobsAsync();

            // Enter waits for that filter: the list still shows, and no line is made yet.
            Labels(window).ShouldBe(["println"]);
            document.Text.ShouldBe("prizzz");
            // Opened by typing, the list ends once that filter has run, and Enter makes its new line then.
            ranking.Release();
            await Wait.UntilAsync(() => List(window) is null);
            document.Text.ShouldBe(NewLines.In("prizzz\n", start: ""));
        });

    [Fact]
    public Task Shift_Enter_that_waits_for_a_filter_that_matches_nothing_breaks_the_line() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("println"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            window.Type("pri");
            await WaitForLabelsAsync(window, ["println"]);

            ranking.Hold();
            window.Type("zzz");
            window.Press(Key.Enter, KeyModifiers.Shift);
            await EditorWindow.RunPostedJobsAsync();
            document.Text.ShouldBe("prizzz");
            ranking.Release();

            await Wait.UntilAsync(() => List(window) is null);
            document.Text.ShouldBe(NewLines.In("prizzz\n", start: ""));
        });

    [Fact]
    public Task Tab_that_waits_for_a_filter_that_matches_nothing_types_its_tab() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("println"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            window.Type("pri");
            await WaitForLabelsAsync(window, ["println"]);

            ranking.Hold();
            window.Type("zzz");
            window.Press(Key.Tab);
            await EditorWindow.RunPostedJobsAsync();
            document.Text.ShouldBe("prizzz");
            ranking.Release();

            await Wait.UntilAsync(() => List(window) is null);
            document.Text.TrimEnd().ShouldBe("prizzz");
            document.Text.Length.ShouldBeGreaterThan("prizzz".Length);
        });

    [Fact]
    public Task Tab_that_waits_for_a_filter_that_matches_nothing_goes_to_the_next_snippet_stop() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument snippet = await SetCompletionAsync(
                server,
                fake,
                Parse("""{ "items": [ { "label": "pair", "insertTextFormat": 2, "insertText": "${1:a} ${2:b}" } ] }""")
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            await OpenAsync(window, 0);
            window.Press(Key.Enter);
            document.Text.ShouldBe("a b");
            using CodeDocument words = await SetCompletionAsync(server, fake, Items("println"));
            // Over the first stop, which is selected.
            window.Type("p");
            await WaitForLabelsAsync(window, ["println"]);

            ranking.Hold();
            window.Type("zzz");
            window.Press(Key.Tab);
            await EditorWindow.RunPostedJobsAsync();
            document.Text.ShouldBe("pzzz b");
            ranking.Release();

            await Wait.UntilAsync(() => List(window) is null);
            document.Text.ShouldBe("pzzz b");
            window.Editor.Selection.ShouldBe(new TextSelection(5, 6));
        });

    [Fact]
    public Task An_accept_by_the_app_that_waits_for_a_filter_that_matches_nothing_does_nothing_more() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("println"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            window.Type("pri");
            await WaitForLabelsAsync(window, ["println"]);

            ranking.Hold();
            window.Type("zzz");
            window.Editor.RunCommand(CodeEditorCommands.AcceptSelectedSuggestion).ShouldBeTrue();
            ranking.Release();

            await Wait.UntilAsync(() => List(window) is null);
            document.Text.ShouldBe("prizzz");
        });

    [Fact]
    public Task Opening_Find_while_an_accept_waits_for_the_filter_ends_completion_and_the_accept() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Console", "Convert"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            var ranking = new HeldScheduler();
            var editor = new CodeEditor { Document = document, BackgroundScheduler = ranking };
            using var window = new EditorWindow(editor);
            window.Type("Con");
            await WaitForLabelsAsync(window);

            // Enter waits for the filter of "Conv", which is held, and then Find takes the keyboard.
            ranking.Hold();
            window.Type("v");
            window.Press(Key.Enter);
            window.Press(Key.F, EditorWindow.Command);

            List(window).ShouldBeNull();
            await ranking.ReleaseAndWaitAsync();
            await EditorWindow.RunPostedJobsAsync();
            document.Text.ShouldBe("Conv");
        });

    [Theory]
    [InlineData(Key.Down, KeyModifiers.Alt)]
    [InlineData(Key.L, KeyModifiers.Control)]
    public Task A_command_that_moves_the_caret_ends_completion(Key key, KeyModifiers modifiers) =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("foo.fooBar"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "foo\nx");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await OpenAsync(window, 3);
            if (modifiers == KeyModifiers.Control)
                modifiers = EditorWindow.Command;

            TextSelection before = window.Editor.Selection;
            window.Press(key, modifiers);

            window.Editor.Selection.ShouldNotBe(before);
            List(window).ShouldBeNull();
            // Enter goes on to the text: the list's item does not go in where the caret went.
            window.Press(Key.Enter);
            document.Text.ShouldNotContain("Bar");
        });

    [Fact]
    public Task Enter_that_waits_for_a_filter_commits_from_a_newer_list_of_the_same_text() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            // Incomplete: typing on asks again.
            using CodeDocument first = await SetCompletionAsync(
                server,
                fake,
                Parse("""{ "isIncomplete": true, "items": [ { "label": "print" } ] }""")
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "pri");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            await OpenAsync(window, 3);
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");
            using CodeDocument second = await SetCompletionAsync(server, fake, Items("prize"));

            // Typed, and Enter pressed, while the filter of "priz" is held: "print" does not match it.
            ranking.Hold();
            window.Type("z");
            window.Press(Key.Enter);
            // The list asked for again for "priz" comes while Enter waits, and its filter is held too.
            using CodeDocument release = await CommandAsync(server, fake, "release-completion", "released completion");
            await Wait.UntilAsync(() => ranking.Held == 2);
            document.Text.ShouldBe("priz");
            ranking.Release();

            await Wait.UntilAsync(() => document.Text == "prize");
        });

    [Fact]
    public Task Enter_that_waits_for_a_filter_breaks_the_line_when_a_newer_list_has_nothing() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            // Incomplete: typing on asks again.
            using CodeDocument first = await SetCompletionAsync(
                server,
                fake,
                Parse("""{ "isIncomplete": true, "items": [ { "label": "print" } ] }""")
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            window.Type("pri");
            await WaitForLabelsAsync(window, ["print"]);
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");
            using CodeDocument second = await SetCompletionAsync(server, fake, Items());

            // Typed, and Enter pressed, while the filter of "priz" is held: "print" does not match it.
            ranking.Hold();
            window.Type("z");
            window.Press(Key.Enter);
            // The list asked for again for "priz" has nothing: completion, opened by typing, ends, and Enter goes on.
            using CodeDocument release = await CommandAsync(server, fake, "release-completion", "released completion");
            await Wait.UntilAsync(() => List(window) is null);
            ranking.Release();

            await Wait.UntilAsync(() => document.Text == NewLines.In("priz\n", start: ""));
        });

    [Fact]
    public Task An_edit_that_leaves_the_caret_drops_the_commit_that_waits_for_a_filter() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Console", "Convert"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "Con");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            await OpenAsync(window, 3);
            // "Console" shows selected and does not match "Conv": Enter waits for the filter of "Conv".
            ranking.Hold();
            TypeAlone(window, "v");
            PressAlone(window, Key.Enter);

            // As code replaces the "v" with an "s": the caret stays where it was.
            document.Replace(new TextRange(3, 1), "s");
            window.Editor.Selection.Caret.ShouldBe(4);

            // The list then shows the filter of "Cons", and nothing is committed.
            await ranking.ReleaseAndWaitAsync();
            await Wait.UntilAsync(() => document.Text != "Cons" || Labels(window).SequenceEqual(["Console"]));
            document.Text.ShouldBe("Cons");
        });

    [Fact]
    public Task An_edit_by_another_editor_of_the_document_drops_the_commit_that_waits_for_a_filter() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Console", "Convert"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "Con\nx");
            var ranking = new HeldScheduler();
            var editor = new CodeEditor { Document = document, BackgroundScheduler = ranking };
            var other = new CodeEditor { Document = document };
            Grid.SetColumn(other, 1);
            using var window = new EditorWindow(
                editor,
                new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Children = { editor, other } }
            );
            await OpenAsync(window, 3);
            ranking.Hold();
            TypeAlone(window, "v");
            PressAlone(window, Key.Enter);

            // The other editor types on the next line, without taking the keyboard focus.
            other.Selection = new TextSelection(document.Text.Length);
            TextArea otherTextArea = EditorWindow.PartOf(other).TextArea;
            otherTextArea.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "y" });
            document.Text.ShouldBe("Conv\nxy");

            await ranking.ReleaseAndWaitAsync();
            await Wait.UntilAsync(() => document.Text != "Conv\nxy" || Labels(window).SequenceEqual(["Convert"]));
            document.Text.ShouldBe("Conv\nxy");
        });

    [Fact]
    public Task An_edit_that_starts_far_before_the_caret_costs_the_UI_thread_only_what_matching_reads() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer("--no-diagnostics");
            await using var server = new LanguageServer(fake.Options);
            // A line of two million characters, and an item whose edit starts at its start: its typed text is the line.
            const int length = 2_000_000;
            string label = "w" + new string('a', 300);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                new JsonObject
                {
                    ["items"] = new JsonArray(
                        new JsonObject
                        {
                            ["label"] = label,
                            ["textEdit"] = new JsonObject
                            {
                                ["range"] = new JsonObject
                                {
                                    ["start"] = new JsonObject { ["line"] = 0, ["character"] = 0 },
                                    ["end"] = new JsonObject { ["line"] = 0, ["character"] = length },
                                },
                                ["newText"] = "word",
                            },
                        }
                    ),
                }
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "w" + new string('a', length));
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await OpenAsync(window, length);

            // End moves the caret on in the line's collapsed tail, and the list filters again; Enter, while that filter
            // runs, checks the item against the text typed.
            long before = GC.GetAllocatedBytesForCurrentThread();
            PressAlone(window, Key.End);
            long moving = GC.GetAllocatedBytesForCurrentThread() - before;
            window.Editor.Selection.ShouldBe(new TextSelection(length + 1));
            before = GC.GetAllocatedBytesForCurrentThread();
            PressAlone(window, Key.Enter);
            long committing = GC.GetAllocatedBytesForCurrentThread() - before;

            // The edit would go over the line's hidden tail, which the editor does not edit: nothing goes in.
            document.Text.Length.ShouldBe(length + 1);
            // A copy of the line takes two bytes a character, 4 MB; what matching reads, a few hundred bytes.
            moving.ShouldBeLessThan(1_000_000);
            committing.ShouldBeLessThan(length);
        });

    [Fact]
    public Task The_word_an_item_without_an_edit_replaces_reaches_back_1000_characters() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer("--no-diagnostics");
            await using var server = new LanguageServer(fake.Options);
            string label = new string('a', 200) + "bc";
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items(label));
            // A word of two million characters: as a hovered word, it reaches back from the caret 1,000 of them. The
            // caret is in the part of the line that the editor shows and edits.
            const int length = 2_000_000;
            const int caret = 2_500;
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, new string('a', length));
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await OpenAsync(window, caret);

            window.Press(Key.Enter);

            document.Text.ShouldBe(new string('a', caret - 1_000) + label + new string('a', length - caret));
        });

    [Fact]
    public Task A_read_only_editor_neither_completes_nor_commits() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("alpha"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "a");
            var editor = new CodeEditor { Document = document };
            using var window = new EditorWindow(editor);
            await OpenAsync(window, 1);

            editor.IsReadOnly = true;

            List(window).ShouldBeNull();
            window.Press(Key.Tab);
            window.Press(Key.Space, KeyModifiers.Control);
            await BarrierAsync(server, fake);
            window.Render();
            List(window).ShouldBeNull();
            document.Text.ShouldBe("a");
            fake.LinesStartingWith("completion ").Count.ShouldBe(1);
        });

    [Fact]
    public Task Enter_Tab_a_click_and_commit_characters_commit_as_one_step_that_the_user_undoes() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            // "Write" commits with "(", "WriteLine" with the server's ";".
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse(
                    """
                    { "items": [ { "label": "WriteLine", "insertText": "WriteLine()" },
                                 { "label": "Write", "commitCharacters": ["("] } ] }
                    """
                )
            );
            const string text = "Console.Wr";
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, text);
            using var window = new EditorWindow(new CodeEditor { Document = document });

            await OpenAsync(window, 10);
            window.Press(Key.Enter);
            document.Text.ShouldBe("Console.Write");
            window.Editor.Selection.Caret.ShouldBe(13);
            document.Undo();
            document.Text.ShouldBe(text);

            await OpenAsync(window, 10);
            window.Press(Key.Down);
            window.Press(Key.Tab);
            document.Text.ShouldBe("Console.WriteLine()");
            document.Undo();
            document.Text.ShouldBe(text);

            await OpenAsync(window, 10);
            window.Click(RowCenter(window, 1), MouseButton.Left);
            document.Text.ShouldBe("Console.WriteLine()");
            document.Undo();

            // Its own commit character commits "Write", and then goes in.
            await OpenAsync(window, 10);
            window.Type("(");
            document.Text.ShouldBe("Console.Write(");
            document.Undo();
            document.Text.ShouldBe("Console.Write");
            document.Undo();
            document.Text.ShouldBe(text);

            // The server's commit character commits "WriteLine", which names none of its own.
            await OpenAsync(window, 10);
            window.Press(Key.Down);
            window.Type(";");
            document.Text.ShouldBe("Console.WriteLine();");
            document.Undo();
            document.Undo();
            document.Text.ShouldBe(text);

            // But not "Write", whose own replace the server's: the list closes, as nothing matches any more.
            await OpenAsync(window, 10);
            window.Type(";");
            document.Text.ShouldBe("Console.Wr;");
            await Wait.UntilAsync(() => List(window) is null);
        });

    [Fact]
    public Task A_commit_character_that_ends_the_items_text_goes_in_once() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            // A named argument, whose colon also commits it.
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse(
                    """
                    { "items": [ { "label": "amount:", "filterText": "amount", "insertText": "amount:",
                                   "commitCharacters": [":"] } ] }
                    """
                )
            );
            const string text = "Report(amo";
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, text);
            using var window = new EditorWindow(new CodeEditor { Document = document });

            await OpenAsync(window, 10);
            window.Type(":");
            document.Text.ShouldBe("Report(amount:");
            window.Editor.Selection.Caret.ShouldBe(14);
            document.Undo();
            document.Text.ShouldBe(text);

            await OpenAsync(window, 10);
            window.Press(Key.Enter);
            document.Text.ShouldBe("Report(amount:");

            // With a colon after the word, the item's edit goes over it, so that one stays.
            using CodeDocument followed = await SetCompletionAsync(
                server,
                fake,
                Parse(
                    """
                    { "items": [ { "label": "amount:", "filterText": "amount", "commitCharacters": [":"],
                      "textEdit": { "range": { "start": { "line": 0, "character": 7 }, "end": { "line": 0, "character": 12 } },
                                    "newText": "amount:" } } ] }
                    """
                )
            );
            const string spaced = "Report(amo : 3)";
            document.Text = spaced;
            await OpenAsync(window, 10);
            window.Type(":");
            document.Text.ShouldBe("Report(amount: 3)");
            window.Editor.Selection.Caret.ShouldBe(14);
            document.Undo();
            document.Text.ShouldBe(spaced);

            await OpenAsync(window, 10);
            window.Press(Key.Enter);
            document.Text.ShouldBe("Report(amount: 3)");
            window.Editor.Selection.Caret.ShouldBe(14);
        });

    [Fact]
    public Task A_parenthesis_that_commits_a_call_goes_in_once_and_the_calls_command_opens_signature_help() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, CallItems());
            CodeLanguage pairs = await PairsAsync();
            using CodeDocument document = server.CreateDocument(pairs, "ca");
            using var window = new EditorWindow(new CodeEditor { Document = document });

            await OpenAsync(window, 2);
            window.Type("(");

            // Neither typed again nor closed again.
            document.Text.ShouldBe("call()");
            window.Editor.Selection.ShouldBe(new TextSelection(5));
            // Asked for by the item's command, as by its key: no "(" was typed.
            (await fake.WaitForAsync("signatureHelp ")).ShouldEndWith(" 1 - False - 5");
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return PopupFrames.Find(window, "SignatureHelp") is not null;
            });
            document.Undo();
            document.Text.ShouldBe("ca");

            // A call without parameters, with the caret after its parentheses.
            document.Text = "re";
            await OpenAsync(window, 2);
            window.Type("(");
            document.Text.ShouldBe("reset()");
            window.Editor.Selection.ShouldBe(new TextSelection(7));
        });

    [Fact]
    public Task A_call_that_names_its_type_arguments_takes_them_first_and_then_its_arguments() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse(
                    """
                    { "items": [
                      { "label": "make<>", "filterText": "make", "insertText": "make<$1>($0)",
                        "insertTextFormat": 2, "commitCharacters": ["<"],
                        "command": { "title": "Trigger Parameter Hints", "command": "editor.action.triggerParameterHints" } },
                      { "label": "none<>", "filterText": "none", "insertText": "none<$1>()$0",
                        "insertTextFormat": 2, "commitCharacters": ["<"] } ] }
                    """
                )
            );
            // As C#'s, whose "<" and ">" only surround.
            var angles = new CodeLanguage(
                "angles",
                configuration: new Uri("avares://Darp.CodeEditor.Tests/Languages/angles.language-configuration.json")
            );
            await angles.Loaded;
            using CodeDocument document = server.CreateDocument(angles, "ma");
            using var window = new EditorWindow(new CodeEditor { Document = document });

            await OpenAsync(window, 2);
            window.Type("<");
            document.Text.ShouldBe("make<>()");
            window.Editor.Selection.ShouldBe(new TextSelection(5));

            window.Type("T");
            window.Press(Key.Tab);
            window.Editor.Selection.ShouldBe(new TextSelection(8));
            // The parentheses step over as those of a call without type arguments.
            window.Type("1)");
            document.Text.ShouldBe("make<T>(1)");
            window.Editor.Selection.ShouldBe(new TextSelection(10));

            // Typed, ">" steps over the closing one, on to the arguments, as Tab does.
            document.Text = "ma";
            await OpenAsync(window, 2);
            window.Type("<T>");
            document.Text.ShouldBe("make<T>()");
            window.Editor.Selection.ShouldBe(new TextSelection(8));
            window.Type("1)");
            document.Text.ShouldBe("make<T>(1)");

            // Without arguments, on past the parentheses.
            document.Text = "no";
            await OpenAsync(window, 2);
            window.Type("<T>");
            document.Text.ShouldBe("none<T>()");
            window.Editor.Selection.ShouldBe(new TextSelection(9));
        });

    [Fact]
    public Task A_calls_parentheses_step_over_and_delete_as_a_pair_that_the_editor_closed() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, CallItems());
            CodeLanguage pairs = await PairsAsync();
            using CodeDocument document = server.CreateDocument(pairs, "ca");
            using var window = new EditorWindow(new CodeEditor { Document = document });

            await OpenAsync(window, 2);
            window.Press(Key.Enter);
            window.Type("1)");
            document.Text.ShouldBe("call(1)");
            window.Editor.Selection.ShouldBe(new TextSelection(7));

            document.Text = "ca";
            await OpenAsync(window, 2);
            window.Press(Key.Enter);
            window.Press(Key.Back);
            document.Text.ShouldBe("call");
        });

    [Fact]
    public Task A_commit_character_that_goes_in_after_the_item_is_part_of_the_commit_that_its_resolve_finishes() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            // A method from a namespace that the document does not import, without parentheses of its own.
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse(
                    """
                    { "items": [ { "label": "call", "commitCharacters": ["("],
                      "command": { "title": "Trigger Parameter Hints", "command": "editor.action.triggerParameterHints" },
                      "data": { "additionalTextEdits": [
                        { "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 0 } },
                          "newText": "using System;\n" } ] } } ] }
                    """
                )
            );
            CodeLanguage pairs = await PairsAsync();
            using CodeDocument document = server.CreateDocument(pairs, "ca");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            // Signature help that the item's command asks for, rather than the typed "(" or an edit.
            // The using goes in with the document's line break.
            string imported = "using System;" + document.LineBreak;
            IReadOnlyList<string> Invoked() =>
                [.. fake.LinesStartingWith("signatureHelp ").Where(line => line.Split(' ')[2] == "1")];

            using (await CommandAsync(server, fake, "hold-resolve", "holding resolve"))
            {
                await OpenAsync(window, 2);
                await fake.WaitForAsync("resolve ");
                window.Type("(");
                document.Text.ShouldBe("call()");
            }
            using (await CommandAsync(server, fake, "release-resolve", "released resolve"))
            {
                await Wait.UntilAsync(() => Invoked().Count == 1);
                Invoked()[0].ShouldEndWith($" {imported.Length + 5}");
                document.Text.ShouldBe(imported + "call()");
                // The using joins the commit's last step, its commit character's.
                document.Undo();
                document.Text.ShouldBe("call");
            }

            // Typed on after the commit character: the using takes a step of its own, and the command does not run.
            document.Text = "ca";
            using (await CommandAsync(server, fake, "hold-resolve", "holding resolve", 2))
            {
                await OpenAsync(window, 2);
                await fake.WaitForAsync("resolve ", 2);
                window.Type("(1");
                document.Text.ShouldBe("call(1)");
            }
            using (await CommandAsync(server, fake, "release-resolve", "released resolve", 2))
            {
                await Wait.UntilAsync(() => document.Text == imported + "call(1)");
                await BarrierAsync(server, fake);
                Invoked().Count.ShouldBe(1);
                document.Undo();
                document.Text.ShouldBe("call(1)");
            }
        });

    [Fact]
    public Task Edits_replace_their_range_also_with_what_was_typed_since_and_an_insert_replace_edit_inserts_or_replaces() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "log.wriXYZ");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            using (
                await SetCompletionAsync(
                    server,
                    fake,
                    Parse(
                        """
                        { "items": [
                          { "label": "write", "textEdit": { "range": { "start": { "line": 0, "character": 4 },
                            "end": { "line": 0, "character": 7 } }, "newText": "write" } },
                          { "label": "writeAll", "textEdit": {
                            "insert": { "start": { "line": 0, "character": 4 }, "end": { "line": 0, "character": 7 } },
                            "replace": { "start": { "line": 0, "character": 4 }, "end": { "line": 0, "character": 10 } },
                            "newText": "writeAll" } } ] }
                        """
                    )
                )
            )
            {
                await OpenAsync(window, 7);
                window.Press(Key.Enter);
                document.Text.ShouldBe("log.writeXYZ");
                document.Undo();
                // A text edit's range is also what replacing goes over.
                await OpenAsync(window, 7);
                window.Press(Key.Tab);
                document.Text.ShouldBe("log.writeXYZ");
                document.Undo();

                // An insert and replace edit: Enter inserts over its insert range, Tab replaces its replace range.
                await OpenAsync(window, 7);
                window.Press(Key.Down);
                window.Press(Key.Enter);
                document.Text.ShouldBe("log.writeAllXYZ");
                document.Undo();
                await OpenAsync(window, 7);
                window.Press(Key.Down);
                window.Press(Key.Tab);
                document.Text.ShouldBe("log.writeAll");
                window.Editor.Selection.ShouldBe(new TextSelection(12));
            }

            document.Text = "log.w";
            using (
                await SetCompletionAsync(
                    server,
                    fake,
                    Parse(
                        """
                        { "items": [ { "label": "write", "textEdit": { "range": { "start": { "line": 0, "character": 4 },
                          "end": { "line": 0, "character": 5 } }, "newText": "write" } } ] }
                        """
                    )
                )
            )
            {
                await OpenAsync(window, 5);
                window.Type("ri");
                window.Press(Key.Enter);
                document.Text.ShouldBe("log.write");
            }
        });

    [Fact]
    public Task Enter_inserts_before_the_rest_of_the_word_and_Tab_and_Shift_Enter_replace_it() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("println"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "print");
            using var window = new EditorWindow(new CodeEditor { Document = document });

            // Inside a word, Enter inserts and keeps the rest of the word.
            await OpenAsync(window, 3);
            window.Press(Key.Enter);
            document.Text.ShouldBe("printlnnt");
            window.Editor.Selection.ShouldBe(new TextSelection(7));
            document.Undo();

            // Tab replaces the rest of the word, and so does Shift+Enter, also after typing on.
            await OpenAsync(window, 3);
            window.Press(Key.Tab);
            document.Text.ShouldBe("println");
            window.Editor.Selection.ShouldBe(new TextSelection(7));
            document.Text = "print";
            await OpenAsync(window, 3);
            window.Type("n");
            await WaitForLabelsAsync(window, ["println"]);
            window.Press(Key.Enter, KeyModifiers.Shift);
            document.Text.ShouldBe("println");

            // At a word's end, both do the same.
            document.Text = "pri";
            await OpenAsync(window, 3);
            window.Press(Key.Enter);
            document.Text.ShouldBe("println");
            document.Text = "pri";
            await OpenAsync(window, 3);
            window.Press(Key.Tab);
            document.Text.ShouldBe("println");

            // Without a list, the keys go on: Enter makes a new line, and Tab indents.
            window.Press(Key.Enter);
            window.Press(Key.Tab);
            string newLine = NewLines.In("println\n", start: "pri");
            document.Text.ShouldStartWith(newLine);
            document.Text.Length.ShouldBeGreaterThan(newLine.Length);
            document.Text.Trim().ShouldBe("println");
        });

    [Fact]
    public Task A_commit_whose_text_would_touch_protected_text_does_not_go_in() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("println"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "printXYZ");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            // The word's end, "XYZ", is protected; the caret, inside the word, can insert.
            TextArea textArea = EditorWindow.PartOf(window.Editor).TextArea;
            var protectedText = new TextSegmentReadOnlySectionProvider<TextSegment>(textArea.Document);
            protectedText.Segments.Add(new TextSegment { StartOffset = 5, Length = 3 });
            textArea.ReadOnlySectionProvider = protectedText;

            // Replacing goes over the whole word, into the protected text: nothing goes in.
            await OpenAsync(window, 3);
            window.Press(Key.Tab);
            document.Text.ShouldBe("printXYZ");
            // Inserting goes over the word up to the caret only.
            await OpenAsync(window, 3);
            window.Press(Key.Enter);
            document.Text.ShouldBe("printlnntXYZ");
        });

    [Fact]
    public Task Replacing_goes_over_the_rest_of_the_word_as_the_edits_since_left_it_and_no_further() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("println"));
            const string text = "print + tail";
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, text);
            using var window = new EditorWindow(new CodeEditor { Document = document });

            // The rest of the word is deleted after the caret, as by another editor: nothing after it is replaced.
            await OpenAsync(window, 3);
            document.Replace(new TextRange(3, 2), "");
            window.Editor.Selection.Caret.ShouldBe(3);
            window.Press(Key.Tab);
            document.Text.ShouldBe("println + tail");

            // The caret moved on into the word: the replacement still ends with it.
            document.Text = text;
            await OpenAsync(window, 3);
            window.Press(Key.Right);
            window.Press(Key.Tab);
            document.Text.ShouldBe("println + tail");

            // Typed into the rest of the word, the text goes with it.
            document.Text = text;
            await OpenAsync(window, 3);
            document.Replace(new TextRange(4, 0), "xx");
            window.Press(Key.Tab);
            document.Text.ShouldBe("println + tail");
        });

    [Fact]
    public Task Replacing_does_not_go_into_a_long_lines_hidden_tail() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("println"));
            // A line of 3,500 characters whose last word starts before its hidden tail and ends in it.
            string head = new string('a', VisibleText.LineLimit - 10) + " ";
            string text = head + "pri" + new string('x', 3_500 - head.Length - 3);
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, text);
            using var window = new EditorWindow(new CodeEditor { Document = document });
            int caret = head.Length + 3;

            // Replacing goes over the rest of the word, into the tail: nothing goes in.
            await OpenAsync(window, caret);
            window.Press(Key.Tab);
            document.Text.ShouldBe(text);
            // Inserting goes over the word up to the caret only.
            await OpenAsync(window, caret);
            window.Press(Key.Enter);
            document.Text.ShouldBe(head + "println" + text[caret..]);
        });

    [Theory]
    // Right after the lone CR, which it would take along as a line break of its own: it goes in as it was.
    [InlineData(
        """[ { "range": { "start": { "line": 2, "character": 0 }, "end": { "line": 2, "character": 0 } }, "newText": "\nc" } ]""",
        "a\n\r\ncb\nprintln"
    )]
    // One of two would delete the CR: neither goes in, as VS Code applies them together.
    [InlineData(
        """
            [ { "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 0 } }, "newText": "x" },
              { "range": { "start": { "line": 1, "character": 0 }, "end": { "line": 2, "character": 0 } }, "newText": "" } ]
            """,
        "a\n\rb\nprintln"
    )]
    public Task Additional_edits_that_read_only_text_stops_leave_the_items_own_text_to_go_in(
        string additional,
        string expected
    ) =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            var item = new JsonObject { ["label"] = "println", ["additionalTextEdits"] = Parse(additional) };
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                new JsonObject { ["items"] = new JsonArray(item) }
            );
            // A document of LF line breaks, with a protected lone CR.
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "a\n\rb\npr");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            TextArea textArea = EditorWindow.PartOf(window.Editor).TextArea;
            var protectedText = new TextSegmentReadOnlySectionProvider<TextSegment>(textArea.Document);
            protectedText.Segments.Add(new TextSegment { StartOffset = 2, Length = 1 });
            textArea.ReadOnlySectionProvider = protectedText;

            await OpenAsync(window, document.Text.Length);
            window.Press(Key.Enter);

            document.Text.ShouldBe(expected);
        });

    [Fact]
    public Task A_commit_that_does_not_go_in_cancels_the_resolve_that_would_bring_its_additional_edits() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, ItemWithImport());
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x\nConXYZ");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            TextArea textArea = EditorWindow.PartOf(window.Editor).TextArea;
            var protectedText = new TextSegmentReadOnlySectionProvider<TextSegment>(textArea.Document);
            protectedText.Segments.Add(new TextSegment { StartOffset = 5, Length = 3 });
            textArea.ReadOnlySectionProvider = protectedText;
            using CodeDocument hold = await CommandAsync(server, fake, "hold-resolve", "holding resolve");

            await OpenAsync(window, 5);
            string resolve = Id(await fake.WaitForAsync("resolve "));
            // Replacing goes over the protected "XYZ": nothing goes in, and the resolve ends.
            window.Press(Key.Tab);

            document.Text.ShouldBe("x\nConXYZ");
            // Before what the client sends next: the client itself would cancel it only at its hang limit.
            window.Press(Key.Space, KeyModifiers.Control);
            await fake.WaitForAsync("completion ", 2);
            fake.Lines.ShouldContain($"cancel {resolve}");
        });

    [Fact]
    public Task An_edit_before_where_completion_was_asked_asks_again_so_that_the_commit_replaces_the_word() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Console"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "\n Co");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await OpenAsync(window, 4);

            // As another editor of the document types on the line before: the caret stays on its line and column.
            document.Replace(new TextRange(0, 0), "x");

            (await fake.WaitForAsync("completion ", 2)).ShouldEndWith(" 1 - 5");
            (await WaitForLabelsAsync(window)).ShouldBe(["Console"]);
            window.Press(Key.Enter);
            document.Text.ShouldBe("x\n Console");
        });

    [Fact]
    public Task The_selected_items_detail_and_documentation_show_beside_the_list_once_resolved() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse(
                    """
                    { "items": [
                      { "label": "Console", "kind": 7, "data": { "detail": "class System.Console",
                        "documentation": { "kind": "markdown", "value": "Represents **the console**." } } },
                      { "label": "Convert", "kind": 7, "data": { "detail": "class System.Convert" } } ] }
                    """
                )
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "Co");
            using var window = new EditorWindow(new CodeEditor { Document = document });

            await OpenAsync(window, 2);

            await Wait.UntilAsync(() => DetailTexts(window).Contains("class System.Console"));
            DetailTexts(window).ShouldContain("Represents the console.");
            Details(window)
                .ShouldNotBeNull()
                .GetVisualDescendants()
                .OfType<TextBlock>()
                .SelectMany(t => t.Inlines?.OfType<Run>() ?? [])
                .ShouldContain(run => run.Text == "the console" && run.FontWeight == FontWeight.Bold);
            window.Press(Key.Down);
            await Wait.UntilAsync(() => DetailTexts(window).Contains("class System.Convert"));
            // The code keeps the editor's foreground, also where its grammar gives no color.
            window.RenderAndCountPixels(Colors.Black, BoundsInWindow(Details(window)!)).ShouldBeGreaterThan(20);
            fake.LinesStartingWith("resolve ").Select(l => l.Split(' ')[^1]).ShouldBe(["Console", "Convert"]);
        });

    [Fact]
    public Task Selecting_an_item_whose_resolve_is_done_cancels_the_resolve_of_the_one_left() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse(
                    """
                    { "items": [ { "label": "alpha", "data": { "detail": "the alpha" } },
                                 { "label": "beta", "data": { "detail": "the beta" } } ] }
                    """
                )
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await OpenAsync(window, 0);
            await Wait.UntilAsync(() => DetailTexts(window).Contains("the alpha"));
            using CodeDocument hold = await CommandAsync(server, fake, "hold-resolve", "holding resolve");
            window.Press(Key.Down);
            string beta = Id(await fake.WaitForAsync("resolve ", 2));

            // Back to "alpha", resolved already.
            window.Press(Key.Up);

            await BarrierAsync(server, fake);
            fake.Lines.ShouldContain($"cancel {beta}");
            DetailTexts(window).ShouldContain("the alpha");
        });

    [Theory]
    [InlineData(420, "below")]
    [InlineData(720, "beside, narrower")]
    [InlineData(900, "beside")]
    public Task The_details_fit_beside_the_list_where_there_is_room_and_below_it_otherwise(int width, string where) =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            string documentation = string.Join(" ", Enumerable.Repeat("Writes the **value** to the output.", 12));
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                new JsonObject
                {
                    ["items"] = new JsonArray(
                        new JsonObject
                        {
                            ["label"] = "WriteLine",
                            ["data"] = new JsonObject
                            {
                                ["detail"] = "void Console.WriteLine(string value)",
                                ["documentation"] = new JsonObject { ["kind"] = "markdown", ["value"] = documentation },
                            },
                        }
                    ),
                }
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "    Wr");
            using var window = new EditorWindow(new CodeEditor { Document = document }, width: width, height: 500);

            await OpenAsync(window, 6);
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return DetailTexts(window).Contains("void Console.WriteLine(string value)");
            });

            Rect list = BoundsInWindow(Flyout(window).ShouldNotBeNull());
            Rect details = BoundsInWindow(Details(window).ShouldNotBeNull());
            var client = new Rect(window.Window.ClientSize);
            client.Contains(list).ShouldBeTrue($"{list} in {client}");
            client.Contains(details).ShouldBeTrue($"{details} in {client}");
            // The documentation wraps to the width the details have, and scrolls where it is taller.
            foreach (TextBlock text in Details(window)!.GetVisualDescendants().OfType<TextBlock>())
            {
                Rect bounds = BoundsInWindow(text);
                (bounds.Left >= details.Left && bounds.Right <= details.Right).ShouldBeTrue($"{bounds} in {details}");
            }
            // The list stays at the word it completes, where the window has room for it: its labels line up with it.
            Point word = window.PointAt(4);
            if (width > CompletionView.DefaultWidth + word.X)
                (list.Left + 1 + CompletionListBox.LabelInset).ShouldBeInRange(word.X - 10, word.X);
            if (where == "below")
            {
                details.Top.ShouldBeGreaterThanOrEqualTo(list.Bottom);
            }
            else
            {
                details.Left.ShouldBeGreaterThanOrEqualTo(list.Right);
                details.Top.ShouldBe(list.Top, tolerance: 1);
            }
        });

    [Fact]
    public Task Details_with_no_room_below_a_list_that_fills_the_window_below_its_line_go_above_the_line() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            var items = new JsonArray(
                new JsonObject
                {
                    ["label"] = "item00",
                    ["detail"] = "the first item",
                    ["documentation"] = "Its documentation, a few words long.",
                }
            );
            foreach (int i in Enumerable.Range(1, 29))
                items.Add((JsonNode)new JsonObject { ["label"] = $"item{i:D2}" });
            using CodeDocument answer = await SetCompletionAsync(server, fake, new JsonObject { ["items"] = items });
            string text = string.Concat(Enumerable.Repeat("\n", 5));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, text);
            // Too narrow for the details beside the list, and too low for the list's twelve rows below the sixth line.
            using var window = new EditorWindow(new CodeEditor { Document = document }, width: 500, height: 230);

            await OpenAsync(window, text.Length);
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return DetailTexts(window).Contains("the first item");
            });

            Rect list = BoundsInWindow(Flyout(window).ShouldNotBeNull());
            Rect details = BoundsInWindow(Details(window).ShouldNotBeNull());
            double row = List(window).ShouldNotBeNull().RowHeight;
            new Rect(window.Window.ClientSize).Contains(details).ShouldBeTrue(details.ToString());
            details.Height.ShouldBeGreaterThan(2 * row);
            // Above the line, as the list fills the window below it.
            details.Bottom.ShouldBeLessThanOrEqualTo(list.Top - row + 1);
        });

    [Fact]
    public Task A_long_detail_documentation_and_label_show_only_as_much_as_a_hover() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            string label = "Long" + new string('x', 5_000);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                new JsonObject
                {
                    ["items"] = new JsonArray(
                        new JsonObject
                        {
                            ["label"] = label,
                            ["data"] = new JsonObject
                            {
                                ["detail"] = string.Join("\n", Enumerable.Range(0, 2_000).Select(i => $"line {i}")),
                                ["documentation"] = new JsonObject
                                {
                                    ["kind"] = "markdown",
                                    ["value"] = string.Concat(Enumerable.Repeat("**word** ", 2_000)),
                                },
                            },
                        }
                    ),
                }
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            using var window = new EditorWindow(new CodeEditor { Document = document });

            await OpenAsync(window, 0);
            await Wait.UntilAsync(() => DetailTexts(window).Count > 0);

            // The detail and the documentation share a hover's budget: the detail alone uses up its lines.
            IReadOnlyList<string> details = DetailTexts(window);
            details.Sum(text => text.Length).ShouldBeLessThanOrEqualTo(HoverBudget.MaxCharacters + 1);
            details[0].Split('\n').Length.ShouldBe(HoverBudget.MaxLines);
            details[^1].ShouldEndWith("…");
            // A row shows the start of a long label.
            string shown = LabelOf(window, label).Inlines.ShouldNotBeNull().Text ?? "";
            shown.Length.ShouldBe(257);
            shown.ShouldEndWith("…");
        });

    [Fact]
    public Task Additional_edits_commit_with_the_item_in_one_step() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, ItemWithImport());
            const string text = "x\nCon";
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, text);
            using var window = new EditorWindow(new CodeEditor { Document = document });

            await OpenAsync(window, 5);
            await Wait.UntilAsync(() => DetailTexts(window).Contains("class System.Console"));
            window.Press(Key.Enter);

            document.Text.ShouldBe("using System;\nx\nConsole");
            window.Editor.Selection.Caret.ShouldBe(document.Text.Length);
            document.Undo();
            document.Text.ShouldBe(text);
        });

    [Fact]
    public Task An_items_text_and_additional_edits_go_in_with_the_documents_line_breaks() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse(
                    """
                    { "items": [ { "label": "block", "insertText": "{\n}", "additionalTextEdits": [
                      { "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 0 } },
                        "newText": "using System;\n" } ] } ] }
                    """
                )
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x\r\nbl");
            using var window = new EditorWindow(new CodeEditor { Document = document });

            await OpenAsync(window, document.Text.Length);
            window.Press(Key.Enter);

            document.Text.ShouldBe("using System;\r\nx\r\n{\r\n}");
        });

    /// <summary>Also on a line that ends in another line break than the document's.</summary>
    [Fact]
    public Task A_snippets_lines_go_in_with_the_documents_line_breaks() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse("""{ "items": [ { "label": "pair", "insertTextFormat": 2, "insertText": "${1:a}\n$0" } ] }""")
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x\r\ny\r\npa\nz");
            using var window = new EditorWindow(new CodeEditor { Document = document });

            await OpenAsync(window, 8);
            window.Press(Key.Enter);

            document.Text.ShouldBe("x\r\ny\r\na\r\n\nz");
        });

    [Fact]
    public Task An_incomplete_list_is_asked_for_again_as_the_user_types() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse("""{ "isIncomplete": true, "items": [ { "label": "alpha" }, { "label": "alps" } ] }""")
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            using var window = new EditorWindow(new CodeEditor { Document = document });

            await OpenAsync(window, 0);
            window.Type("a");
            (await fake.WaitForAsync("completion ", 2)).ShouldEndWith(" 3 - 1");
            window.Type("l");
            (await fake.WaitForAsync("completion ", 3)).ShouldEndWith(" 3 - 2");

            (await WaitForLabelsAsync(window)).ShouldBe(["alpha", "alps"]);
        });

    [Fact]
    public Task A_newer_request_and_Escape_cancel_the_request_under_way_and_another_selection_its_resolve() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "slow x");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await StartServingAsync(server, document);

            // The server never answers completion in this document.
            window.Editor.Selection = new TextSelection(6);
            window.Press(Key.Space, KeyModifiers.Control);
            string first = Id(await fake.WaitForAsync("completion "));
            window.Type(".");
            string second = Id(await fake.WaitForAsync("completion ", 2));
            await fake.WaitForAsync($"cancel {first}");
            window.Press(Key.Escape);
            await fake.WaitForAsync($"cancel {second}");
            List(window).ShouldBeNull();

            document.Text = "x";
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("alpha", "beta"));
            using CodeDocument hold = await CommandAsync(server, fake, "hold-resolve", "holding resolve");
            await OpenAsync(window, 0);
            string alpha = Id(await fake.WaitForAsync("resolve "));
            window.Press(Key.Down);
            await fake.WaitForAsync("resolve ", 2);
            await fake.WaitForAsync($"cancel {alpha}");
        });

    [Fact]
    public Task The_document_an_editor_shows_goes_first_as_documents_nobody_shows_ask_nothing_and_left_requests_are_cancelled() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("alpha"));
            string large = string.Concat(Enumerable.Range(0, 5000).Select(i => $"line {i}\n"));
            CodeDocument[] background =
            [
                .. Enumerable.Range(0, 4).Select(_ => server.CreateDocument(CodeLanguage.PlainText, large)),
            ];
            string slowPath = Path.Combine(AppContext.BaseDirectory, "slow.txt");
            string shownPath = Path.Combine(AppContext.BaseDirectory, "shown.txt");
            using CodeDocument slow = server.CreateDocument(CodeLanguage.PlainText, "slow " + large, slowPath);
            using CodeDocument shown = server.CreateDocument(CodeLanguage.PlainText, "a", shownPath);
            var left = new CodeEditor { Document = slow };
            var right = new CodeEditor { Document = shown };
            Grid.SetColumn(right, 1);
            using var window = new EditorWindow(
                left,
                new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Children = { left, right } }
            );

            // The other editor's request is under way, and the server never answers it.
            left.Selection = new TextSelection(4);
            window.Press(Key.Space, KeyModifiers.Control);
            string waiting = Id(await fake.WaitForAsync("completion "));

            right.Focus();
            right.Selection = new TextSelection(1);
            window.Press(Key.Space, KeyModifiers.Control);

            (await WaitForLabelsAsync(window)).ShouldBe(["alpha"]);
            await fake.WaitForAsync($"cancel {waiting}");
            string[] asked = [.. fake.LinesStartingWith("completion ").Select(l => l.Split(' ')[2])];
            asked.ShouldBe([new Uri(slowPath).AbsoluteUri, new Uri(shownPath).AbsoluteUri]);
            foreach (CodeDocument document in background)
                document.Dispose();
        });

    [Fact]
    public Task Icons_take_the_color_themes_symbol_colors_and_VS_Codes_where_it_sets_none() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            // A method and a class, below a third item, so that neither is on the selection's background.
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse(
                    """
                    { "items": [ { "label": "a", "kind": 1 }, { "label": "bMethod", "kind": 2 },
                                 { "label": "cClass", "kind": 7 } ] }
                    """
                )
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            var editor = new CodeEditor { Document = document };
            var scope = new ThemeVariantScope { RequestedThemeVariant = ThemeVariant.Light, Child = editor };
            using var window = new EditorWindow(editor, scope);

            // Light+ sets none: VS Code's light colors.
            await WaitForBackgroundAsync(window, Colors.White);
            await OpenAsync(window, 0);
            IconPixels(window, 1, Color.Parse("#652D90")).ShouldBeGreaterThan(10);
            IconPixels(window, 2, Color.Parse("#D67E00")).ShouldBeGreaterThan(10);
            window.Press(Key.Escape);

            // Dark+ sets none either: VS Code's dark colors.
            scope.RequestedThemeVariant = ThemeVariant.Dark;
            await WaitForBackgroundAsync(window, Color.Parse("#1E1E1E"));
            await OpenAsync(window, 0);
            IconPixels(window, 1, Color.Parse("#B180D7")).ShouldBeGreaterThan(10);
            IconPixels(window, 2, Color.Parse("#EE9D28")).ShouldBeGreaterThan(10);
            window.Press(Key.Escape);

            // A theme with a method color of its own.
            editor.ColorTheme = new CodeEditorColorTheme
            {
                Source = new Uri("avares://Darp.CodeEditor.Tests/Themes/marks.json"),
            };
            await WaitForBackgroundAsync(window, Colors.White);
            await OpenAsync(window, 0);
            IconPixels(window, 1, Color.Parse("#FF0080")).ShouldBeGreaterThan(10);
            IconPixels(window, 2, Color.Parse("#D67E00")).ShouldBeGreaterThan(10);
        });

    [Fact]
    public Task The_list_takes_the_color_theme_of_the_editors_theme_variant_and_stays_inside_the_window() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Items([.. Enumerable.Range(0, 30).Select(i => $"item{i:D2}")])
            );
            string text = string.Concat(Enumerable.Range(0, 8).Select(_ => "\n")) + new string(' ', 40);
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, text);
            var editor = new CodeEditor { Document = document };
            // A dark editor in a light window, near the window's bottom and right edges.
            using var window = new EditorWindow(
                editor,
                new ThemeVariantScope { RequestedThemeVariant = ThemeVariant.Dark, Child = editor },
                width: 420,
                height: 240
            );
            await WaitForBackgroundAsync(window, Color.Parse("#1E1E1E"));

            await OpenAsync(window, text.Length);

            PopupFrame flyout = Flyout(window).ShouldNotBeNull();
            window.Window.ActualThemeVariant.ShouldBe(ThemeVariant.Light);
            flyout.ActualThemeVariant.ShouldBe(ThemeVariant.Dark);
            Color background = flyout.Background.ShouldBeAssignableTo<ISolidColorBrush>()!.Color;
            (0.2126 * background.R + 0.7152 * background.G + 0.0722 * background.B).ShouldBeLessThan(128);
            Rect bounds = BoundsInWindow(flyout);
            window.RenderAndCountPixels(background, bounds).ShouldBeGreaterThan(100);
            new Rect(window.Window.ClientSize).Contains(bounds).ShouldBeTrue($"{bounds} in {window.Window.ClientSize}");
            // No room below the caret's line: above it.
            bounds.Bottom.ShouldBeLessThanOrEqualTo(window.PointAt(text.Length).Y);
        });

    [Fact]
    public Task In_a_scaled_editor_the_list_opens_below_the_words_line_as_the_window_shows_it() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("println"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x\n    pri");
            var editor = new CodeEditor { Document = document };
            using var window = new EditorWindow(
                editor,
                new LayoutTransformControl { LayoutTransform = new ScaleTransform(2, 2), Child = editor }
            );

            await OpenAsync(window, 9);

            Rect list = BoundsInWindow(Flyout(window).ShouldNotBeNull());
            TextView view = window.TextView;
            VisualLine line = view.GetVisualLine(2).ShouldNotBeNull();
            Point lineBottom = view.TranslatePoint(
                    new Point(0, line.VisualTop + line.Height) - view.ScrollOffset,
                    window.Window
                )
                .ShouldNotBeNull();
            list.Top.ShouldBe(lineBottom.Y, tolerance: 1);
            // Its labels line up with the word, as the window shows it.
            (list.Left + 1 + CompletionListBox.LabelInset).ShouldBeInRange(
                window.PointAt(6).X - 10,
                window.PointAt(6).X
            );
        });

    [Fact]
    public Task A_list_with_room_for_fewer_rows_than_its_items_selects_and_pages_among_the_rows_that_fit() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            string[] labels = [.. Enumerable.Range(0, 10).Select(i => $"item{i}")];
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items(labels));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            using var window = new EditorWindow(new CodeEditor { Document = document }, height: 120);
            var inside = new Rect(window.Window.ClientSize);
            await OpenAsync(window, 0);
            CompletionListBox list = List(window).ShouldNotBeNull();
            int rows = list.VisibleRows;
            rows.ShouldBeInRange(2, 9);
            inside.Contains(BoundsInWindow(Flyout(window).ShouldNotBeNull())).ShouldBeTrue();

            // Up wraps to the last item, which scrolls into the rows that show.
            window.Press(Key.Up);
            window.Render();
            list.SelectedIndex.ShouldBe(9);
            Rect last = BoundsInWindow(list.RowOf(9).ShouldNotBeNull());
            inside.Contains(last).ShouldBeTrue(last.ToString());

            // A page is as many rows as show, less one.
            window.Press(Key.PageUp);
            window.Render();
            list.SelectedIndex.ShouldBe(9 - (rows - 1));
            Rect selected = BoundsInWindow(list.RowOf(list.SelectedIndex).ShouldNotBeNull());
            inside.Contains(selected).ShouldBeTrue(selected.ToString());
        });

    [Fact]
    public Task Page_Down_and_Page_Up_go_to_the_edge_of_the_rows_that_show_and_then_a_page_on() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            string[] labels = [.. Enumerable.Range(0, 30).Select(i => $"item{i:D2}")];
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items(labels));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            using var window = new EditorWindow(new CodeEditor { Document = document }, height: 160);
            await OpenAsync(window, 0);
            CompletionListBox list = List(window).ShouldNotBeNull();
            int rows = list.VisibleRows;
            rows.ShouldBeInRange(3, 12);

            // As VS Code's lists: from the second row, Page Down goes to the last row that shows, and then a page on.
            window.Press(Key.Down);
            window.Press(Key.PageDown);
            list.SelectedIndex.ShouldBe(rows - 1);
            list.FirstRow.ShouldBe(0);
            window.Press(Key.PageDown);
            list.SelectedIndex.ShouldBe(2 * rows - 1);
            list.FirstRow.ShouldBe(rows);
            // Page Up goes to the first row that shows, and then a page back.
            window.Press(Key.PageUp);
            list.SelectedIndex.ShouldBe(rows);
            window.Press(Key.PageUp);
            list.SelectedIndex.ShouldBe(0);
            list.FirstRow.ShouldBe(0);
        });

    [Fact]
    public Task Page_Up_with_the_selection_scrolled_out_of_view_goes_a_page_up_from_the_rows_that_show() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Items([.. Enumerable.Range(0, 30).Select(i => $"item{i:D2}")])
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await OpenAsync(window, 0);
            CompletionListBox list = List(window).ShouldNotBeNull();
            int rows = list.VisibleRows;

            // The wheel scrolls to the last rows; the first item stays selected, out of view.
            window.Window.MouseWheel(RowCenter(window, 0), new Vector(0, -10));
            window.Layout();
            list.FirstRow.ShouldBe(30 - rows);
            list.SelectedIndex.ShouldBe(0);

            // As VS Code's lists: a page up from the rows that show, and its first row selected.
            window.Press(Key.PageUp);
            list.SelectedIndex.ShouldBe(30 - 2 * rows);
            list.FirstRow.ShouldBe(30 - 2 * rows);
        });

    [Fact]
    public Task Dragging_the_lists_edges_resizes_it_to_whole_rows_and_it_keeps_that_size() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Items([.. Enumerable.Range(0, 30).Select(i => $"item{i:D2}")])
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await OpenAsync(window, 0);
            CompletionListBox list = List(window).ShouldNotBeNull();
            list.VisibleRows.ShouldBe(12);
            Rect frame = BoundsInWindow(Flyout(window).ShouldNotBeNull());

            // The bottom right corner, a pixel inside the border, 100 pixels and three rows further.
            var corner = new Point(frame.Right - 2, frame.Bottom - 2);
            Point to = corner + new Point(100, 3 * list.RowHeight);
            window.Window.MouseDown(corner, MouseButton.Left);
            window.Window.MouseMove(to);
            window.Window.MouseUp(to, MouseButton.Left);
            window.Layout();

            list.VisibleRows.ShouldBe(15);
            BoundsInWindow(Flyout(window).ShouldNotBeNull()).Width.ShouldBe(frame.Width + 100, tolerance: 1);
            // Asked for again, the list keeps its size.
            window.Press(Key.Escape);
            await OpenAsync(window, 0);
            List(window).ShouldNotBeNull().VisibleRows.ShouldBe(15);
        });

    [Fact]
    public Task A_list_above_its_line_stays_there_while_its_top_edge_shrinks_it_to_fit_below() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Items([.. Enumerable.Range(0, 30).Select(i => $"item{i:D2}")])
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, new string('\n', 8));
            using var window = new EditorWindow(new CodeEditor { Document = document }, width: 420, height: 240);
            // More room above the caret's line than below it, too little on either side for the whole list.
            await OpenAsync(window, 8);
            CompletionListBox list = List(window).ShouldNotBeNull();
            Rect frame = BoundsInWindow(Flyout(window).ShouldNotBeNull());
            double caret = window.PointAt(8).Y;
            frame.Bottom.ShouldBeLessThan(caret);
            // Two rows fit below it.
            (window.Window.ClientSize.Height - caret).ShouldBeGreaterThan(3 * list.RowHeight);

            // The top edge, dragged down to leave two rows, and held there.
            var edge = new Point(frame.Center.X, frame.Top + 2);
            Point to = edge + new Point(0, (list.VisibleRows - 2) * list.RowHeight);
            window.Window.MouseDown(edge, MouseButton.Left);
            window.Window.MouseMove(to);
            window.Layout();

            list.VisibleRows.ShouldBe(2);
            BoundsInWindow(Flyout(window).ShouldNotBeNull()).Bottom.ShouldBeLessThan(caret);
            window.Window.MouseUp(to, MouseButton.Left);
            window.Layout();
            BoundsInWindow(Flyout(window).ShouldNotBeNull()).Bottom.ShouldBeLessThan(caret);
            // Placed again once let go, it takes the side below, where it now fits.
            window.Type("i");
            await Wait.UntilAsync(() =>
            {
                window.Layout();
                return Flyout(window) is { } flyout && BoundsInWindow(flyout).Top > caret;
            });
        });

    [Fact]
    public Task Growing_the_list_at_its_last_row_shows_more_of_its_items_before_it() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Items([.. Enumerable.Range(0, 30).Select(i => $"item{i:D2}")])
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await OpenAsync(window, 0);
            // Up wraps to the last item, at the list's last row.
            window.Press(Key.Up);
            CompletionListBox list = List(window).ShouldNotBeNull();
            Rect frame = BoundsInWindow(Flyout(window).ShouldNotBeNull());

            // The bottom edge, three rows further.
            var edge = new Point(frame.Center.X, frame.Bottom - 2);
            Point to = edge + new Point(0, 3 * list.RowHeight);
            window.Window.MouseDown(edge, MouseButton.Left);
            window.Window.MouseMove(to);
            window.Window.MouseUp(to, MouseButton.Left);
            window.Layout();

            list.VisibleRows.ShouldBe(15);
            list.SelectedIndex.ShouldBe(29);
            list.FirstRow.ShouldBe(15);
            list.RowOf(29).ShouldNotBeNull().Item.ShouldNotBeNull().Item.Label.ShouldBe("item29");
        });

    [Fact]
    public Task Dragging_only_the_lists_side_keeps_its_rows() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            using (await SetCompletionAsync(server, fake, Items("one")))
                await OpenAsync(window, 0);
            Rect frame = BoundsInWindow(Flyout(window).ShouldNotBeNull());

            // The right edge of a list of one row, in the middle of its height.
            var edge = new Point(frame.Right - 2, frame.Center.Y);
            window.Window.MouseDown(edge, MouseButton.Left);
            window.Window.MouseMove(edge + new Point(100, 0));
            window.Window.MouseUp(edge + new Point(100, 0), MouseButton.Left);
            window.Layout();
            window.Press(Key.Escape);

            // Wider, and as many rows as before for a longer list.
            using CodeDocument longer = await SetCompletionAsync(
                server,
                fake,
                Items([.. Enumerable.Range(0, 20).Select(i => $"item{i:D2}")])
            );
            await OpenAsync(window, 0);
            List(window).ShouldNotBeNull().VisibleRows.ShouldBe(CompletionView.DefaultRows);
            BoundsInWindow(Flyout(window).ShouldNotBeNull()).Width.ShouldBe(frame.Width + 100, tolerance: 1);
        });

    [Fact]
    public Task Completion_ends_on_Escape_leaving_the_word_focus_loss_scrolling_and_a_server_change() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Console"));
            string text = "Con\n" + string.Concat(Enumerable.Range(0, 200).Select(i => $"line{i}\n"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, text);
            var button = new Button { Content = "Elsewhere" };
            DockPanel.SetDock(button, Dock.Top);
            var editor = new CodeEditor { Document = document };
            using var window = new EditorWindow(editor, new DockPanel { Children = { button, editor } });

            await OpenAsync(window, 3);
            window.Press(Key.Escape);
            List(window).ShouldBeNull();

            await OpenAsync(window, 3);
            window.Press(Key.Home);
            List(window).ShouldBeNull();

            await OpenAsync(window, 3);
            button.Focus();
            window.Layout();
            List(window).ShouldBeNull();

            editor.Focus();
            await OpenAsync(window, 3);
            editor.ScrollTo(new TextRange(text.Length, 0));
            window.Layout();
            List(window).ShouldBeNull();

            editor.ScrollTo(new TextRange(0, 0));
            window.Layout();
            await OpenAsync(window, 3);
            using CodeDocument crash = server.CreateDocument(FakeServer.Commands, "exit 3");
            await Wait.UntilAsync(() => List(window) is null);
        });

    [Theory]
    [InlineData(Key.Down, 2)]
    [InlineData(Key.PageDown, 2)]
    [InlineData(Key.Up, 0)]
    [InlineData(Key.PageUp, 0)]
    public Task With_one_item_the_keys_that_select_move_the_caret_and_leaving_the_line_ends_completion(
        Key key,
        int line
    ) =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("ZeroDivisionError"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "above\n\nbelow");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            window.Editor.Selection = new TextSelection(6);
            window.Type("Zero");
            await WaitForLabelsAsync(window, ["ZeroDivisionError"]);

            // As in VS Code: selecting needs more than one item, so the key goes on to the text.
            window.Press(key);

            window.Editor.CaretPosition.Line.ShouldBe(line + 1);
            List(window).ShouldBeNull();
            document.Text.ShouldBe("above\nZero\nbelow");
        });

    [Fact]
    public Task Asked_by_key_a_request_that_waits_says_Loading_after_50_ms_until_its_answer_shows() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Math", "Console", "Convert"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x = C");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");
            window.Editor.Selection = new TextSelection(5);

            window.Press(Key.Space, KeyModifiers.Control);

            await fake.WaitForAsync("completion ");
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(49));
            List(window).ShouldBeNull();
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(1));
            List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");
            // What is typed meanwhile filters the answer once it comes.
            window.Type("o");
            List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");
            using CodeDocument release = await CommandAsync(server, fake, "release-completion", "released completion");
            await WaitForLabelsAsync(window, ["Console", "Convert"]);
        });

    [Fact]
    public Task Opened_by_typing_a_request_that_waits_shows_nothing() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Count", "Length"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");

            // A word that typing starts, and a trigger character.
            window.Type("x");
            await fake.WaitForAsync("completion ");
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
            List(window).ShouldBeNull();
            window.Type(".");
            await fake.WaitForAsync("completion ", 2);
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
            List(window).ShouldBeNull();

            using CodeDocument release = await CommandAsync(server, fake, "release-completion", "released completion");
            await WaitForLabelsAsync(window, ["Count", "Length"]);
        });

    [Fact]
    public Task Asked_by_key_moving_back_asks_again_by_key_and_says_Loading_while_nothing_else_shows() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Console", "Convert"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "Conv");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await OpenAsync(window, 4);
            await WaitForLabelsAsync(window, ["Convert"]);
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");

            // The list's positions no longer fit: it closes while completion asks again.
            window.Press(Key.Back);
            await fake.WaitForAsync("completion ", 2);
            List(window).ShouldBeNull();
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
            List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");
            // Asked again once more, it goes on saying so.
            window.Press(Key.Back);
            await fake.WaitForAsync("completion ", 3);
            List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");

            using CodeDocument release = await CommandAsync(server, fake, "release-completion", "released completion");
            await WaitForLabelsAsync(window, ["Console", "Convert"]);
        });

    [Fact]
    public Task Asked_by_key_an_empty_answer_says_No_suggestions_until_completion_ends() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items());
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "one two");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            window.Editor.Selection = new TextSelection(3);

            window.Press(Key.Space, KeyModifiers.Control);

            await Wait.UntilAsync(() => List(window)?.Message == "No suggestions.");
            Labels(window).ShouldBeEmpty();
            // The answer came first: "Loading…" does not take its place once the request would have waited long enough.
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
            List(window).ShouldNotBeNull().Message.ShouldBe("No suggestions.");
            // Typing on in the word and moving on in the line keep it, as for a list, and ask nothing more.
            window.Type("s");
            window.Press(Key.Right);
            await ranking.RanAsync();
            await EditorWindow.RunPostedJobsAsync();
            List(window).ShouldNotBeNull().Message.ShouldBe("No suggestions.");
            await BarrierAsync(server, fake);
            fake.LinesStartingWith("completion ").Count.ShouldBe(1);
            // Escape closes it, and goes no further.
            window.Press(Key.Escape);
            List(window).ShouldBeNull();
        });

    [Fact]
    public Task Asked_by_key_after_No_suggestions_a_word_that_typing_starts_asks_again_and_its_list_shows() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items());
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "one");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            window.Editor.Selection = new TextSelection(3);
            window.Press(Key.Space, KeyModifiers.Control);
            await Wait.UntilAsync(() => List(window)?.Message == "No suggestions.");
            // As a server that has items once it has loaded.
            using CodeDocument loaded = await SetCompletionAsync(server, fake, Items("two", "three"));

            window.Type(" t");

            (await fake.WaitForAsync("completion ", 2)).ShouldEndWith(" 1 - 5");
            await WaitForLabelsAsync(window, ["three", "two"]);
        });

    [Fact]
    public Task Ctrl_Space_while_the_server_starts_says_Loading_and_asks_once_the_server_serves_the_document() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer("--completion-items", "3");
            var time = new ManualTime();
            var release = new ManualResetEventSlim();
            await using var server = new LanguageServer(
                fake.Options with
                {
                    TimeProvider = time,
                    Settings = HoldStart(release),
                }
            );
            try
            {
                using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x = ");
                using var window = new EditorWindow(new CodeEditor { Document = document });
                int notices = 0;
                document.LanguageFeaturesChanged += (_, _) => notices++;
                // The server runs, and the start's settings hold back the document's opening.
                await fake.WaitForAsync("initialized");
                window.Editor.Selection = new TextSelection(4);

                window.Press(Key.Space, KeyModifiers.Control);

                Hovers.Pass(window, time, TimeSpan.FromMilliseconds(49));
                List(window).ShouldBeNull();
                Hovers.Pass(window, time, TimeSpan.FromMilliseconds(1));
                List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");
                // Sent once the server has opened the document, for the position of the key; what was typed since
                // filters the answer.
                window.Type("b");
                release.Set();
                (await fake.WaitForAsync("completion ")).ShouldEndWith(" 1 - 4");
                await WaitForLabelsAsync(window, ["beta1"]);
                // Whether it came before or after the answer, the notice that the server opened the document keeps it.
                await Wait.UntilAsync(() => notices > 0);
                await EditorWindow.RunPostedJobsAsync();
                window.Render();
                Labels(window).ShouldBe(["beta1"]);
            }
            finally
            {
                release.Set();
            }
        });

    [Fact]
    public Task Ctrl_Space_while_the_server_starts_says_No_suggestions_when_the_server_has_no_completion() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer("--no-completion");
            var release = new ManualResetEventSlim();
            await using var server = new LanguageServer(fake.Options with { Settings = HoldStart(release) });
            try
            {
                using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x = ");
                using var window = new EditorWindow(new CodeEditor { Document = document });
                await fake.WaitForAsync("initialized");
                window.Editor.Selection = new TextSelection(4);

                window.Press(Key.Space, KeyModifiers.Control);
                release.Set();

                await Wait.UntilAsync(() => List(window)?.Message == "No suggestions.");
                fake.LinesStartingWith("completion ").ShouldBeEmpty();
            }
            finally
            {
                release.Set();
            }
        });

    [Fact]
    public Task Ctrl_Space_while_the_server_starts_says_No_suggestions_when_the_start_fails() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer("--initialize", "never");
            var time = new ManualTime();
            using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x = ");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await fake.WaitForAsync("initialize ");
            window.Editor.Selection = new TextSelection(4);
            window.Press(Key.Space, KeyModifiers.Control);
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
            List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");

            // A new server has 60 s to answer initialize; then its process ends.
            time.Advance(TimeSpan.FromSeconds(60));

            await Wait.UntilAsync(() => List(window)?.Message == "No suggestions.");
            server.State.ShouldBe(LanguageServerState.Restarting);
        });

    [Fact]
    public Task Ctrl_Space_does_not_apply_without_a_server_nor_once_the_server_stopped_which_ends_its_wait() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer("--initialize", "never");
            var server = new LanguageServer(fake.Options);
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await fake.WaitForAsync("initialize ");
            window.Editor.Selection = new TextSelection(1);
            window.Editor.RunCommand(CodeEditorCommands.TriggerSuggest).ShouldBeTrue();

            server.Dispose();

            await Wait.UntilAsync(() => List(window)?.Message == "No suggestions.");
            window.Press(Key.Escape);
            window.Editor.RunCommand(CodeEditorCommands.TriggerSuggest).ShouldBeFalse();
            window.Editor.Document = CodeDocument.Create(CodeLanguage.PlainText, "x");
            window.Editor.RunCommand(CodeEditorCommands.TriggerSuggest).ShouldBeFalse();
            List(window).ShouldBeNull();
        });

    [Fact]
    public Task Asked_by_key_rows_that_a_filter_hides_after_50_ms_give_way_to_Loading_while_a_request_waits() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("System.Console"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "System.Console");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            await OpenAsync(window, 6);
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");
            // Asked for again for the same word: its row still fits, and shows while the request waits 50 ms.
            window.Editor.RunCommand(CodeEditorCommands.TriggerSuggest).ShouldBeTrue();
            await fake.WaitForAsync("completion ", 2);
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
            Labels(window).ShouldBe(["System.Console"]);

            // Over the dot, into the next word: the filter for it hides the row.
            window.Press(Key.Right);

            await ranking.RanAsync();
            await EditorWindow.RunPostedJobsAsync();
            window.Layout();
            List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");
        });

    [Fact]
    public Task Asked_by_key_rows_of_a_word_left_behind_do_not_stay_while_a_trigger_characters_request_waits() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument words = await SetCompletionAsync(server, fake, Items("date", "datetime"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "da");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            await OpenAsync(window, 2);
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");
            ranking.Hold();

            // "x" comes before the filter for the dot has run: the filter for ".x" runs, in a word of its own.
            TypeAlone(window, ".");
            TypeAlone(window, "x");

            await fake.WaitForAsync("completion ", 2);
            await ranking.ReleaseAndWaitAsync();
            await EditorWindow.RunPostedJobsAsync();
            window.Render();
            Labels(window).ShouldBeEmpty();
            using CodeDocument members = await SetCompletionAsync(server, fake, Items("xmas", "year"));
            using CodeDocument release = await CommandAsync(server, fake, "release-completion", "released completion");
            await WaitForLabelsAsync(window, ["xmas"]);
        });

    [Fact]
    public Task Ctrl_Space_while_the_server_starts_says_Loading_50_ms_after_the_key_also_once_it_asks_the_server() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            var release = new ManualResetEventSlim();
            await using var server = new LanguageServer(
                fake.Options with
                {
                    TimeProvider = time,
                    Settings = HoldStart(release),
                }
            );
            try
            {
                // The server never answers completion in a document with the word "slow".
                using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "slow x");
                using var window = new EditorWindow(new CodeEditor { Document = document });
                await fake.WaitForAsync("initialized");
                window.Editor.Selection = new TextSelection(6);
                window.Press(Key.Space, KeyModifiers.Control);
                Hovers.Pass(window, time, TimeSpan.FromMilliseconds(49));

                release.Set();
                await fake.WaitForAsync("completion ");

                Hovers.Pass(window, time, TimeSpan.FromMilliseconds(1));
                List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");
            }
            finally
            {
                release.Set();
            }
        });

    [Fact]
    public Task Ctrl_Space_during_a_restart_waits_for_the_next_process_though_the_last_ones_end_arrives_later() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer("--initialize", "never");
            var time = new ManualTime();
            using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x = ");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await fake.WaitForAsync("initialize ");
            window.Editor.Selection = new TextSelection(4);
            // The process does not answer initialize within its 60 s, and ends; the server restarts.
            time.Advance(TimeSpan.FromSeconds(60));
            SpinWait
                .SpinUntil(() => server.State == LanguageServerState.Restarting, TimeSpan.FromSeconds(30))
                .ShouldBeTrue();

            // Asked for before the editor has handled the end, which is about the process before.
            window.Editor.RunCommand(CodeEditorCommands.TriggerSuggest).ShouldBeTrue();

            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
            await EditorWindow.RunPostedJobsAsync();
            List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");
        });

    [Fact]
    public Task Ctrl_Space_during_the_start_keeps_No_suggestions_when_its_end_and_the_disposal_arrive_together() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer("--initialize", "never");
            var time = new ManualTime();
            var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x = ");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await fake.WaitForAsync("initialize ");
            window.Editor.Selection = new TextSelection(4);
            window.Press(Key.Space, KeyModifiers.Control);
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));

            // The process ends, and the server is disposed, before the editor has handled either.
            time.Advance(TimeSpan.FromSeconds(60));
            SpinWait
                .SpinUntil(() => server.State == LanguageServerState.Restarting, TimeSpan.FromSeconds(30))
                .ShouldBeTrue();
            server.Dispose();

            await Wait.UntilAsync(() => List(window)?.Message == "No suggestions.");
            await EditorWindow.RunPostedJobsAsync();
            window.Layout();
            List(window).ShouldNotBeNull().Message.ShouldBe("No suggestions.");
        });

    [Fact]
    public Task Asked_by_key_rows_of_the_word_that_a_trigger_character_left_go_also_when_they_still_match() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Items("System.Console", "System.Collections")
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "System");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            await OpenAsync(window, 6);
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");

            window.Type(".");

            await fake.WaitForAsync("completion ", 2);
            await ranking.RanAsync();
            await EditorWindow.RunPostedJobsAsync();
            Labels(window).ShouldBeEmpty();
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
            List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");
        });

    [Fact]
    public Task Loading_moves_to_the_word_of_the_request_that_goes_on_with_its_wait() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            // The server never answers completion in a document with the word "slow".
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "slow identifier");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await StartServingAsync(server, document);
            await OpenLoadingAsync(window, time, 15);
            // The dot cancels the first request, which then never reaches the server if it hasn't yet.
            await fake.WaitForAsync("completion ");
            double before = BoundsInWindow(Flyout(window).ShouldNotBeNull()).X;

            window.Type(".");

            await fake.WaitForAsync("completion ", 2);
            window.Layout();
            List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");
            double moved = BoundsInWindow(Flyout(window).ShouldNotBeNull()).X - before;
            moved.ShouldBe(window.PointAt(16).X - window.PointAt(5).X, tolerance: 1);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_selection_by_Shift_Right_ends_the_list_and_No_suggestions(bool empty) =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, empty ? Items() : Items("food"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "foobar");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            window.Editor.Selection = new TextSelection(3);
            window.Press(Key.Space, KeyModifiers.Control);
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return List(window) is { } list && (empty ? list.Message == "No suggestions." : list.Items.Count > 0);
            });

            window.Press(Key.Right, KeyModifiers.Shift);

            window.Editor.Selection.ShouldBe(new TextSelection(3, 4));
            window.Layout();
            List(window).ShouldBeNull();
        });

    [Fact]
    public Task Ctrl_Space_while_the_server_starts_says_No_suggestions_when_the_process_ends_after_it_asked() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            var release = new ManualResetEventSlim();
            await using var server = new LanguageServer(
                fake.Options with
                {
                    TimeProvider = time,
                    Settings = HoldStart(release),
                }
            );
            try
            {
                // The server never answers completion in a document with the word "slow".
                using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "slow x");
                using var window = new EditorWindow(new CodeEditor { Document = document });
                await fake.WaitForAsync("initialized");
                window.Editor.Selection = new TextSelection(6);
                window.Press(Key.Space, KeyModifiers.Control);
                release.Set();
                await fake.WaitForAsync("completion ");
                Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
                List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");

                using CodeDocument crash = server.CreateDocument(FakeServer.Commands, "exit 3");

                await Wait.UntilAsync(() => List(window)?.Message == "No suggestions.");
                await Wait.UntilAsync(() => server.State == LanguageServerState.Restarting);
                await EditorWindow.RunPostedJobsAsync();
                window.Layout();
                List(window).ShouldNotBeNull().Message.ShouldBe("No suggestions.");
            }
            finally
            {
                release.Set();
            }
        });

    [Fact]
    public Task No_suggestions_of_a_failed_start_stays_when_the_server_is_disposed_later() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer("--initialize", "never");
            var time = new ManualTime();
            var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x = ");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await fake.WaitForAsync("initialize ");
            window.Editor.Selection = new TextSelection(4);
            window.Press(Key.Space, KeyModifiers.Control);
            // A new server has 60 s to answer initialize; then its process ends.
            time.Advance(TimeSpan.FromSeconds(60));
            await Wait.UntilAsync(() => List(window)?.Message == "No suggestions.");
            await Wait.UntilAsync(() => server.State == LanguageServerState.Restarting);
            await EditorWindow.RunPostedJobsAsync();

            server.Dispose();

            await EditorWindow.RunPostedJobsAsync();
            window.Layout();
            List(window).ShouldNotBeNull().Message.ShouldBe("No suggestions.");
        });

    [Fact]
    public Task Enter_while_a_trigger_characters_request_waits_commits_no_row_of_the_word_before() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Items("System.Console", "System.Collections")
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "System");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            await OpenAsync(window, 6);
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");
            ranking.Hold();

            // Enter comes before the filter of the dot has run: both rows still match "System.", but they are left
            // behind, so Enter breaks the line at once.
            TypeAlone(window, ".");
            await fake.WaitForAsync("completion ", 2);
            PressAlone(window, Key.Enter);

            document.Text.ShouldBe("System." + document.LineBreak);
            await ranking.ReleaseAndWaitAsync();
            await EditorWindow.RunPostedJobsAsync();
            document.Text.ShouldBe("System." + document.LineBreak);
        });

    [Fact]
    public Task Asked_by_key_No_suggestions_stays_while_a_word_typed_after_it_asks_again() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items());
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "one");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            window.Editor.Selection = new TextSelection(3);
            window.Press(Key.Space, KeyModifiers.Control);
            await Wait.UntilAsync(() => List(window)?.Message == "No suggestions.");
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");

            window.Type(" t");

            await fake.WaitForAsync("completion ", 2);
            await ranking.RanAsync();
            await EditorWindow.RunPostedJobsAsync();
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
            List(window).ShouldNotBeNull().Message.ShouldBe("No suggestions.");
        });

    [Fact]
    public Task Tab_on_an_item_asked_for_while_the_server_started_replaces_the_word_that_the_server_has() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var release = new ManualResetEventSlim();
            await using var server = new LanguageServer(fake.Options with { Settings = HoldStart(release) });
            try
            {
                // As a server answers at "Con|sole": the item inserts over "Con" and replaces "Console".
                JsonNode items = Parse(
                    """
                    { "items": [ { "label": "Console", "textEdit": { "newText": "Console",
                      "insert": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 3 } },
                      "replace": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 7 } }
                    } } ] }
                    """
                );
                using CodeDocument answer = server.CreateDocument(
                    FakeServer.Commands,
                    $"completion {items.ToJsonString()}"
                );
                using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "Conole.WriteLine()");
                using var window = new EditorWindow(new CodeEditor { Document = document });
                int notices = 0;
                document.LanguageFeaturesChanged += (_, _) => notices++;
                await fake.WaitForAsync("initialized");
                window.Editor.Selection = new TextSelection(3);
                window.Press(Key.Space, KeyModifiers.Control);
                // Typed while the request waits: the server opens the document with it.
                window.Type("s");
                release.Set();
                await WaitForLabelsAsync(window, ["Console"]);
                // Whether it came before or after the answer, the notice that the server opened the document keeps it.
                await Wait.UntilAsync(() => notices > 0);
                await EditorWindow.RunPostedJobsAsync();
                window.Render();
                Labels(window).ShouldBe(["Console"]);

                window.Press(Key.Tab);

                document.Text.ShouldBe("Console.WriteLine()");
            }
            finally
            {
                release.Set();
            }
        });

    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Tab)]
    public Task An_accept_of_rows_that_a_trigger_character_left_commits_no_row_of_the_answer_that_follows(Key key) =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Items("System.Console", "System.Collections")
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "System");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            await OpenAsync(window, 6);
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");
            ranking.Hold();
            TypeAlone(window, ".");
            await fake.WaitForAsync("completion ", 2);

            // The key comes while the request and the filter for the dot wait, and the new answer comes first.
            PressAlone(window, key);
            using CodeDocument members = await SetCompletionAsync(server, fake, Items("Math"));
            using CodeDocument release = await CommandAsync(server, fake, "release-completion", "released completion");
            await Wait.UntilAsync(() => ranking.Held >= 2 || List(window) is null);
            await ranking.ReleaseAndWaitAsync();
            await EditorWindow.RunPostedJobsAsync();

            document.Text.ShouldNotContain("Math");
            if (key == Key.Enter)
                document.Text.ShouldBe("System." + document.LineBreak);
        });

    [Fact]
    public Task A_click_on_a_frozen_row_left_behind_commits_nothing() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("System.Console"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "System.Console");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            await OpenAsync(window, 6);
            window.Type("z");
            await WaitForFrozenAsync(window, "System.Console");
            // Asked for again for the same word, which keeps the frozen row; then over the dot, before the filter for
            // it has run: the row shows, but it is left behind.
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");
            window.Editor.RunCommand(CodeEditorCommands.TriggerSuggest).ShouldBeTrue();
            await fake.WaitForAsync("completion ", 2);
            ranking.Hold();
            window.Press(Key.Right);

            window.Click(RowCenter(window, 0), MouseButton.Left);

            document.Text.ShouldBe("Systemz.Console");
        });

    [Fact]
    public Task Asked_by_key_No_suggestions_stays_while_moving_back_in_the_word_asks_again() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items());
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "one");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            window.Editor.Selection = new TextSelection(3);
            window.Press(Key.Space, KeyModifiers.Control);
            await Wait.UntilAsync(() => List(window)?.Message == "No suggestions.");
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");

            window.Press(Key.Left);

            await fake.WaitForAsync("completion ", 2);
            await ranking.RanAsync();
            await EditorWindow.RunPostedJobsAsync();
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
            List(window).ShouldNotBeNull().Message.ShouldBe("No suggestions.");
        });

    [Fact]
    public Task No_row_of_an_answer_from_a_server_that_stopped_shows_again() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var server = new LanguageServer(fake.Options);
            try
            {
                using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Print"));
                using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "p");
                int changes = 0;
                document.LanguageFeaturesChanged += (_, _) => changes++;
                var ranking = new HeldScheduler();
                using var window = new EditorWindow(
                    new CodeEditor { Document = document, BackgroundScheduler = ranking }
                );
                await StartServingAsync(server, document);
                await EditorWindow.RunPostedJobsAsync();
                changes = 0;
                using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");
                window.Editor.Selection = new TextSelection(1);
                window.Press(Key.Space, KeyModifiers.Control);
                await fake.WaitForAsync("completion ");
                window.Type("x");
                using CodeDocument release = await CommandAsync(
                    server,
                    fake,
                    "release-completion",
                    "released completion"
                );
                await Wait.UntilAsync(() => List(window)?.Message == "No suggestions.");

                server.Dispose();
                await Wait.UntilAsync(() => changes > 0);
                window.Press(Key.Back);

                await ranking.RanAsync();
                await EditorWindow.RunPostedJobsAsync();
                Labels(window).ShouldBeEmpty();
                List(window).ShouldNotBeNull().Message.ShouldBe("No suggestions.");
            }
            finally
            {
                server.Dispose();
            }
        });

    [Fact]
    public Task Tab_on_an_item_asked_for_behind_a_change_still_to_be_written_replaces_the_word_that_the_server_has() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            // As a server answers at "Con|sole": the item inserts over "Con" and replaces "Console".
            JsonNode items = Parse(
                """
                { "items": [ { "label": "Console", "textEdit": { "newText": "Console",
                  "insert": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 3 } },
                  "replace": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 7 } }
                } } ] }
                """
            );
            using CodeDocument answer = await SetCompletionAsync(server, fake, items);
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "Conole.WriteLine(");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await StartServingAsync(server, document);
            // The server reads the body of the next message only once the signal file exists: behind a message larger
            // than a pipe holds, the client's messages wait to be written.
            string signal = Path.Combine(Path.GetTempPath(), $"peek-{Guid.NewGuid():N}");
            using CodeDocument command = server.CreateDocument(FakeServer.Commands, $"peek {signal}");
            await fake.WaitForAsync("peeking");
            try
            {
                using CodeDocument large = server.CreateDocument(CodeLanguage.PlainText, new string('x', 4_000_000));
                await fake.WaitForAsync("peeked into a message");
                // A change waits to be written, completion is asked for behind it, and what is typed then joins that
                // change: the server has it when it reads the request.
                document.Replace(new TextRange(17, 0), ")");
                window.Editor.Selection = new TextSelection(3);
                window.Press(Key.Space, KeyModifiers.Control);
                window.Type("s");
            }
            finally
            {
                await File.WriteAllTextAsync(signal, "", TestContext.Current.CancellationToken);
            }
            await WaitForLabelsAsync(window, ["Console"]);

            window.Press(Key.Tab);

            document.Text.ShouldBe("Console.WriteLine()");
            File.Delete(signal);
        });

    [Fact]
    public Task Enter_after_the_answer_for_a_trigger_character_came_commits_no_row_of_the_word_before() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Items("System.Console", "System.Collections")
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "System");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            await OpenAsync(window, 6);
            using CodeDocument members = await SetCompletionAsync(server, fake, Items("Math"));
            ranking.Hold();
            TypeAlone(window, ".");
            // The answer for the dot has come, and the filters of both lists wait.
            await Wait.UntilAsync(() => ranking.Held >= 2);

            PressAlone(window, Key.Enter);

            document.Text.ShouldBe("System." + document.LineBreak);
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Asked_by_key_an_empty_incomplete_answer_for_a_word_left_behind_gives_way_to_the_next_answer(
        bool items
    ) =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "one");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");
            window.Editor.Selection = new TextSelection(3);
            window.Press(Key.Space, KeyModifiers.Control);
            await fake.WaitForAsync("completion ");
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
            window.Type(" t");

            // The first answer has nothing, incomplete: typing on in the new word asks again, and that answer waits.
            using CodeDocument nothing = await SetCompletionAsync(
                server,
                fake,
                new JsonObject { ["isIncomplete"] = true, ["items"] = new JsonArray() }
            );
            using CodeDocument released = await CommandAsync(
                server,
                fake,
                "release-completion\nhold-completion",
                "holding completion",
                2
            );
            await fake.WaitForAsync("completion ", 2);
            await ranking.RanAsync();
            await EditorWindow.RunPostedJobsAsync();
            List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");

            using CodeDocument next = await SetCompletionAsync(server, fake, items ? Items("two", "three") : Items());
            using CodeDocument release = await CommandAsync(
                server,
                fake,
                "release-completion",
                "released completion",
                2
            );

            if (items)
                await WaitForLabelsAsync(window, ["three", "two"]);
            else
                await Wait.UntilAsync(() => List(window)?.Message == "No suggestions.");
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Undo_ends_completion_also_when_the_caret_stays(bool empty) =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                empty ? Items() : Items("one", "onerous")
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "one");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await StartServingAsync(server, document);
            // Typed, and what typing opened closed: undo takes the "x" away and leaves the caret where it is.
            window.Editor.Selection = new TextSelection(3);
            window.Type("x");
            window.Press(Key.Escape);
            window.Press(Key.Left);
            window.Press(Key.Space, KeyModifiers.Control);
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return List(window) is { } list && (empty ? list.Message == "No suggestions." : list.Items.Count > 0);
            });

            window.Press(Key.Z, EditorWindow.Command);

            document.Text.ShouldBe("one");
            window.Editor.Selection.ShouldBe(new TextSelection(3));
            window.Layout();
            List(window).ShouldBeNull();
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task An_undo_of_the_document_by_the_app_ends_completion_also_when_the_caret_stays(bool empty) =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                empty ? Items() : Items("one", "onerous")
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "one");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await StartServingAsync(server, document);
            window.Editor.Selection = new TextSelection(3);
            window.Type("x");
            window.Press(Key.Escape);
            window.Press(Key.Left);
            window.Press(Key.Space, KeyModifiers.Control);
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return List(window) is { } list && (empty ? list.Message == "No suggestions." : list.Items.Count > 0);
            });

            // As from the app's menu, not the editor's key.
            document.Undo();

            document.Text.ShouldBe("one");
            window.Editor.Selection.ShouldBe(new TextSelection(3));
            window.Layout();
            List(window).ShouldBeNull();
        });

    [Fact]
    public Task Enter_while_a_list_is_asked_for_again_at_its_own_position_commits_its_row() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Length"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "items");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            window.Editor.Selection = new TextSelection(5);
            window.Type(".");
            await WaitForLabelsAsync(window, ["Length"]);
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");

            // Asked for again where the list was asked for, before anything is typed: the row still fits.
            window.Editor.RunCommand(CodeEditorCommands.TriggerSuggest).ShouldBeTrue();
            await fake.WaitForAsync("completion ", 2);
            window.Press(Key.Enter);

            document.Text.ShouldBe("items.Length");
        });

    [Fact]
    public Task Rows_that_asking_again_in_the_next_word_leaves_behind_go_at_once_and_Loading_shows() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            var time = new ManualTime();
            await using var server = new LanguageServer(fake.Options with { TimeProvider = time });
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("System.Console"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "System.Console");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            await OpenAsync(window, 6);
            // Over the dot: the row still matches "System.".
            window.Press(Key.Right);
            await ranking.RanAsync();
            await EditorWindow.RunPostedJobsAsync();
            Labels(window).ShouldBe(["System.Console"]);
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");

            window.Editor.RunCommand(CodeEditorCommands.TriggerSuggest).ShouldBeTrue();

            await fake.WaitForAsync("completion ", 2);
            Labels(window).ShouldBeEmpty();
            Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
            List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");
        });

    [Fact]
    public Task A_notice_about_the_server_that_answered_keeps_its_answer_and_its_rows() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Console", "Convert"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "Co");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            await StartServingAsync(server, document);
            await EditorWindow.RunPostedJobsAsync();
            ranking.Hold();
            window.Editor.Selection = new TextSelection(2);
            window.Press(Key.Space, KeyModifiers.Control);
            // The answer has come, and its filter waits.
            await Wait.UntilAsync(() => ranking.Held >= 1);

            // As the notice that the server opened the document, which can come after the answer to a request that
            // waited for the server's start: it is about the server that answered.
            document.OnLanguageFeaturesChanged();
            await EditorWindow.RunPostedJobsAsync();
            await ranking.ReleaseAndWaitAsync();
            await EditorWindow.RunPostedJobsAsync();
            Labels(window).ShouldBe(["Console", "Convert"]);

            // Also while its rows show.
            document.OnLanguageFeaturesChanged();
            await EditorWindow.RunPostedJobsAsync();
            Labels(window).ShouldBe(["Console", "Convert"]);
        });

    [Fact]
    public Task Asked_by_key_an_answer_for_the_path_before_a_Save_As_says_No_suggestions() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("Console"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "Con");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await StartServingAsync(server, document);
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");
            window.Editor.Selection = new TextSelection(3);
            window.Press(Key.Space, KeyModifiers.Control);
            await fake.WaitForAsync("completion ");

            // Saved under another path while the request waits: the server opens the document anew, under another URI.
            document.FilePath = Path.Combine(AppContext.BaseDirectory, "saved-as.txt");
            using CodeDocument release = await CommandAsync(server, fake, "release-completion", "released completion");

            await Wait.UntilAsync(() => List(window)?.Message == "No suggestions.");
            window.Press(Key.Tab);
            document.Text.ShouldNotContain("Console");
        });

    [Fact]
    public Task Additional_edits_that_come_after_the_commit_and_a_Save_As_stay_out() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, ItemWithImport());
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "x\nCon");
            using var window = new EditorWindow(new CodeEditor { Document = document });

            using (await CommandAsync(server, fake, "hold-resolve", "holding resolve"))
            {
                await OpenAsync(window, 5);
                await fake.WaitForAsync("resolve ");
                window.Press(Key.Enter);
                document.Text.ShouldBe("x\nConsole");
                // Saved under another path before the resolve answers: the server opens the document anew.
                document.FilePath = Path.Combine(AppContext.BaseDirectory, "saved-as-late.txt");
            }
            using (await CommandAsync(server, fake, "release-resolve", "released resolve"))
            {
                // A list shows after the late answer: the client has read it by then.
                await OpenAsync(window, document.Text.Length);
                document.Text.ShouldBe("x\nConsole");
            }
        });

    [Fact]
    public Task Asked_by_key_a_list_that_typing_filters_empty_stays_frozen_while_the_caret_is_in_a_word() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("print", "property"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "pri");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await OpenAsync(window, 3);

            window.Type("zzzz");

            // As in VS Code: the list stays as it was, without the matched characters in bold.
            await WaitForFrozenAsync(window, "print");
            Labels(window).ShouldBe(["print"]);
            List(window).ShouldNotBeNull().Message.ShouldBeNull();
            // Typing back to a match shows the matches again; the caret leaving the word ends it.
            for (int i = 0; i < 4; i++)
                window.Press(Key.Back);
            await Wait.UntilAsync(() =>
            {
                window.Render();
                return RowRuns(window, "print").SequenceEqual([("pri", true), ("nt", false)]);
            });
            window.Type("zz");
            await WaitForFrozenAsync(window, "print");
            window.Type(" ");
            await Wait.UntilAsync(() => List(window) is null);
            await BarrierAsync(server, fake);
            fake.LinesStartingWith("completion ").Count.ShouldBe(1);
        });

    [Fact]
    public Task Asked_by_key_a_list_with_no_match_for_the_word_says_No_suggestions_and_typing_on_keeps_it() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("alpha", "beta"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "q");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            window.Editor.Selection = new TextSelection(1);

            window.Press(Key.Space, KeyModifiers.Control);

            await Wait.UntilAsync(() => List(window)?.Message == "No suggestions.");
            window.Type("q");
            await BarrierAsync(server, fake);
            window.Layout();
            List(window).ShouldNotBeNull().Message.ShouldBe("No suggestions.");
            fake.LinesStartingWith("completion ").Count.ShouldBe(1);
        });

    [Fact]
    public Task Opened_by_typing_an_incomplete_list_that_typing_filters_empty_stays_frozen_while_it_is_asked_for_again() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse("""{ "isIncomplete": true, "items": [ { "label": "print", "commitCharacters": ["("] } ] }""")
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            window.Type("pri");
            await WaitForLabelsAsync(window, ["print"]);
            using CodeDocument hold = await CommandAsync(server, fake, "hold-completion", "holding completion");

            // Typed on, the list is asked for again, and the server holds the answer: "print" does not match "priz".
            window.Type("z");
            await WaitForFrozenAsync(window, "print");
            // Frozen, its commit characters go in as text.
            window.Type("(");
            document.Text.ShouldBe("priz(");
            using CodeDocument release = await CommandAsync(server, fake, "release-completion", "released completion");
        });

    [Fact]
    public Task A_frozen_list_commits_its_item_over_what_was_typed_by_key_and_click_but_not_by_commit_characters() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse("""{ "items": [ { "label": "print", "commitCharacters": ["("] } ] }""")
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "pri");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });

            // Frozen for what was typed last: Enter commits at once, rather than wait for a filter still under way.
            await OpenAsync(window, 3);
            window.Type("zz");
            await FrozenForTextAsync(window, ranking, "print");
            window.Press(Key.Enter);
            document.Text.ShouldBe("print");

            document.Text = "pri";
            await OpenAsync(window, 3);
            window.Type("zz");
            await FrozenForTextAsync(window, ranking, "print");
            window.Click(RowCenter(window, 0), MouseButton.Left);
            document.Text.ShouldBe("print");

            // Also while the filter of what was typed last still runs: once it has, the item commits.
            document.Text = "pri";
            await OpenAsync(window, 3);
            TypeAlone(window, "z");
            PressAlone(window, Key.Enter);
            await Wait.UntilAsync(() => document.Text == "print");

            // As in VS Code, its commit characters go in as text.
            document.Text = "pri";
            await OpenAsync(window, 3);
            window.Type("zz");
            await WaitForFrozenAsync(window, "print");
            window.Type("(");
            document.Text.ShouldBe("prizz(");
        });

    [Fact]
    public Task A_click_on_a_frozen_list_commits_while_the_filter_of_what_was_typed_last_still_runs() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(server, fake, Items("print"));
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "pri");
            var ranking = new HeldScheduler();
            using var window = new EditorWindow(new CodeEditor { Document = document, BackgroundScheduler = ranking });
            await OpenAsync(window, 3);
            window.Type("z");
            await FrozenForTextAsync(window, ranking, "print");

            // Frozen for "priz", while the filter of "prizz" is held.
            ranking.Hold();
            window.Type("z");
            window.Click(RowCenter(window, 0), MouseButton.Left);

            document.Text.ShouldBe("print");
            await ranking.ReleaseAndWaitAsync();
            await EditorWindow.RunPostedJobsAsync();
            document.Text.ShouldBe("print");
            List(window).ShouldBeNull();
        });

    [Fact]
    public Task Ctrl_Space_toggles_the_details_while_the_list_shows() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse("""{ "items": [ { "label": "Console", "detail": "class System.Console" } ] }""")
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "Co");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await OpenAsync(window, 2);
            await Wait.UntilAsync(() => DetailTexts(window).Contains("class System.Console"));

            window.Press(Key.Space, KeyModifiers.Control);

            Details(window).ShouldBeNull();
            // The selected row shows the detail instead, and the list stays.
            await Wait.UntilAsync(() => Row(window, "Console").Right.Text == "class System.Console");
            await BarrierAsync(server, fake);
            fake.LinesStartingWith("completion ").Count.ShouldBe(1);
            window.Press(Key.Space, KeyModifiers.Control);
            await Wait.UntilAsync(() => DetailTexts(window).Contains("class System.Console"));
        });

    [Fact]
    public Task Label_details_show_after_the_label_and_on_the_right_of_every_row_and_typing_matches_only_the_label() =>
        _ui.Run(async () =>
        {
            var fake = new FakeServer();
            await using var server = new LanguageServer(fake.Options);
            using CodeDocument answer = await SetCompletionAsync(
                server,
                fake,
                Parse(
                    """
                    { "items": [
                      { "label": "Join", "labelDetails": { "detail": "(string separator)", "description": "System.String" } },
                      { "label": "JsonNode", "detail": "class System.Text.Json.Nodes.JsonNode" },
                      { "label": "JsonSerializer", "detail": "class System.Text.Json.JsonSerializer",
                        "labelDetails": { "description": "System.Text.Json" } } ] }
                    """
                )
            );
            using CodeDocument document = server.CreateDocument(CodeLanguage.PlainText, "J");
            using var window = new EditorWindow(new CodeEditor { Document = document });
            await OpenAsync(window, 1);
            // Without the details beside the list, the selected row shows the detail of an item without label details.
            window.Press(Key.Space, KeyModifiers.Control);
            await Wait.UntilAsync(() => Details(window) is null);

            Row(window, "Join").Label.Inlines?.Text.ShouldBe("Join(string separator)");
            Row(window, "Join").Right.Text.ShouldBe("System.String");
            Row(window, "JsonNode").Right.IsVisible.ShouldBeFalse();
            Row(window, "JsonSerializer").Right.Text.ShouldBe("System.Text.Json");
            window.Press(Key.Down);
            await Wait.UntilAsync(() => Row(window, "JsonNode").Right.Text == "class System.Text.Json.Nodes.JsonNode");
            window.Press(Key.Down);
            await Wait.UntilAsync(() => !Row(window, "JsonNode").Right.IsVisible);
            Row(window, "JsonSerializer").Right.Text.ShouldBe("System.Text.Json");

            // "Js" is in "Join(string", not in "Join".
            window.Type("s");

            await WaitForLabelsAsync(window, ["JsonNode", "JsonSerializer"]);
        });

    /// <summary>Makes the fake server answer completion with <paramref name="result"/>, until the document is disposed.</summary>
    /// <summary>
    /// Starts the server, and waits until <paramref name="document"/> is open in it: editors ask only then, once the
    /// start's settings went out.
    /// </summary>
    internal static async Task StartServingAsync(LanguageServer server, CodeDocument document)
    {
        await server.StartAsync();
        await Wait.UntilAsync(() => document.Features is not null);
    }

    internal static async Task<CodeDocument> SetCompletionAsync(LanguageServer server, FakeServer fake, JsonNode result)
    {
        int set = fake.LinesStartingWith("set completion").Count;
        CodeDocument command = server.CreateDocument(FakeServer.Commands, $"completion {result.ToJsonString()}");
        await fake.WaitForAsync("set completion", set + 1);
        return command;
    }

    /// <summary>Runs a command of the fake server, and waits for its <paramref name="count"/>-th line.</summary>
    internal static async Task<CodeDocument> CommandAsync(
        LanguageServer server,
        FakeServer fake,
        string command,
        string line,
        int count = 1
    )
    {
        CodeDocument document = server.CreateDocument(FakeServer.Commands, command);
        await fake.WaitForAsync(line, count);
        return document;
    }

    /// <summary>
    /// Waits until the fake server has read everything sent so far: it reads in order, so a request sent before is
    /// in its log by then.
    /// </summary>
    internal static async Task BarrierAsync(LanguageServer server, FakeServer fake)
    {
        string mark = $"barrier {Guid.NewGuid():N}";
        using CodeDocument barrier = server.CreateDocument(FakeServer.Commands, $"stderr {mark}");
        await fake.WaitForAsync(mark);
    }

    /// <summary>
    /// The app's settings for a server whose start waits for <paramref name="release"/>: documents open in it only once
    /// the start's settings went out.
    /// </summary>
    private static Func<LanguageServerSettingsRequest, JsonNode?> HoldStart(ManualResetEventSlim release) =>
        request =>
        {
            if (request.Section is null)
                release.Wait();
            return null;
        };

    /// <summary>
    /// Puts the caret at <paramref name="offset"/>, presses Ctrl+Space, and lets <paramref name="time"/> pass until
    /// "Loading…" shows, for a server that does not answer.
    /// </summary>
    private static async Task OpenLoadingAsync(EditorWindow window, ManualTime time, int offset)
    {
        window.Editor.Selection = new TextSelection(offset);
        window.Press(Key.Space, KeyModifiers.Control);
        await EditorWindow.RunPostedJobsAsync();
        Hovers.Pass(window, time, TimeSpan.FromMilliseconds(50));
        List(window).ShouldNotBeNull().Message.ShouldBe("Loading…");
    }

    /// <summary>Puts the caret at <paramref name="offset"/>, presses Ctrl+Space and waits for the list.</summary>
    internal static async Task OpenAsync(EditorWindow window, int offset)
    {
        window.Editor.Selection = new TextSelection(offset);
        window.Press(Key.Space, KeyModifiers.Control);
        await WaitForLabelsAsync(window);
    }

    /// <summary>A complete list of items with these labels.</summary>
    internal static JsonObject Items(params string[] labels) =>
        new()
        {
            ["isIncomplete"] = false,
            ["items"] = new JsonArray([.. labels.Select(label => (JsonNode)new JsonObject { ["label"] = label })]),
        };

    internal static JsonNode Parse(string json) => JsonNode.Parse(json) ?? throw new InvalidDataException();

    /// <summary>Waits until the list shows, and returns the labels of its items, in order.</summary>
    internal static async Task<IReadOnlyList<string>> WaitForLabelsAsync(EditorWindow window)
    {
        await Wait.UntilAsync(() =>
        {
            window.Render();
            return List(window) is { Items.Count: > 0 };
        });
        return Labels(window);
    }

    /// <summary>Waits until the list shows the items with <paramref name="labels"/>, in order: filters run off the UI thread.</summary>
    internal static Task WaitForLabelsAsync(EditorWindow window, IReadOnlyList<string> labels) =>
        Wait.UntilAsync(() =>
        {
            window.Render();
            return Labels(window).SequenceEqual(labels);
        });

    /// <summary>Waits until the list shows <paramref name="label"/> frozen: without its matched characters in bold.</summary>
    /// <summary>
    /// Waits until the filters of what was typed have run and shown, and checks that the list then shows
    /// <paramref name="label"/> frozen: for the text typed last, without its matched characters in bold.
    /// </summary>
    private static async Task FrozenForTextAsync(EditorWindow window, HeldScheduler ranking, string label)
    {
        await ranking.RanAsync();
        await EditorWindow.RunPostedJobsAsync();
        window.Render();
        RowRuns(window, label).ShouldBe([(label, false)]);
    }

    private static Task WaitForFrozenAsync(EditorWindow window, string label) =>
        Wait.UntilAsync(() =>
        {
            window.Render();
            return Labels(window).Contains(label) && RowRuns(window, label).SequenceEqual([(label, false)]);
        });

    /// <summary>The labels of the items that the list shows, in order; none while it is closed.</summary>
    internal static IReadOnlyList<string> Labels(EditorWindow window) =>
        List(window) is { Items: var items } ? [.. items.Select(i => i.Item.Label)] : [];

    /// <summary>The completion list in the window's overlay layer; null while it is closed.</summary>
    internal static CompletionListBox? List(EditorWindow window) =>
        OverlayLayer
            .GetOverlayLayer(window.Window)
            ?.GetVisualDescendants()
            .OfType<CompletionListBox>()
            .FirstOrDefault(list => list.IsEffectivelyVisible);

    /// <summary>The frame around the list; null while it is closed.</summary>
    internal static PopupFrame? Flyout(EditorWindow window) => PopupFrames.Find(window, "CompletionList");

    internal static Rect BoundsInWindow(Visual visual) =>
        visual.GetTransformedBounds() is { } bounds
            ? bounds.Bounds.TransformToAABB(bounds.Transform)
            : throw new InvalidOperationException("Not shown.");

    private static string Id(string line) => line.Split(' ')[1];

    /// <summary>
    /// Presses <paramref name="key"/> in the editor without running the UI thread's other work, as
    /// <see cref="TypeAlone"/> types.
    /// </summary>
    internal static void PressAlone(EditorWindow window, Key key)
    {
        var pressed = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
        // As Avalonia does before the key's event.
        foreach (KeyBinding binding in window.Editor.KeyBindings)
        {
            binding.TryHandle(pressed);
            if (pressed.Handled)
                return;
        }
        EditorWindow.PartOf(window.Editor).TextArea.RaiseEvent(pressed);
    }

    /// <summary>
    /// Types <paramref name="text"/> into the editor without running the UI thread's other work, as the headless
    /// window's input does before each event: a filter's result that is due cannot show before the next check.
    /// </summary>
    internal static void TypeAlone(EditorWindow window, string text)
    {
        TextArea textArea = EditorWindow.PartOf(window.Editor).TextArea;
        textArea.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text });
    }

    /// <summary>Waits until the text area shows a color theme's background: its colors are the editor's then.</summary>
    internal static Task WaitForBackgroundAsync(EditorWindow window, Color background) =>
        Wait.UntilAsync(() =>
        {
            window.Render();
            return EditorWindow.PartOf(window.Editor).Background is ISolidColorBrush { Color: var color }
                && color == background;
        });

    /// <summary>An item that adds an import at the top, once resolved.</summary>
    internal static JsonNode ItemWithImport() =>
        Parse(
            """
            { "items": [ { "label": "Console", "data": { "detail": "class System.Console", "additionalTextEdits": [
              { "range": { "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 0 } },
                "newText": "using System;\n" } ] } } ] }
            """
        );

    /// <summary>
    /// Calls, as a server completes methods: "call" with the caret between its parentheses and the command that opens
    /// signature help, and "reset" without parameters, with the caret after them. "(" commits them.
    /// </summary>
    internal static JsonNode CallItems() =>
        Parse(
            """
            { "items": [
              { "label": "call", "insertText": "call($0)", "insertTextFormat": 2, "commitCharacters": ["("],
                "command": { "title": "Trigger Parameter Hints", "command": "editor.action.triggerParameterHints" } },
              { "label": "reset", "insertText": "reset()", "commitCharacters": ["("] } ] }
            """
        );

    /// <summary>A language whose parentheses close as they are typed, once its rules are read.</summary>
    private static async Task<CodeLanguage> PairsAsync()
    {
        var pairs = new CodeLanguage(
            "pairs",
            configuration: new Uri("avares://Darp.CodeEditor.Tests/Languages/pairs.language-configuration.json")
        );
        await pairs.Loaded;
        return pairs;
    }

    /// <summary>The details beside the list; null while none show.</summary>
    private static PopupFrame? Details(EditorWindow window) => PopupFrames.Find(window, "CompletionDetails");

    private static IReadOnlyList<string> DetailTexts(EditorWindow window) =>
        Details(window)?.GetVisualDescendants().OfType<TextBlock>().Select(Hovers.TextOf).ToList() ?? [];

    /// <summary>The runs of the label of the row of <paramref name="label"/>, each with whether it is bold.</summary>
    internal static IReadOnlyList<(string Text, bool Bold)> RowRuns(EditorWindow window, string label) =>
        [
            .. LabelOf(window, label)
                .Inlines.ShouldNotBeNull()
                .OfType<Run>()
                .Select(run => (run.Text ?? "", run.FontWeight == FontWeight.Bold)),
        ];

    private static TextBlock LabelOf(EditorWindow window, string label) => Row(window, label).Label;

    private static CompletionListBox.Row Row(EditorWindow window, string label) =>
        List(window)
            .ShouldNotBeNull()
            .GetVisualDescendants()
            .OfType<CompletionListBox.Row>()
            .Single(row => row.IsVisible && row.Item?.Item.Label == label);

    private static Point RowCenter(EditorWindow window, int index)
    {
        window.Render();
        return BoundsInWindow(List(window).ShouldNotBeNull().RowOf(index).ShouldNotBeNull()).Center;
    }

    /// <summary>The pixels of <paramref name="color"/> in the icon column of the row at <paramref name="index"/>.</summary>
    private static int IconPixels(EditorWindow window, int index, Color color)
    {
        window.Render();
        CompletionIcon icon = List(window)
            .ShouldNotBeNull()
            .RowOf(index)
            .ShouldNotBeNull()
            .GetVisualDescendants()
            .OfType<CompletionIcon>()
            .Single();
        return window.RenderAndCountPixels(color, BoundsInWindow(icon));
    }
}
