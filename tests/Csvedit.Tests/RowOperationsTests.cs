using Csvedit.Core.Document;
using Csvedit.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Csvedit.Tests;

/// <summary>
/// The row operations of the window, driven by the keys and read back from the document and the cursor: Alt+I, Alt+Shift+I, Ctrl+D, Alt+Delete,
/// Alt+Up and Alt+Down, on the cursor's row and on a selection, with the cursor's position, and each one as one undo step.
/// </summary>
[Collection("Terminal GUI")]
public sealed class RowOperationsTests : IDisposable
{
    // A header and three rows, LF line breaks.
    private const string Text = "id,name\n1,Ann\n2,Bob\n3,Cy\n";

    private static readonly string[][] Original = [["1", "Ann"], ["2", "Bob"], ["3", "Cy"]];

    private readonly WindowFixture _fixture = new();

    [Fact]
    public void Ins_inserts_an_empty_row_below_the_cursors_row_and_moves_the_cursor_there()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.InsertKey));

        Assert.Equal(new[] { new[] { "1", "Ann" }, new[] { "", "" }, new[] { "2", "Bob" }, new[] { "3", "Cy" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal("row 2 / 4  col 1 / 2", session.Window.PositionText());
    }

    [Fact]
    public void Alt_Ins_inserts_an_empty_row_above_the_cursors_row_and_keeps_the_column()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.InsertAboveKey));

        Assert.Equal(new[] { new[] { "1", "Ann" }, new[] { "2", "Bob" }, new[] { "", "" }, new[] { "3", "Cy" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal("row 3 / 4  col 2 / 2", session.Window.PositionText());
    }

    [Fact]
    public void Ins_on_a_document_with_no_rows_inserts_the_first_row()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("empty.csv", "id,name\n");

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.InsertKey));

        Assert.Equal(new[] { new[] { "", "" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal("row 1 / 1  col 1 / 2", session.Window.PositionText());
    }

    [Fact]
    public void Ctrl_D_duplicates_the_cursors_row_below_it_and_keeps_the_cursor()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.DuplicateKey));

        Assert.Equal(new[] { new[] { "1", "Ann" }, new[] { "1", "Ann" }, new[] { "2", "Bob" }, new[] { "3", "Cy" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal("row 1 / 4  col 1 / 2", session.Window.PositionText());
    }

    [Fact]
    public void Ctrl_D_duplicates_the_selected_rows_below_them()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.CursorDown.WithShift),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.DuplicateKey));

        Assert.Equal(
            new[] { new[] { "1", "Ann" }, new[] { "2", "Bob" }, new[] { "1", "Ann" }, new[] { "2", "Bob" }, new[] { "3", "Cy" } },
            WindowFixture.Rows(session.Window.Document));
    }

    [Fact]
    public void Ctrl_Delete_deletes_the_cursors_row_and_the_cursor_keeps_its_index()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.CursorDown),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.DeleteRowsKey));

        Assert.Equal(new[] { new[] { "1", "Ann" }, new[] { "3", "Cy" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal("row 2 / 2  col 1 / 2", session.Window.PositionText());
    }

    [Fact]
    public void Ctrl_Delete_on_the_last_row_clamps_the_cursor_to_the_rows_left()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.DeleteRowsKey));

        Assert.Equal(new[] { new[] { "1", "Ann" }, new[] { "2", "Bob" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal("row 2 / 2  col 1 / 2", session.Window.PositionText());
    }

    [Fact]
    public void Ctrl_Delete_deletes_the_selected_rows_and_clamps_the_cursor()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.CursorDown.WithShift),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.DeleteRowsKey));

        Assert.Equal(new[] { new[] { "3", "Cy" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Null(session.Window.Model.Position.AnchorRow);
        Assert.Equal("row 1 / 1  col 1 / 2", session.Window.PositionText());
    }

    [Fact]
    public void Alt_Down_moves_the_cursors_row_down_and_the_cursor_with_it()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.MoveDownKey));

        Assert.Equal(new[] { new[] { "2", "Bob" }, new[] { "1", "Ann" }, new[] { "3", "Cy" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal("row 2 / 3  col 1 / 2", session.Window.PositionText());
    }

    [Fact]
    public void Alt_Up_moves_the_cursors_row_up_and_the_cursor_with_it()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.MoveUpKey));

        Assert.Equal(new[] { new[] { "1", "Ann" }, new[] { "3", "Cy" }, new[] { "2", "Bob" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal("row 2 / 3  col 1 / 2", session.Window.PositionText());
    }

    [Fact]
    public void Alt_Up_on_the_first_row_and_Alt_Down_on_the_last_change_nothing()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.MoveUpKey),
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.MoveDownKey));

        Assert.Equal(Original, WindowFixture.Rows(session.Window.Document));
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void Alt_Down_moves_the_selected_rows_and_the_selection_with_them()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.CursorDown.WithShift),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.MoveDownKey));

        // The block of rows 1 and 2 passes row 3: the selection is now rows 2 and 3 (one-based), the cursor on the first of them.
        Assert.Equal(new[] { new[] { "3", "Cy" }, new[] { "1", "Ann" }, new[] { "2", "Bob" } }, WindowFixture.Rows(session.Window.Document));
        Assert.Equal(2, session.Window.Model.Position.AnchorRow);
        Assert.Equal(1, session.Window.Model.Position.Row);
        Assert.Equal("row 2 / 3  col 1 / 2", session.Window.PositionText());
    }

    [Fact]
    public void Each_row_operation_is_one_undo_step()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("rows.csv", Text);

        string[][] afterInsert = [["1", "Ann"], ["", ""], ["2", "Bob"], ["3", "Cy"]];
        string[][] afterDuplicate = [["1", "Ann"], ["2", "Bob"], ["2", "Bob"], ["3", "Cy"]];
        string[][] afterDelete = [["1", "Ann"], ["3", "Cy"]];
        string[][] afterMoveDown = [["1", "Ann"], ["3", "Cy"], ["2", "Bob"]];
        string[][] afterInsertAbove = [["1", "Ann"], ["2", "Bob"], ["", ""], ["3", "Cy"]];
        string[][] afterMoveUp = [["1", "Ann"], ["3", "Cy"], ["2", "Bob"]];

        // Each operation is followed by a check of the rows it made, then by its undo, which must give back the rows before it.
        WindowFixture.Session session = _fixture.Run(
            file,
            queue,
            null,
            null,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.InsertKey),
            (_, w) => Assert.Equal(afterInsert, WindowFixture.Rows(w.Document)),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl),
            (_, w) => Assert.Equal(Original, WindowFixture.Rows(w.Document)),

            // The undo put the cursor back on the row it was on.
            (_, w) => Assert.Equal(0, w.Model.Position.Row),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.CursorDown),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.DuplicateKey),
            (_, w) => Assert.Equal(afterDuplicate, WindowFixture.Rows(w.Document)),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl),
            (_, w) => Assert.Equal(Original, WindowFixture.Rows(w.Document)),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.DeleteRowsKey),
            (_, w) => Assert.Equal(afterDelete, WindowFixture.Rows(w.Document)),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl),
            (_, w) => Assert.Equal(Original, WindowFixture.Rows(w.Document)),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.MoveDownKey),
            (_, w) => Assert.Equal(afterMoveDown, WindowFixture.Rows(w.Document)),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl),
            (_, w) => Assert.Equal(Original, WindowFixture.Rows(w.Document)),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.CursorDown),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.InsertAboveKey),
            (_, w) => Assert.Equal(afterInsertAbove, WindowFixture.Rows(w.Document)),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl),
            (_, w) => Assert.Equal(Original, WindowFixture.Rows(w.Document)),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.MoveUpKey),
            (_, w) => Assert.Equal(afterMoveUp, WindowFixture.Rows(w.Document)),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl));

        Assert.Equal(Original, WindowFixture.Rows(session.Window.Document));
        Assert.False(session.Window.Document.IsDirty);
    }

    /// <inheritdoc/>
    public void Dispose() => _fixture.Dispose();
}
