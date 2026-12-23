using System.Runtime.Versioning;
using Csvedit.Core.Formulas;
using Csvedit.Core.Document;
using Csvedit.Tui;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

/// <summary>
/// The column commands of the window: Insert column left and right and Delete columns, run from shortcuts, the palette and a
/// right-click on a column's header. The tests cover the target columns (the selection, the rectangle, the cursor's column), the header names and the
/// cursor and selection after the change, the frozen count, one undo step, Esc and the busy refusal, the refusals (a read-only file, a row over the
/// field limit), and a command over a file whose index is still reading. The palette is watched by its title, and the background work is applied by
/// draining the window's queue.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ColumnCommandTests : IDisposable
{
    // The screen the windows run on: 80 by 24, with the message line on the row above the hints.
    private const int Width = 80;
    private const int Height = 24;
    private const int MessageRow = Height - 2;

    // A header of three names and two rows; the names are the header text the right-click finds on the screen.
    private const string Named = "c1,c2,c3\n1,2,3\n4,5,6\n";

    private readonly WindowFixture _fixture = new();

    // The windows of the runs, disposed with the test.
    private readonly List<MainWindow> _windows = [];

    [Fact]
    public void Cell_menu_previews_the_original_and_a_single_click_reverts_only_the_clicked_cell()
    {
        var queue = new PostQueue();
        var file = _fixture.Opened("data.csv", "id,name\n1,Ann\n2,Bob\n");
        var session = Run(file, queue, null, waitForIndex: true, drain: true,
            (_, window) =>
            {
                window.Document.Edit(o => o.SetCells(0, 1, [["Chris"], ["Dara"]]));
                window.Document.Edit(o => o.SetCells(1, 1, [["Edith"]]));
                window.DocumentChanged();
            },
            (app, window) => ClickMenuCommand(app, () => RightClickValue(app, window, "Edith"), "Revert to Bob"),
            (app, window) =>
            {
                Assert.Equal("id,name\n1,Chris\n2,Bob\n", Table(window));
                Assert.Contains("Bob", TerminalHarness.Snapshot(app, window, Width, Height).Text(3));
                app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey);
            },
            (app, window) =>
            {
                Assert.Equal("Edith", window.Document.Rows.Fields(1)[1]);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.RedoKey);
            });
        Assert.Equal("id,name\n1,Chris\n2,Bob\n", Table(session.Window));
    }

    [Theory]
    [InlineData("", "(empty)")]
    [InlineData("first\nsecond", "first↵second")]
    public void A_cell_revert_restores_the_full_original_and_removes_the_revert_command(string original, string preview)
    {
        var file = _fixture.Opened("data.csv", $"id,name\n1,\"{original}\"\n");
        var session = Run(file, new PostQueue(), null, waitForIndex: true, drain: true,
            (_, window) =>
            {
                window.Document.Edit(o => o.SetCells(0, 1, [["Changed"]]));
                window.DocumentChanged();
            },
            (app, window) => ClickMenuCommand(app, () => RightClickValue(app, window, "Changed"), $"Revert to {preview}"),
            (app, window) =>
            {
                Assert.Equal(original, window.Document.Rows.Fields(0)[1]);
                Assert.False(window.Document.IsDirty);
                bool opened = false;
                using var watch = new DialogWatch(app, "the cell menu", view => view is CommandPaletteDialog, dialog =>
                {
                    opened = true;
                    TerminalScreen menu = TerminalHarness.Snapshot(app, dialog, Width, Height);
                    Assert.DoesNotContain(Enumerable.Range(0, Height), row => menu.Text(row).Contains("Revert to", StringComparison.Ordinal));
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                });
                int x = TerminalHarness.Snapshot(app, window, Width, Height).Text(1).IndexOf("name", StringComparison.Ordinal);
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(x, 2) });
                watch.Finish();
                Assert.True(opened);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey);
            });
        Assert.Equal("Changed", session.Window.Document.Rows.Fields(0)[1]);
    }

    [Fact]
    public void Reverting_an_added_field_preserves_an_explicit_empty_field_to_its_left()
    {
        var file = _fixture.Opened("short.csv", "id,name,amount\n1\n");
        var session = Run(file, new PostQueue(), null, waitForIndex: true, drain: true,
            (_, window) =>
            {
                window.Document.Edit(o => o.SetCells(0, 1, [["", "543"]]));
                window.DocumentChanged();
            },
            (app, window) => ClickMenuCommand(app, () => RightClickValue(app, window, "543"), "Revert to (missing)"),
            (app, window) =>
            {
                Assert.Equal("id,name,amount\n1,\n", Table(window));
                app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey);
            });
        Assert.Equal("id,name,amount\n1,,543\n", Table(session.Window));
    }

    [Fact]
    public void Header_reverts_the_clicked_column_in_one_undo_step_and_preserves_other_edits()
    {
        var queue = new PostQueue();
        var file = _fixture.Opened("data.csv", Named);
        var session = Run(file, queue, null, waitForIndex: true, drain: true,
            (_, window) =>
            {
                window.Document.Edit(o => o.SetCells(0, 0, [["a", "b"], ["c", "d"]]));
                window.DocumentChanged();
            },
            (app, window) => ClickHeaderCommand(app, window, "c2", "Revert column", ""),
            (app, window) =>
            {
                Assert.Equal("c1,c2,c3\na,2,3\nc,5,6\n", Table(window));
                app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey);
            },
            (app, window) =>
            {
                Assert.Equal("c1,c2,c3\na,b,3\nc,d,6\n", Table(window));
                app.Keyboard.RaiseKeyDownEvent(MainWindow.RedoKey);
            });
        Assert.Equal("c1,c2,c3\na,2,3\nc,5,6\n", Table(session.Window));
    }

    private static void RightClickValue(IApplication app, MainWindow window, string value)
    {
        TerminalScreen screen = TerminalHarness.Snapshot(app, window, Width, Height);
        int y = screen.RowOf(value);
        int x = screen.Text(y).IndexOf(value, StringComparison.Ordinal);
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(x, y) });
    }

    [Theory]
    [InlineData("Insert column left", "", "c1,,c2,c3\n1,,2,3\n4,,5,6\n")]
    [InlineData("Insert column right", "", "c1,c2,,c3\n1,2,,3\n4,5,,6\n")]
    [InlineData("Delete columns", "Delete", "c1,c3\n1,3\n4,6\n")]
    public void A_single_click_on_a_header_menu_command_runs_it_on_the_clicked_column(string command, string filter, string expected)
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);
        WindowFixture.Session session = Run(file, queue, null, waitForIndex: true, drain: true,
            (app, window) => ClickHeaderCommand(app, window, "c2", command, filter),
            (app, window) => WaitForMessage(queue, app, window, command == "Delete columns" ? "Deleted 1 column" : "Inserted 1 column"));
        Assert.Equal(expected, Table(session.Window));
    }

    [Fact]
    public void The_palette_lists_the_column_commands_after_the_row_commands_with_insertion_and_deletion_shortcuts()
    {
        List<PaletteCommand> commands = CsveditHints.GridCommands().ToList();
        int rowsEnd = commands.FindIndex(command => command.Name == "Move rows down");

        Assert.Equal(new[] { "Insert column left", "Insert column right", "Delete columns" }, commands.Skip(rowsEnd + 1).Take(3).Select(command => command.Name));
        Assert.Equal(new[] { "^⇧;", "^;", "^Del" }, commands.Skip(rowsEnd + 1).Take(3).Select(command => command.KeyText));
        Assert.Equal(
            new[] { MainWindow.InsertLeftKey, MainWindow.InsertRightKey, MainWindow.DeleteColumnsKey },
            commands.Skip(rowsEnd + 1).Take(3).Select(command => command.Key));
    }

    [Fact]
    public void Insert_column_right_on_a_new_file_from_the_palette_adds_a_column_moves_the_cursor_into_it_and_the_save_ends_each_line_with_a_delimiter()
    {
        string path = _fixture.NewPath("new.csv");
        var queue = new PostQueue();

        WindowFixture.Session session = Run(
            WindowFixture.NewFile(path),
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) =>
            {
                foreach (char letter in "value")
                {
                    app.Keyboard.RaiseKeyDownEvent(new Key(letter));
                }

                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            },
            (app, _) => ChooseCommand(app, "Insert column right"),
            (app, window) => WaitForMessage(queue, app, window, "Inserted 1 column"),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.SaveKey),
            (app, window) => WaitForMessage(queue, app, window, "Saved"),
            // The rows are the index's: after the save the index of the written file is read again, so the rows are counted once it is complete.
            (_, window) => queue.WaitUntil(() => window.Document.Index.Complete && !window.Document.IsBusy));

        Assert.Equal("value,\n", Table(session.Window));
        Assert.Equal(1, session.Window.Model.Position.Column);
        Assert.Equal(new[] { "value," }, File.ReadAllLines(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Insert_column_left_of_two_selected_columns_inserts_two_empty_columns_before_the_lowest_and_selects_them(bool shortcut)
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) => SelectColumnsOneAndTwo(app),
            (app, _) =>
            {
                if (shortcut) app.Keyboard.RaiseKeyDownEvent(InsertKeys.ColumnLeft);
                else ChooseCommand(app, "Insert column left");
            },
            (app, window) => WaitForMessage(queue, app, window, "Inserted 2 columns"));

        Assert.Equal("c1,,,c2,c3\n1,,,2,3\n4,,,5,6\n", Table(session.Window));
        Assert.Equal(1, session.Window.Model.Position.Column);
        Assert.Empty(session.Window.Model.Selection.SelectedColumns);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Insert_column_right_of_two_selected_columns_inserts_two_empty_columns_after_the_highest(bool shortcut)
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) => SelectColumnsOneAndTwo(app),
            (app, _) =>
            {
                if (shortcut) app.Keyboard.RaiseKeyDownEvent(InsertKeys.Column);
                else ChooseCommand(app, "Insert column right");
            },
            (app, window) => WaitForMessage(queue, app, window, "Inserted 2 columns"));

        Assert.Equal("c1,c2,c3,,\n1,2,3,,\n4,5,6,,\n", Table(session.Window));
        Assert.Equal(3, session.Window.Model.Position.Column);
        Assert.Empty(session.Window.Model.Selection.SelectedColumns);
    }

    [Fact]
    public void Undo_and_redo_of_an_insert_select_no_header()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);
        Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(InsertKeys.Column),
            (app, window) => WaitForMessage(queue, app, window, "Inserted 1 column"),
            (app, window) =>
            {
                Assert.Equal(1, window.Model.Position.Column);
                Assert.Empty(window.Model.Selection.SelectedColumns);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey);
                Assert.Equal(Named, Table(window));
                Assert.Empty(window.Model.Selection.SelectedColumns);

                // The cursor is back where the column was inserted, and with the redo where it was before the undo.
                Assert.Equal((0, 0), (window.Model.Position.Row, window.Model.Position.Column));
                app.Keyboard.RaiseKeyDownEvent(MainWindow.RedoKey);
                Assert.Equal((1, 1), (window.Model.Position.Row, window.Model.Position.Column));
                Assert.Equal("c1,,c2,c3\n1,,2,3\n4,,5,6\n", Table(window));
                Assert.Empty(window.Model.Selection.SelectedColumns);

                // A header selected in between is not passed on to the column that takes its number.
                window.Model.Selection.ToggleColumn(1);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey);
                Assert.Equal(Named, Table(window));
                Assert.Empty(window.Model.Selection.SelectedColumns);

                // An undo that leaves the columns as they are keeps the selection.
                window.Model.Position.Row = 0;
                app.Keyboard.RaiseKeyDownEvent(MainWindow.InsertKey);
                window.Model.Selection.ToggleColumn(1);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey);
                Assert.Equal([1], window.Model.Selection.SelectedColumns);
            });
    }

    [Fact]
    public void Without_a_header_the_inserted_column_takes_a_letter_and_the_names_after_it_shift()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", "1,2,3\n4,5,6\n");
        CsvLayout layout = file.Guess.Layout! with { HasHeader = false };

        WindowFixture.Session session = Run(
            file,
            queue,
            layout,
            waitForIndex: true,
            drain: true,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.CursorRight),
            (app, _) => ChooseCommand(app, "Insert column left"),
            (app, window) => WaitForMessage(queue, app, window, "Inserted 1 column"));

        Assert.Equal("1,,2,3\n4,,5,6\n", Table(session.Window));
        Assert.Equal(1, session.Window.Model.Layout.HeaderRows);
        Assert.Equal("B", session.Window.Model.Layout.Data.Header(1));
        Assert.Equal("C", session.Window.Model.Layout.Data.Header(2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Delete_columns_with_no_selection_deletes_the_cursors_column_and_the_cursor_stays_at_its_index(bool shortcut)
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.CursorRight),
            (app, _) =>
            {
                if (!shortcut)
                {
                    ChooseCommand(app, "Delete columns");
                    return;
                }

                // xterm and tmux encode Ctrl+Delete as CSI 3;5~.
                var key = new Terminal.Gui.Drivers.CsiKeyPattern().GetKey("\u001b[3;5~");
                Assert.Equal(Key.Delete.WithCtrl, key);
                app.Keyboard.RaiseKeyDownEvent(key!);
            },
            (app, window) => WaitForMessage(queue, app, window, "Deleted 1 column"));

        Assert.Equal("c1,c3\n1,3\n4,6\n", Table(session.Window));
        Assert.Equal(1, session.Window.Model.Position.Column);
        Assert.Empty(session.Window.Model.Selection.SelectedColumns);
    }

    [Fact]
    public void Delete_columns_removes_every_selected_column_not_only_the_cursors()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(MainWindow.SelectColumnKey);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.SelectColumnKey);
            },
            (app, _) => ChooseCommand(app, "Delete columns"),
            (app, window) => WaitForMessage(queue, app, window, "Deleted 2 columns"));

        Assert.Equal("c2\n2\n5\n", Table(session.Window));
        Assert.Equal(0, session.Window.Model.Position.Column);
    }

    /// <summary>Checks that a file-only delete keeps a surviving cursor and remaps the selection and frozen prefix.</summary>
    [Fact]
    public void Delete_columns_keeps_a_surviving_cursor_on_its_column()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(MainWindow.SelectColumnKey);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
            },
            (app, window) =>
            {
                window.Model.Position.FrozenColumns = 2;
                app.Keyboard.RaiseKeyDownEvent(MainWindow.DeleteColumnsKey);
            },
            (app, window) => WaitForMessage(queue, app, window, "Deleted 1 column"));

        Assert.Equal("c2,c3\n2,3\n5,6\n", Table(session.Window));
        Assert.Equal(1, session.Window.Model.Position.Column);
        Assert.Equal(1, session.Window.Model.Position.FrozenColumns);
        Assert.Empty(session.Window.Model.Selection.SelectedColumns);
    }

    [Fact]
    public void Delete_columns_over_a_rectangle_removes_the_rectangles_columns_for_all_its_rows()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown.WithShift);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight.WithShift);
            },
            (app, _) => ChooseCommand(app, "Delete columns"),
            (app, window) => WaitForMessage(queue, app, window, "Deleted 2 columns"));

        Assert.Equal("c3\n3\n6\n", Table(session.Window));
    }

    [Fact]
    public void A_frozen_count_moves_with_an_insert_before_it()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.FreezeKey);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorLeft);
            },
            (app, _) => ChooseCommand(app, "Insert column left"),
            (app, window) => WaitForMessage(queue, app, window, "Inserted 1 column"));

        Assert.Equal(3, session.Window.Model.Position.FrozenColumns);
        Assert.Equal(",c1,c2,c3\n,1,2,3\n,4,5,6\n", Table(session.Window));
    }

    [Fact]
    public void A_frozen_count_is_not_moved_by_an_insert_after_it()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.FreezeKey);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
            },
            (app, _) => ChooseCommand(app, "Insert column right"),
            (app, window) => WaitForMessage(queue, app, window, "Inserted 1 column"));

        Assert.Equal(2, session.Window.Model.Position.FrozenColumns);
    }

    [Fact]
    public void A_frozen_count_drops_by_the_deleted_columns_before_it()
    {
        // Four columns, three frozen: the count stays below the column count after the delete, so the layout's clamp does not hide the change.
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", "c1,c2,c3,c4\n1,2,3,4\n");

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.FreezeKey);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorLeft);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorLeft);
            },
            (app, _) => ChooseCommand(app, "Delete columns"),
            (app, window) => WaitForMessage(queue, app, window, "Deleted 1 column"));

        Assert.Equal(2, session.Window.Model.Position.FrozenColumns);
        Assert.Equal("c2,c3,c4\n2,3,4\n", Table(session.Window));
    }

    [Fact]
    public void One_undo_returns_the_columns_and_one_redo_applies_them_again()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);
        const string inserted = "c1,,c2,c3\n1,,2,3\n4,,5,6\n";

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.CursorRight),
            (_, window) => window.Model.SetColumnType([1], CsvColumnType.Text),
            (app, _) => ChooseCommand(app, "Insert column left"),
            (app, window) => WaitForMessage(queue, app, window, "Inserted 1 column"),
            (_, window) =>
            {
                Assert.Equal(CsvColumnType.Auto, window.Model.ColumnTypeOverride(1));
                Assert.Equal(CsvColumnType.Text, window.Model.ColumnTypeOverride(2));
            },
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey),
            (_, window) => queue.WaitUntil(() => Table(window) == Named),
            (_, window) => Assert.Equal(CsvColumnType.Text, window.Model.ColumnTypeOverride(1)),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.RedoKey),
            (_, window) => queue.WaitUntil(() => Table(window) == inserted));

        Assert.Equal(CsvColumnType.Text, session.Window.Model.ColumnTypeOverride(2));
        Assert.Equal(inserted, Table(session.Window));
    }

    [Fact]
    public void Esc_during_a_running_insert_shows_cancelling_then_the_cancelled_outcome_and_changes_nothing()
    {
        // The steps drain nothing, so the job's completion waits in the queue and Esc is pressed while the insert runs: the cancel arrives before the
        // result is applied, so the outcome is the cancellation.
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: false,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.InsertRightKey),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Esc),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy));

        Assert.Equal("Inserting columns… 0 rows — Esc cancels", WindowFixture.MessageLeft(session.Screens[1].Text(MessageRow)));
        Assert.Equal("Cancelling…", WindowFixture.MessageLeft(session.Screens[2].Text(MessageRow)));
        Assert.Equal("Insert columns cancelled", WindowFixture.MessageLeft(session.Screens[^1].Text(MessageRow)));
        Assert.False(session.Window.Document.IsBusy);
        Assert.Equal(Named, Table(session.Window));
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void A_delete_refuses_while_an_insert_runs_with_the_busy_message_and_the_insert_is_kept()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: false,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.InsertRightKey),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.DeleteColumnsKey),
            (_, window) => queue.WaitUntil(() => !window.Document.IsBusy));

        Assert.Equal("Please wait: inserting columns.", WindowFixture.MessageLeft(session.Screens[2].Text(MessageRow)));
        Assert.Equal("c1,,c2,c3\n1,,2,3\n4,,5,6\n", Table(session.Window));
    }

    [Fact]
    public void A_column_command_waits_for_the_index_with_the_progress_and_then_runs()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);

        WindowFixture.Session session = Run(
            file,
            queue,
            file.Guess.Layout!,
            waitForIndex: false,
            drain: false,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.InsertRightKey),
            (_, window) => queue.WaitUntil(() => window.Document.IsDirty && !window.Document.IsBusy));

        Assert.Equal("Reading the file… 0 rows", WindowFixture.MessageLeft(session.Screens[1].Text(MessageRow)));
        Assert.Equal("c1,,c2,c3\n1,,2,3\n4,,5,6\n", Table(session.Window));
    }

    [SkippableFact]
    [UnsupportedOSPlatform("windows")]
    public void A_read_only_file_refuses_an_insert_with_its_message_and_changes_nothing()
    {
        var queue = new PostQueue();
        OpenedCsv file = ReadOnlyFile("data.csv");

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.InsertRightKey),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.DeleteColumnsKey));

        Assert.Equal(MainWindow.ReadOnlyMessage, WindowFixture.MessageLeft(session.Screens[^1].Line(MessageRow)));
        Assert.Equal(Named, Table(session.Window));
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void A_row_with_more_than_1000_fields_refuses_the_insert_with_the_core_message_and_leaves_the_file_unchanged()
    {
        var queue = new PostQueue();
        string wide = string.Join(',', Enumerable.Repeat("x", 1001));
        OpenedCsv file = _fixture.Opened("data.csv", "h\n" + wide + "\n");

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.InsertRightKey),
            (app, window) => WaitForMessage(queue, app, window, "Row 1 has more than 1,000 fields"));

        Assert.Equal("h\n" + wide + "\n", File.ReadAllText(file.Path));
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void A_right_click_on_a_header_lists_column_commands_and_Delete_columns_deletes_that_column()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);
        List<string> listed = [];

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, window) => Choose(app, () => RightClickHeader(app, window, "c2"), "Delete columns", screen => listed.AddRange(ListedNames(screen))),
            (app, window) => WaitForMessage(queue, app, window, "Deleted 1 column"));

        Assert.Equal(new[] { "Insert column left", "Insert column right", "Delete columns", "Set column type" }, listed);
        Assert.Equal("c1,c3\n1,3\n4,6\n", Table(session.Window));
    }

    [Fact]
    public void A_right_click_on_a_column_inside_a_multi_column_selection_keeps_the_selection_and_deletes_all_of_it()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(MainWindow.SelectColumnKey);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                app.Keyboard.RaiseKeyDownEvent(MainWindow.SelectColumnKey);
            },
            (app, window) => Choose(app, () => RightClickHeader(app, window, "c1"), "Delete columns"),
            (app, window) => WaitForMessage(queue, app, window, "Deleted 2 columns"));

        Assert.Equal("c3\n3\n6\n", Table(session.Window));
    }

    [Fact]
    public void A_header_command_outside_the_selection_applies_only_to_the_clicked_column()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);

        WindowFixture.Session session = Run(
            file,
            queue,
            null,
            waitForIndex: true,
            drain: true,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.SelectColumnKey),
            (app, window) => Choose(app, () => RightClickHeader(app, window, "c3"), "Delete columns"),
            (app, window) => WaitForMessage(queue, app, window, "Deleted 1 column"));

        Assert.Equal("c1,c2\n1,2\n4,5\n", Table(session.Window));
    }

    [Fact]
    public void Dismissing_a_header_menu_with_the_close_button_preserves_cursor_range_and_column_selection()
    {
        OpenedCsv file = _fixture.Opened("data.csv", Named);
        Run(file, new PostQueue(), null, waitForIndex: true, drain: true,
            (_, window) =>
            {
                window.Model.Position.Row = 0;
                window.Model.Position.Column = 0;
                window.Model.Position.AnchorRow = 1;
                window.Model.Position.AnchorColumn = 1;
                window.Model.Selection.ToggleColumn(0);
            },
            (app, window) =>
            {
                using var watch = new DialogWatch(app, "the header menu", view => view is CommandPaletteDialog, dialog =>
                {
                    TerminalScreen screen = TerminalHarness.Snapshot(app, dialog, Width, Height);
                    int y = screen.RowOf("X");
                    int x = screen.Text(y).IndexOf("X", StringComparison.Ordinal);
                    Assert.True(x >= 0);
                    app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(x, y) });
                });
                RightClickHeader(app, window, "c3");
                watch.Finish();
                Assert.Equal(0, window.Model.Position.Row);
                Assert.Equal(0, window.Model.Position.Column);
                Assert.Equal(1, window.Model.Position.AnchorRow);
                Assert.Equal(1, window.Model.Position.AnchorColumn);
                Assert.Equal([0], window.Model.Selection.SelectedColumns);
                Assert.Equal(Named, Table(window));
            });
    }

    [Fact]
    public void An_unmodified_cell_menu_lists_grouped_commands_avoids_the_cell_and_escape_changes_nothing()
    {
        OpenedCsv file = _fixture.Opened("data.csv", Named);
        Run(file, new PostQueue(), null, waitForIndex: true, drain: true,
            (app, window) =>
            {
                TerminalScreen before = TerminalHarness.Snapshot(app, window, Width, Height);
                int y = before.RowOf("5");
                int x = before.Text(y).IndexOf("5", StringComparison.Ordinal);
                Assert.True(x >= 0);
                using var watch = new DialogWatch(app, "the cell menu", view => view is CommandPaletteDialog, dialog =>
                {
                    TerminalScreen menu = TerminalHarness.Snapshot(app, dialog, Width, Height);
                    string[] rows = Enumerable.Range(0, Height).Select(menu.Text).ToArray();
                    foreach (string command in new[] { "Edit cell", "Copy", "Show value", "Insert column left", "Insert column right", "Delete columns", "Set column type", "Insert row below", "Delete rows" })
                    {
                        Assert.Contains(rows, row => row.Contains(command, StringComparison.Ordinal));
                    }
                    Assert.Contains("^Enter", menu.Text(menu.RowOf("Fill down")), StringComparison.Ordinal);
                    Assert.NotEqual(menu.At("Fill down").Foreground, menu.At("^Enter").Foreground);
                    Assert.Equal(menu.At("Fill down").Background, menu.At("^Enter").Background);
                    Assert.True(rows.Count(row => row.Contains('─')) >= 2);
                    Assert.False(dialog.FrameToScreen().Contains(x, y));
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                });
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(x, y) });
                watch.Finish();
                Assert.Equal(0, window.Model.Position.Row);
                Assert.Equal(0, window.Model.Position.Column);
                Assert.Null(window.Model.Position.AnchorRow);
                Assert.Null(window.Model.Position.AnchorColumn);
                Assert.Empty(window.Model.Selection.SelectedColumns);
                Assert.Equal(Named, Table(window));
                Assert.False(window.Document.IsDirty);
            });
    }

    [Fact]
    public void A_cell_menu_row_command_targets_the_clicked_row()
    {
        OpenedCsv file = _fixture.Opened("data.csv", Named);
        WindowFixture.Session session = Run(file, new PostQueue(), null, waitForIndex: true, drain: true,
            (app, window) => Choose(app, () => RightClickValue(app, window, "5"), "Insert row below"));
        Assert.Equal("c1,c2,c3\n1,2,3\n4,5,6\n,,\n", Table(session.Window));
    }

    [Fact]
    public void A_cell_menu_column_command_targets_the_clicked_column()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);
        WindowFixture.Session session = Run(file, queue, null, waitForIndex: true, drain: true,
            (app, window) => Choose(app, () => RightClickValue(app, window, "5"), "Delete columns"),
            (app, window) => WaitForMessage(queue, app, window, "Deleted 1 column"));
        Assert.Equal("c1,c3\n1,3\n4,6\n", Table(session.Window));
    }

    [Fact]
    public void Set_column_type_applies_to_selected_columns_and_Auto_clears_the_override()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);
        WindowFixture.Session session = Run(file, queue, null, waitForIndex: true, drain: true,
            (app, _) => SelectColumnsOneAndTwo(app),
            (app, _) => ChooseType(app, () => ChooseCommand(app, "Set column type"), "Text", click: true),
            (_, window) =>
            {
                Assert.Equal(CsvColumnType.Auto, window.Model.ColumnTypeOverride(0));
                Assert.Equal(CsvColumnType.Text, window.Model.ColumnTypeOverride(1));
                Assert.Equal(CsvColumnType.Text, window.Model.ColumnTypeOverride(2));
            },
            (app, _) => ChooseType(app, () => app.Keyboard.RaiseKeyDownEvent(MainWindow.SetColumnTypeKey), "Auto"));

        Assert.Equal(CsvColumnType.Auto, session.Window.Model.ColumnTypeOverride(1));
        Assert.Equal(CsvColumnType.Auto, session.Window.Model.ColumnTypeOverride(2));
        Assert.Equal(Named, Table(session.Window));
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void Cancelling_the_column_type_picker_keeps_the_override()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);
        WindowFixture.Session session = Run(file, queue, null, waitForIndex: true, drain: true,
            (app, _) => ChooseType(app, () => app.Keyboard.RaiseKeyDownEvent(MainWindow.SetColumnTypeKey), "Text"),
            (app, _) => ChooseType(app, () => app.Keyboard.RaiseKeyDownEvent(MainWindow.SetColumnTypeKey), null));

        Assert.Equal(CsvColumnType.Text, session.Window.Model.ColumnTypeOverride(0));
        Assert.Equal(Named, Table(session.Window));
    }

    [Fact]
    public void Header_menu_sets_the_clicked_column_type()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("data.csv", Named);
        WindowFixture.Session session = Run(file, queue, null, waitForIndex: true, drain: true,
            (app, window) => ChooseType(app,
                () => Choose(app, () => RightClickHeader(app, window, "c2"), "Set column type"), "Integer"));

        Assert.Equal(CsvColumnType.Auto, session.Window.Model.ColumnTypeOverride(0));
        Assert.Equal(CsvColumnType.Integer, session.Window.Model.ColumnTypeOverride(1));
        Assert.Equal(Named, Table(session.Window));
    }

    [Fact]
    public void Date_type_requires_a_valid_explicit_format_and_cancel_keeps_the_previous_format()
    {
        var queue = new PostQueue();
        OpenedCsv file = _fixture.Opened("dates.csv", "date\n01/02/2024\n");
        WindowFixture.Session session = Run(file, queue, null, waitForIndex: true, drain: true,
            (app, _) => ChooseDateFormat(app, "dd/MM/yyyy", cancel: false),
            (_, window) =>
            {
                Assert.Equal(CsvColumnType.Date, window.Model.ColumnTypeOverride(0));
                Assert.Equal("dd/MM/yyyy", window.Model.Data.DateFormat(0));
            },
            (app, _) => ChooseDateFormat(app, "MM/dd/yyyy", cancel: true));

        Assert.Equal("dd/MM/yyyy", session.Window.Model.Data.DateFormat(0));
        Assert.Equal("date\n01/02/2024\n", Table(session.Window));
        Assert.False(session.Window.Document.IsDirty);
    }

    private static void ChooseDateFormat(IApplication app, string format, bool cancel)
    {
        using var prompt = new DialogWatch(app, "the date format prompt", view => view is Dialog<string?> { Title: "Date format" }, dialog =>
        {
            try
            {
                var field = dialog.SubViews.OfType<TextField>().Single();
                if (cancel)
                {
                    Assert.Equal("dd/MM/yyyy", field.Text);
                }
                else
                {
                    field.Text = "invalid";
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                    Assert.Same(dialog, app.TopRunnableView);
                }

                field.Text = format;
                app.Keyboard.RaiseKeyDownEvent(cancel ? Key.Esc : Key.Enter);
            }
            finally
            {
                if (app.TopRunnableView == dialog && dialog is IRunnable runnable)
                {
                    app.RequestStop(runnable);
                }
            }
        });
        ChooseType(app, () => app.Keyboard.RaiseKeyDownEvent(MainWindow.SetColumnTypeKey), "Date");
        prompt.Finish();
    }

    private static void ChooseType(IApplication app, Action open, string? type, bool click = false)
    {
        using var picker = new DialogWatch(app, "the column type picker", view => view is Dialog<int?> { Title: "Set column type" }, dialog =>
        {
            try
            {
                if (type is null)
                {
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                    return;
                }

                foreach (char letter in type)
                {
                    app.Keyboard.RaiseKeyDownEvent(new Key(letter));
                }

                if (click)
                {
                    var list = dialog.SubViews.OfType<ListView>().Single();
                    System.Drawing.Rectangle bounds = list.ViewportToScreen();
                    app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(bounds.X, bounds.Y) });
                }
                else
                {
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                }
            }
            finally
            {
                if (app.TopRunnableView == dialog && dialog is IRunnable runnable)
                {
                    app.RequestStop(runnable);
                }
            }
        });
        open();
        picker.Finish();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (MainWindow window in _windows)
        {
            window.Dispose();
        }

        _fixture.Dispose();
    }

    // Runs the window on the 80 by 24 screen with the layout given (the file's guess when null), and drains the queue before each step unless
    // drain is false. The window is kept until the test is disposed, so that its document can be read after the run.
    private WindowFixture.Session Run(
        OpenedCsv file,
        PostQueue queue,
        CsvLayout? layout,
        bool waitForIndex,
        bool drain,
        params Action<IApplication, MainWindow>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);
        var host = new FakeEditorHost(app);
        var window = new MainWindow(file, host, layout ?? file.Guess.Layout!, 0, new LayoutMemory(null), queue.Post, (_, _) => () => { }, null, watchDisk: false);
        host.Window = window;
        var editor = new CsvEditorSession(window, file.Path);
        editor.Activate();
        window.WriteRaw = _ => { };
        _windows.Add(window);
        if (waitForIndex)
        {
            queue.WaitUntil(() => window.Document.Index.Complete);
        }

        List<TerminalScreen> screens = TerminalHarness.RunWindow(
            app,
            window,
            Width,
            Height,
            steps.Select(step => (Action)(() =>
            {
                if (drain)
                {
                    queue.Drain();
                }

                step(app, window);
            })).ToArray());
        return new WindowFixture.Session(screens, window, host, editor);
    }

    // Selects the second and third columns (the cursor starts on the first): the cursor moves to column 1, selects it, moves to column 2 and selects
    // it too.
    private static void SelectColumnsOneAndTwo(IApplication app)
    {
        app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
        app.Keyboard.RaiseKeyDownEvent(MainWindow.SelectColumnKey);
        app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
        app.Keyboard.RaiseKeyDownEvent(MainWindow.SelectColumnKey);
    }

    // Right-clicks the name row of the header, below the letters and types.
    private static void RightClickHeader(IApplication app, MainWindow window, string name)
    {
        TerminalScreen screen = TerminalHarness.Snapshot(app, window, Width, Height);
        int column = screen.Text(1).IndexOf(name, StringComparison.Ordinal);
        Assert.True(column >= 0, $"The header {name} is not on the screen.");
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(column, 1) });
    }

    private static void ClickHeaderCommand(IApplication app, MainWindow window, string header, string command, string filter) =>
        ClickMenuCommand(app, () => RightClickHeader(app, window, header), command, filter);

    private static void ClickMenuCommand(IApplication app, Action open, string command, string filter = "")
    {
        using var palette = new DialogWatch(app, "the command palette", view => view is CommandPaletteDialog, dialog =>
        {
            try
            {
                foreach (char letter in filter)
                {
                    app.Keyboard.RaiseKeyDownEvent(new Key(letter));
                }

                if (filter.Length > 0)
                {
                    var list = dialog.SubViews.OfType<ListView>().Single();
                    System.Drawing.Rectangle bounds = list.ViewportToScreen();
                    app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(bounds.X, bounds.Y + 1) });
                    Assert.Same(dialog, app.TopRunnableView);
                    Assert.Null(((Dialog<int?>)dialog).Result);
                }

                TerminalScreen screen = TerminalHarness.Snapshot(app, dialog, Width, Height);
                int row = Enumerable.Range(0, Height).First(index => screen.Text(index).Contains(command, StringComparison.Ordinal));
                int column = screen.Text(row).IndexOf(command, StringComparison.Ordinal);
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(column, row) });
            }
            finally
            {
                if (app.TopRunnableView == dialog && dialog is IRunnable runnable)
                {
                    app.RequestStop(runnable);
                }
            }
        });
        open();
        palette.Finish();
    }

    // Opens the palette with Ctrl+F1 and chooses a command by its name, typed into the filter, then Enter.
    private static void ChooseCommand(IApplication app, string name) =>
        Choose(app, () => app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey), name);

    // Runs an action that opens the palette (the key, or a right-click on a header), and in the same step chooses the named command in it. The
    // palette is watched by its title, so one that does not open fails the test; the screen is read once it shows, for the names it lists.
    private static void Choose(IApplication app, Action open, string name, Action<TerminalScreen>? whileOpen = null)
    {
        using var palette = new DialogWatch(app, "the command palette", view => view is CommandPaletteDialog, dialog =>
        {
            try
            {
                whileOpen?.Invoke(TerminalHarness.Snapshot(app, dialog, Width, Height));
                foreach (char letter in name)
                {
                    app.Keyboard.RaiseKeyDownEvent(new Key(letter));
                }

                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            }
            finally
            {
                if (app.TopRunnableView == dialog && dialog is IRunnable runnable)
                {
                    app.RequestStop(runnable);
                }
            }
        });
        open();
        palette.Finish();
    }

    // The names of the commands checked in the header's palette, plus a grid-only command.
    private static IEnumerable<string> ListedNames(TerminalScreen screen) =>
        new[] { "Insert column left", "Insert column right", "Delete columns", "Set column type", "Revert column", "Next cell" }
            .Where(name => Enumerable.Range(0, Height).Any(row => screen.Text(row).Contains(name, StringComparison.Ordinal)));

    // Waits until the message line shows the text: the result of a job is applied when the queue is drained, and a message says when it is.
    private static void WaitForMessage(PostQueue queue, IApplication app, MainWindow window, string text) =>
        queue.WaitUntil(() => TerminalHarness.Snapshot(app, window, Width, Height).Text(MessageRow).StartsWith(text, StringComparison.Ordinal));

    // The header and the data rows of the document, as their fields joined with commas and line feeds (the header only when the layout has one).
    // The fields are not quoted, so the texts of these tests (no quotes or commas in a value) are compared as they are.
    private static string Table(MainWindow window)
    {
        CsvDocument document = window.Document;
        var lines = new List<string>();
        if (document.Layout.HasHeader)
        {
            lines.Add(string.Join(',', document.Rows.HeaderFields));
        }

        lines.AddRange(Enumerable.Range(0, document.RowCount).Select(row => string.Join(',', document.Rows.Fields(row))));
        return string.Concat(lines.Select(line => line + "\n"));
    }

    // The file of a path, made read-only as the editing tests make one. Skipped where the Unix mode does not make a file read-only.
    [UnsupportedOSPlatform("windows")]
    private OpenedCsv ReadOnlyFile(string name)
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "A read-only file is made with its Unix mode, which is only tested on Linux.");
        Skip.If(Environment.UserName == "root", "Root writes a read-only file, so the file cannot be read-only here.");

        string path = _fixture.WriteFile(name, Named);
        File.SetUnixFileMode(path, UnixFileMode.UserRead);
        (OpenedCsv? file, string? error) = CsveditHost.TryLoad(path);
        Assert.Null(error);
        return file!;
    }
}
