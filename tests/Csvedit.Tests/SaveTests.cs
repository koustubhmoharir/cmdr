using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

/// <summary>
/// Ctrl+S, read back from the file on disk and the window: the exact bytes written (untouched rows byte for byte, a quoted field with a comma and
/// CRLF line endings kept), the session's unsaved mark and the message; a file changed on disk (Overwrite, Reload, Cancel); a deleted file; a save
/// while the index is still reading (it waits, Esc cancels); a busy document refusing edits; and the skipped lines edited then saved.
/// </summary>
/// <remarks>
/// The background save is waited for with <see cref="PostQueue.WaitUntil"/> on the document's busy state, never with a sleep. A dialog is answered
/// by <see cref="DialogWatch"/>, which fails a test whose dialog does not open.
/// </remarks>
[Collection("Terminal GUI")]
public sealed class SaveTests : IDisposable
{
    // A header and three rows, CRLF line endings; the second row's name has a comma inside quotes.
    private const string Crlf = "id,name\r\n1,\"Ann, Jr\"\r\n2,Bob\r\n3,Cy\r\n";

    // The same file after the second row's id is set to 9: the other rows are written as they were.
    private const string CrlfEdited = "id,name\r\n1,\"Ann, Jr\"\r\n9,Bob\r\n3,Cy\r\n";

    private readonly WindowFixture _fixture = new();

