using Csvedit.Core.Document;
using Csvedit.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

/// <summary>
/// The file changed or deleted on disk while the window runs: a clean document reloads (its cursor kept, the message says so); a dirty one asks
/// Keep mine or Reload (Keep mine keeps the edits, does not ask again, and the next save overwrites the file); a deleted file asks Keep or Close
/// (Keep lets Ctrl+S write it again; Close closes the tab, through the host); and the check is deferred while an editor is open. The
/// check is called by the step that wants it (the window's timer is off in these runs), and every question is answered by a <see cref="DialogWatch"/>.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ExternalChangeTests : IDisposable
{
    // A header and three rows, CRLF line endings; the second row's name has a comma inside quotes.
    private const string Crlf = "id,name\r\n1,\"Ann, Jr\"\r\n2,Bob\r\n3,Cy\r\n";

    // The same file after the second row's id is set to 9.
    private const string CrlfEdited = "id,name\r\n1,\"Ann, Jr\"\r\n9,Bob\r\n3,Cy\r\n";

    // What another program writes: two rows, of another length than Crlf.
    private const string External = "id,name\r\n7,Zed\r\n8,Yon\r\n";

    // The title of the questions, as the window shows them.
    private const string ChangedTitle = "Changed on disk";
    private const string DeletedTitle = "Deleted";
    private const string SaveTitle = "Save";

    private readonly WindowFixture _fixture = new();

    [Fact]
    public void A_clean_document_whose_file_changed_is_reloaded_with_the_message_and_the_cursor_kept()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
            },
            (_, _) => File.WriteAllText(file.Path, External),
            (_, window) =>
            {
                window.CheckExternalChange();
                queue.WaitUntil(() => window.Document.Index.Complete);
            });

        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal(new[] { new[] { "7", "Zed" }, new[] { "8", "Yon" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal((1, 1), (session.Window.Model.Position.Row, session.Window.Model.Position.Column));
        Assert.Equal(MainWindow.ReloadedFromDisk, WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void A_dirty_document_whose_file_changed_asks_and_Keep_mine_keeps_the_edits_and_leaves_the_file_alone()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => EditSecondId(app),
            (_, _) => File.WriteAllText(file.Path, External),
            (app, window) =>
            {
                using var question = new DialogWatch(app, "the changed-on-disk question", view => view is Dialog { Title: ChangedTitle }, top => DialogButtons.Press((Dialog)top, "Keep mine"));
                window.CheckExternalChange();
                question.Finish();
            });

        Assert.True(session.Window.Document.IsDirty);
        Assert.Equal(new[] { new[] { "1", "Ann, Jr" }, new[] { "9", "Bob" }, new[] { "3", "Cy" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal(External, WindowFixture.Read(file.Path));
        Assert.Equal("Kept your changes; Ctrl+S overwrites …", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void Keep_mine_is_not_asked_again_on_the_next_check_and_the_next_save_overwrites_the_file_without_asking()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);
        int[] asked = [0];

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => EditSecondId(app),
            (_, _) => File.WriteAllText(file.Path, External),
            (app, window) =>
            {
                using var question = new DialogWatch(app, "the changed-on-disk question", view => view is Dialog { Title: ChangedTitle }, top => DialogButtons.Press((Dialog)top, "Keep mine"));
                window.CheckExternalChange();
                question.Finish();
            },
            (app, window) =>
            {
                using var again = new DialogWatch(app, "no question", view => CountQuestion(view, ChangedTitle, asked), _ => { });
                window.CheckExternalChange();
            },
            (app, window) =>
            {
                using var guard = new DialogWatch(app, "no question", view => CountQuestion(view, SaveTitle, asked), _ => { });
                app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey);
                queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete);
            });

        Assert.Equal(0, asked[0]);
        Assert.Equal(CrlfEdited, WindowFixture.Read(file.Path));
        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal("Saved", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void Reload_of_a_dirty_document_shows_the_file_and_discards_the_edits()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => EditSecondId(app),
            (_, _) => File.WriteAllText(file.Path, External),
            (app, window) =>
            {
                using var question = new DialogWatch(app, "the changed-on-disk question", view => view is Dialog { Title: ChangedTitle }, top => DialogButtons.Press((Dialog)top, "Reload"));
                window.CheckExternalChange();
                question.Finish();
                queue.WaitUntil(() => window.Document.Index.Complete);
            });

        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal(new[] { new[] { "7", "Zed" }, new[] { "8", "Yon" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal(External, WindowFixture.Read(file.Path));
        Assert.Equal(MainWindow.ReloadedFromDisk, WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void A_dirty_document_whose_file_was_deleted_keeps_its_rows_and_Ctrl_S_writes_the_file_again()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);
        int[] asked = [0];

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => EditSecondId(app),
            (_, _) => File.Delete(file.Path),
            (app, window) =>
            {
                using var question = new DialogWatch(app, "the deleted question", view => view is Dialog { Title: DeletedTitle }, top => DialogButtons.Press((Dialog)top, "Keep"));
                window.CheckExternalChange();
                question.Finish();

                // Keep leaves the rows and the edits, and the file stays deleted until a save writes it.
                Assert.False(File.Exists(file.Path));
                Assert.True(window.Document.IsDirty);
            },
            (app, window) =>
            {
                using var guard = new DialogWatch(app, "no question", view => CountQuestion(view, SaveTitle, asked), _ => { });
                app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey);
                queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete);
            });

        Assert.Equal(0, asked[0]);
        Assert.Equal(CrlfEdited, WindowFixture.Read(file.Path));
        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal("Saved", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void A_clean_document_whose_file_was_deleted_offers_only_Close_which_closes_the_tab()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);
        bool offered = false;

        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(60, 10);
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, file.Guess.Layout!, 0, new LayoutMemory(null), queue.Post, (_, _) => () => { }, watchDisk: false);
        host.Window = window;
        var session = new CsvEditorSession(window, file.Path);
        session.Activate();
        window.WriteRaw = _ => { };
        queue.WaitUntil(() => window.Document.Index.Complete);

        TerminalHarness.RunWindow(app, window, 60, 10, () =>
        {
            File.Delete(file.Path);
            using var question = new DialogWatch(app, "the deleted question", view => view is Dialog { Title: DeletedTitle }, top =>
            {
                offered = top is Dialog dialog && dialog.Buttons.Select(button => button.Text).SequenceEqual(new[] { "Close" });
                DialogButtons.Press((Dialog)top, "Close");
            });
            window.CheckExternalChange();
            question.Finish();
        });

        Assert.True(offered);
        Assert.Same(session, Assert.Single(host.Closed));
    }

    [Fact]
    public void A_window_closed_on_a_deleted_file_asks_its_host_to_close_the_tab()
    {
        string path = _fixture.WriteFile("people.csv", "id,name\n1,Ann\n2,Bob\n");
        (OpenedCsv? opened, string? error) = CsveditHost.TryLoad(path);
        Assert.Null(error);

        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(72, 30);
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(opened!, host, opened!.Guess.Layout!, 0, new LayoutMemory(null), action => app.Invoke(action));
        host.Window = window;
        var session = new CsvEditorSession(window, opened!.Path);
        session.Activate();
        using var flow = new ScriptedFlow(
            app,
            new ScriptedFlow.Step("the window", view => view is MainWindow { Document.Index.Complete: true }, view =>
            {
                File.Delete(path);
                ((MainWindow)view).CheckExternalChange();
            }),
            new ScriptedFlow.Step("the deleted question", view => view is Dialog { Title: DeletedTitle }, view => DialogButtons.Press((Dialog)view, "Close")));
        app.Run(window);
        flow.Finish();

        Assert.Same(session, Assert.Single(host.Closed));
    }

    [Fact]
    public void The_check_is_deferred_while_the_inline_editor_is_open()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.EditKey),
            (_, _) => File.WriteAllText(file.Path, External),
            (app, window) =>
            {
                window.CheckExternalChange();
                Assert.True(window.IsEditing);
                Assert.Equal(new[] { new[] { "1", "Ann, Jr" }, new[] { "2", "Bob" }, new[] { "3", "Cy" } }, WindowFixture.Rows(window.Document));
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });

        Assert.False(session.Window.IsEditing);
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void A_file_truncated_on_disk_shows_the_rows_it_cannot_read_as_malformed_and_the_check_reloads_it()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Numbered(600));

        // No page is held: the sample of the last rows at open would otherwise keep the last page, and it would still be read from memory.
        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            NoPageCache,
            null,
            (_, _) => File.WriteAllText(file.Path, External),
            // The last page is read now: it is past the end of the file, so the grid draws a placeholder and does not throw.
            (_, window) => window.NewKeyDownEvent(Key.End.WithCtrl),
            (_, window) =>
            {
                Assert.Equal(599, window.Model.Position.Row);
                Assert.True(window.Document.ReadFailed);
                window.CheckExternalChange();
                queue.WaitUntil(() => window.Document.Index.Complete);
            });

        Assert.False(session.Window.Document.IsDirty);
        Assert.False(session.Window.Document.ReadFailed);
        Assert.Equal(new[] { new[] { "7", "Zed" }, new[] { "8", "Yon" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal(MainWindow.ReloadedFromDisk, WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void A_rewrite_with_the_same_length_and_write_time_whose_read_fails_is_reloaded_by_the_check()
    {
        var queue = new PostQueue();
        string content = Numbered(600);
        OpenedCsv file = _fixture.Opened("people.csv", content);
        DateTime written = File.GetLastWriteTimeUtc(file.Path);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            NoPageCache,
            null,
            (_, _) =>
            {
                // The line break after "598" becomes two spaces: the last page has one record fewer than the index counted. The stat is unchanged.
                File.WriteAllText(file.Path, content.Replace("598,n598\r\n", "598,n598  "));
                File.SetLastWriteTimeUtc(file.Path, written);
            },
            (_, window) => window.NewKeyDownEvent(Key.End.WithCtrl),
            (_, window) =>
            {
                Assert.True(window.Document.ReadFailed);
                Assert.Equal(DiskChange.Unchanged, window.Document.CheckDisk());
                window.CheckExternalChange();
                queue.WaitUntil(() => window.Document.Index.Complete);
            });

        Assert.False(session.Window.Document.IsDirty);
        Assert.False(session.Window.Document.ReadFailed);
        Assert.Equal(MainWindow.ReloadedFromDisk, WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void A_file_changed_while_a_replace_waits_for_the_index_defers_the_check_and_the_replace_then_reports_the_change()
    {
        var queue = new PostQueue();
        int[] asked = [0];
        OpenedCsv file = _fixture.Opened("people.csv", Numbered(600));

        WindowFixture.Session session = _fixture.RunWith(
            file,
            file.Guess.Layout!,
            queue,
            null,
            null,
            waitForIndex: false,
            drain: false,
            (app, _) => ReplaceAll(app, "n1", "x"),
            (app, window) =>
            {
                // The index is not drained: the replace waits, and the check is deferred (no question, no reload) while it waits.
                File.AppendAllText(file.Path, "601,n601\r\n");
                using var guard = new DialogWatch(app, "no question", view => CountQuestion(view, ChangedTitle, asked), _ => { });
                window.CheckExternalChange();
            },
            // Draining the queue completes the index, and the replace then takes its snapshot of the changed file: the change is reported.
            (_, window) => queue.WaitUntil(() => window.Document.Index.Complete));

        Assert.Equal("Reading the file… 0 rows", WindowFixture.MessageLeft(session.Screens[1].Line(WindowFixture.MessageRow)));
        Assert.Equal("Reading the file… 0 rows", WindowFixture.MessageLeft(session.Screens[2].Line(WindowFixture.MessageRow)));
        Assert.Equal(0, asked[0]);
        // The message is longer than the screen: the line shows its start.
        Assert.StartsWith("The file changed on disk", session.Screens[^1].Line(WindowFixture.MessageRow));
        Assert.False(session.Window.Document.IsDirty);
        Assert.False(session.Window.Document.IsBusy);
    }

    // The Replace dialog: Ctrl+R, the Find and Replace texts typed, and Enter (Replace all). The dialog is watched, so that one that does not open fails.
    private static void ReplaceAll(IApplication app, string find, string replacement)
    {
        using var dialog = new DialogWatch(app, "the Replace dialog", view => view is ReplaceDialog, view =>
        {
            var replace = (ReplaceDialog)view;
            try
            {
                replace.Find.Text = find;
                replace.Replacement.Text = replacement;
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            }
            finally
            {
                if (app.TopRunnableView == replace && replace is IRunnable runnable)
                {
                    app.RequestStop(runnable);
                }
            }
        });
        app.Keyboard.RaiseKeyDownEvent(MainWindow.ReplaceKey);
        dialog.Finish();
    }

    // A budget of no characters: a page read evicts the page read before it, so a row of another page is read from the file when it is drawn.
    private static readonly DocumentOptions NoPageCache = new() { PageBudgetChars = 0 };

    // A header and the rows 1..rows, as "i,ni", so that the index has one page per 256 rows.
    private static string Numbered(int rows) => "id,name\r\n" + string.Concat(Enumerable.Range(1, rows).Select(i => $"{i},n{i}\r\n"));

    // Counts a question of the title (a dialog that a check or a save should not open) and answers it with its last button, so that the run cannot
    // hang on it. The watch's matcher: it never matches, so the watch keeps polling until it is disposed.
    private static bool CountQuestion(View view, string title, int[] asked)
    {
        if (view is Dialog dialog && dialog.Title == title)
        {
            asked[0]++;
            dialog.Buttons.Last().InvokeCommand(Command.Accept);
        }

        return false;
    }

    private static void EditSecondId(IApplication app)
    {
        app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
        app.Keyboard.RaiseKeyDownEvent(new Key('9'));
        app.Keyboard.RaiseKeyDownEvent(Key.Enter);
    }

    /// <inheritdoc/>
    public void Dispose() => _fixture.Dispose();
}
