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
/// The column commands of the window: Insert column left and right and Delete columns, run from the palette (through their carrier keys) and from a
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
    public void The_palette_lists_the_column_commands_after_the_row_commands_with_no_key_text_and_their_own_keys()
    {
        List<PaletteCommand> commands = CsveditHints.GridCommands().ToList();
        int rowsEnd = commands.FindIndex(command => command.Name == "Move rows down");

        Assert.Equal(new[] { "Insert column left", "Insert column right", "Delete columns" }, commands.Skip(rowsEnd + 1).Take(3).Select(command => command.Name));
        Assert.All(commands.Skip(rowsEnd + 1).Take(3), command => Assert.Equal(string.Empty, command.KeyText));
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

    [Fact]
    public void Insert_column_left_of_two_selected_columns_inserts_two_empty_columns_before_the_lowest_and_selects_them()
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
            (app, _) => ChooseCommand(app, "Insert column left"),
            (app, window) => WaitForMessage(queue, app, window, "Inserted 2 columns"));

        Assert.Equal("c1,,,c2,c3\n1,,,2,3\n4,,,5,6\n", Table(session.Window));
        Assert.Equal(1, session.Window.Model.Position.Column);
        Assert.Equal(new[] { 1, 2 }, session.Window.Model.Selection.SelectedColumns.Order());
    }

    [Fact]
    public void Insert_column_right_of_two_selected_columns_inserts_two_empty_columns_after_the_highest()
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
            (app, _) => ChooseCommand(app, "Insert column right"),
            (app, window) => WaitForMessage(queue, app, window, "Inserted 2 columns"));

        Assert.Equal("c1,c2,c3,,\n1,2,3,,\n4,5,6,,\n", Table(session.Window));
        Assert.Equal(3, session.Window.Model.Position.Column);
        Assert.Equal(new[] { 3, 4 }, session.Window.Model.Selection.SelectedColumns.Order());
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
        Assert.Equal("B", session.Window.Model.Layout.Data.Header(1));
        Assert.Equal("C", session.Window.Model.Layout.Data.Header(2));
    }

    [Fact]
    public void Delete_columns_with_no_selection_deletes_the_cursors_column_and_the_cursor_stays_at_its_index()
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
            (app, _) => ChooseCommand(app, "Delete columns"),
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
        Assert.Equal([0], session.Window.Model.Selection.SelectedColumns);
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
            (app, _) => ChooseCommand(app, "Insert column left"),
            (app, window) => WaitForMessage(queue, app, window, "Inserted 1 column"),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.UndoKey),
            (_, window) => queue.WaitUntil(() => Table(window) == Named),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.RedoKey),
            (_, window) => queue.WaitUntil(() => Table(window) == inserted));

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

        Assert.Equal("Inserting columns… 0 rows — Esc cancels", session.Screens[1].Text(MessageRow));
        Assert.Equal("Cancelling…", session.Screens[2].Text(MessageRow));
        Assert.Equal("Insert columns cancelled", session.Screens[^1].Text(MessageRow));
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

        Assert.Equal("Please wait: inserting columns.", session.Screens[2].Text(MessageRow));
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

        Assert.Equal("Reading the file… 0 rows", session.Screens[1].Text(MessageRow));
        Assert.Equal("c1,,c2,c3\n1,,2,3\n4,,5,6\n", Table(session.Window));
    }

    [SkippableFact]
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

        Assert.Equal(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow));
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
            (app, window) => WaitForMessage(queue, app, window, "Row 1 has more than 1,000 fields; columns cannot be inserted or deleted."));

        Assert.Equal("h\n" + wide + "\n", File.ReadAllText(file.Path));
        Assert.False(session.Window.Document.IsDirty);
    }

    [Fact]
    public void A_right_click_on_a_header_lists_the_three_column_commands_and_Delete_columns_deletes_that_column()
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

        Assert.Equal(new[] { "Insert column left", "Insert column right", "Delete columns" }, listed);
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
    public void A_right_click_on_a_column_outside_the_selection_selects_only_that_column()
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
        var window = new MainWindow(file, layout ?? file.Guess.Layout!, 0, new LayoutMemory(null), () => (PickOutcome.Back, null), queue.Post, (_, _) => () => { }, null, watchDisk: false);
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
        return new WindowFixture.Session(screens, window);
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

    // Right-clicks the header cell of the named column on the screen (the header is the grid's first row, the second row of the window).
    private static void RightClickHeader(IApplication app, MainWindow window, string name)
    {
        TerminalScreen screen = TerminalHarness.Snapshot(app, window, Width, Height);
        int column = screen.Text(1).IndexOf(name, StringComparison.Ordinal);
        Assert.True(column >= 0, $"The header {name} is not on the screen.");
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(column, 1) });
    }

    // Opens the palette with Ctrl+F1 and chooses a command by its name, typed into the filter, then Enter.
    private static void ChooseCommand(IApplication app, string name) =>
        Choose(app, () => app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey), name);

    // Runs an action that opens the palette (the key, or a right-click on a header), and in the same step chooses the named command in it. The
    // palette is watched by its title, so one that does not open fails the test; the screen is read once it shows, for the names it lists.
    private static void Choose(IApplication app, Action open, string name, Action<TerminalScreen>? whileOpen = null)
    {
        using var palette = new DialogWatch(app, "the command palette", view => view is Dialog<int?> { Title: "Commands" }, dialog =>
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

    // The names of the commands the palette lists on the screen, in the rows' order: the three the header's palette shows.
    private static IEnumerable<string> ListedNames(TerminalScreen screen) =>
        new[] { "Insert column left", "Insert column right", "Delete columns", "Next cell" }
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