    [Fact]
    public void Ctrl_S_writes_the_edited_rows_and_keeps_the_others_byte_for_byte()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => EditSecondId(app),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete));

        Assert.Equal(CrlfEdited, WindowFixture.Read(file.Path));
        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal("Saved", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.False(session.Editor.IsDirty);
    }

    [Fact]
    public void Ctrl_S_in_the_inline_field_commits_the_value_then_saves_and_the_cursor_stays_on_its_row()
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
                app.Keyboard.RaiseKeyDownEvent(new Key('9'));
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete));

        Assert.Equal(CrlfEdited, WindowFixture.Read(file.Path));
        Assert.False(session.Window.Document.IsDirty);
        Assert.False(session.Window.IsEditing);
        Assert.Equal(1, session.Window.Model.Position.Row);
        Assert.Equal("Saved", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void A_refused_commit_of_Ctrl_S_in_the_inline_field_keeps_the_field_open_and_starts_no_second_save()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);

        // The queue is drained by the steps only, so the first save stays running (the document is busy) until the last step drains it.
        WindowFixture.Session session = _fixture.RunWith(
            file,
            file.Guess.Layout!,
            queue,
            null,
            null,
            waitForIndex: true,
            drain: false,
            (app, _) => EditSecondId(app),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey),
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(MainWindow.EditKey);
                app.Keyboard.RaiseKeyDownEvent(new Key('9'));
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete));

        // The refused commit (the save is still running) kept the field open with its message, and the one save wrote the edit it started with.
        Assert.Equal(MainWindow.BusySaving, WindowFixture.MessageLeft(session.Screens[4].Line(WindowFixture.MessageRow)));
        Assert.Equal(6, session.Screens.Count);
        Assert.Equal(CrlfEdited, WindowFixture.Read(file.Path));
        Assert.True(session.Window.IsEditing);
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void Ctrl_S_on_a_file_deleted_since_it_was_read_writes_it_again_without_a_question()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => EditSecondId(app),
            (_, _) => File.Delete(file.Path),
            (app, window) =>
            {
                app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey);
                queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete);
            });

        Assert.Equal(CrlfEdited, WindowFixture.Read(file.Path));
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void Ctrl_S_on_a_file_changed_on_disk_reloads_it_when_Reload_is_chosen()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);
        const string External = "id,name\r\n7,Zed\r\n";

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => EditSecondId(app),
            (_, _) => File.WriteAllText(file.Path, External),
            (app, window) =>
            {
                using var question = new DialogWatch(app, "the save question", view => view is Dialog { Title: "Save" }, top => DialogButtons.Press((Dialog)top, "Reload"));
                app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey);
                question.Finish();
                queue.WaitUntil(() => window.Document.Index.Complete);
            });

        // Reload discards the edit: the file is as the other program left it, and the document reads it.
        Assert.Equal(External, WindowFixture.Read(file.Path));
        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal(new[] { new[] { "7", "Zed" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal("Reloaded", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void Ctrl_S_on_a_file_changed_on_disk_overwrites_it_when_Overwrite_is_chosen()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => EditSecondId(app),
            (_, _) => File.WriteAllText(file.Path, "id,name\r\n7,Zed\r\n"),
            (app, window) =>
            {
                using var question = new DialogWatch(app, "the save question", view => view is Dialog { Title: "Save" }, top => DialogButtons.Press((Dialog)top, "Overwrite"));
                app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey);
                question.Finish();
                queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete);
            });

        Assert.Equal(CrlfEdited, WindowFixture.Read(file.Path));
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void Ctrl_S_on_a_file_changed_on_disk_changes_nothing_when_Cancel_is_chosen()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);
        const string External = "id,name\r\n7,Zed\r\n";

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => EditSecondId(app),
            (_, _) => File.WriteAllText(file.Path, External),
            (app, _) =>
            {
                using var question = new DialogWatch(app, "the save question", view => view is Dialog { Title: "Save" }, top => DialogButtons.Press((Dialog)top, "Cancel"));
                app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey);
                question.Finish();
            });

        Assert.Equal(External, WindowFixture.Read(file.Path));
        Assert.True(session.Window.Document.IsDirty);
        Assert.Equal("Save cancelled", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void Ctrl_S_while_the_index_is_still_reading_shows_the_progress_and_Esc_cancels_it()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);

        // The index is not drained at the start, and the steps drain nothing: the scan stays unread.
        WindowFixture.Session session = _fixture.RunWith(
            file,
            file.Guess.Layout!,
            queue,
            null,
            null,
            waitForIndex: false,
            drain: false,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Esc));

        Assert.Equal("Reading the file… 0 rows", WindowFixture.MessageLeft(session.Screens[1].Line(WindowFixture.MessageRow)));
        Assert.Equal("Save cancelled", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.Equal(Crlf, WindowFixture.Read(file.Path));
        Assert.False(session.Window.Document.IsBusy);
    }

    [Fact]
    public void Ctrl_S_while_the_index_is_still_reading_waits_for_it_and_then_saves()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);

        WindowFixture.Session session = _fixture.RunWith(
            file,
            file.Guess.Layout!,
            queue,
            null,
            null,
            waitForIndex: false,
            drain: false,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey),
            (_, window) => queue.WaitUntil(() => window.Document.Index.Complete),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete));

        Assert.Equal("Reading the file… 0 rows", WindowFixture.MessageLeft(session.Screens[1].Line(WindowFixture.MessageRow)));
        Assert.Equal(Crlf, WindowFixture.Read(file.Path));
        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal("Saved", WindowFixture.MessageLeft(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void Edits_are_refused_with_a_message_while_a_save_runs_and_the_cursor_still_moves()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("people.csv", Crlf);

        // The steps drain nothing: the save's completion stays queued, so the save is still running at the edit.
        WindowFixture.Session session = _fixture.RunWith(
            file,
            file.Guess.Layout!,
            queue,
            null,
            null,
            waitForIndex: true,
            drain: false,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey),
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                app.Keyboard.RaiseKeyDownEvent(new Key('9'));
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            },
            (app, window) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                // The saved file is indexed afresh after the save, so the rows (and the cursor's row) are back only once that scan is complete.
                queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete);
            });

        Assert.Equal("Please wait: saving.", WindowFixture.MessageLeft(session.Screens[2].Line(WindowFixture.MessageRow)));
        Assert.Equal(Crlf, WindowFixture.Read(file.Path));
        Assert.False(session.Window.Document.IsDirty);
        Assert.Equal("row 2 / 3  col 1 / 2", session.Window.PositionText());
    }

    [Fact]
    public void Edit_skipped_lines_then_save_replaces_the_skipped_lines_and_remembers_the_new_skip_count()
    {
        var queue = new PostQueue();
        const string Text = "Title\nid,name\n1,Ann\n2,Bob\n3,Cy\n";
        OpenedCsv file = _fixture.Opened("report.csv", Text);
        var layout = new CsvLayout(',', 1, true, CsvEncoding.Utf8, "\n", QuoteAll: false);
        var store = LayoutStore.Load(_fixture.WriteFile("layouts.json", string.Empty));

        WindowFixture.Session session = _fixture.RunWith(
            file,
            layout,
            queue,
            null,
            new LayoutMemory(store),
            waitForIndex: true,
            drain: true,
            (app, _) =>
            {
                using var editor = new DialogWatch(app, "the skipped lines editor", view => view is ValueEditorDialog, top =>
                {
                    ((ValueEditorDialog)top).Area.Text = "New A\nNew B";
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter.WithCtrl);
                });
                app.Keyboard.RaiseKeyDownEvent(MainWindow.EditSkippedKey);
                editor.Finish();
            },
            (app, window) =>
            {
                app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey);
                queue.WaitUntil(() => !window.Document.IsBusy && window.Document.Index.Complete);
                queue.WaitUntil(() => window.Document.Index.Complete);
            });

        // The text is written as is, and the last line gets the file's newline, so the data's first record starts its own line.
        Assert.Equal("New A\nNew B\nid,name\n1,Ann\n2,Bob\n3,Cy\n", WindowFixture.Read(file.Path));
        Assert.Equal(2, session.Window.Document.Layout.SkipLines);
        Assert.Equal(new[] { new[] { "1", "Ann" }, new[] { "2", "Bob" }, new[] { "3", "Cy" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal(2, store.Find(file.Path)?.SkipLines);
    }

    // Moves to the second row's id, and sets it to 9: a typed character replaces the value, and Enter commits.
    private static void EditSecondId(IApplication app)
    {
        app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
        app.Keyboard.RaiseKeyDownEvent(new Key('9'));
        app.Keyboard.RaiseKeyDownEvent(Key.Enter);
    }

    /// <inheritdoc/>
    public void Dispose() => _fixture.Dispose();
}
