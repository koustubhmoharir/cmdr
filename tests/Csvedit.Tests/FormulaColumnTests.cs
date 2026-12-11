using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Csvedit.Tui;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

/// <summary>Exercises session formula columns through the window's fake terminal and UI post queue.</summary>
[Collection("Terminal GUI")]
public sealed class FormulaColumnTests : IDisposable
{
    private const string Data = "amount,price,units\n2,4,1\n3,6,2\n5,8,3\n";
    private const string InsertLeft = "Insert formula column left";
    private const string InsertRight = "Insert formula column right";
    private readonly WindowFixture _fixture = new();
    private readonly PostQueue _queue = new();

    /// <summary>Checks both insertion directions against file and formula anchors in a shared gap.</summary>
    [Fact]
    public void Insertions_interleave_at_the_requested_edge_and_label_the_view()
    {
        WindowFixture.Session session = Run(
            (app, _) => Press(app, Key.CursorRight),
            (app, _) => Choose(app, () => Press(app, CommandPalette.OpenKey), InsertLeft),
            (app, window) => Commit(app, window, "=1"),
            (app, window) => Insert(app, window, left: true, "=2"),
            (app, window) => Insert(app, window, left: false, "=3"),
            (app, window) =>
            {
                window.Model.Position.Column = 0;
                Insert(app, window, left: false, "=4");
                Assert.Equal(
                    [ColumnId.File(0), ColumnId.Formula(3), ColumnId.Formula(1), ColumnId.Formula(2), ColumnId.Formula(0), ColumnId.File(1), ColumnId.File(2)],
                    window.Model.Map.View);
                Assert.Equal(["A amount", "B ƒ 4", "C ƒ 2", "D ƒ 3", "E ƒ 1", "F price", "G units"], Headers(window));
            });

        Assert.Contains("B ƒ 4", session.Screens[^1].Text(1), StringComparison.Ordinal);
        Assert.Contains("D ƒ 3", session.Screens[^1].Text(1), StringComparison.Ordinal);
    }

    /// <summary>Checks pending and published rendering, then recomputation when a file value changes.</summary>
    [Fact]
    public void Publication_redraws_numeric_values_and_file_edits_recompute_them()
    {
        WindowFixture.Session session = Run(
            (app, window) =>
            {
                Insert(app, window, left: false, "=A1*2");
                Assert.Equal("…", window.Model.Layout.Data.CellText(0, 1));
                Assert.Equal(GridCellStyle.Dim, window.Model.Layout.Data.Style(0, 1));
                Assert.False(window.Model.Layout.RightAligned[1]);
                Assert.Equal(10, window.Model.Layout.Widths[1]);
            },
            (_, window) =>
            {
                ColumnMap map = window.Model.Map;
                WaitForValue(window, row: 2, column: 1, "10");
                Assert.True(window.Model.Layout.RightAligned[1]);
                Assert.Equal(GridCellStyle.Computed, window.Model.Layout.Data.Style(2, 1));
                Assert.Equal(10, window.Model.Layout.Widths[1]);
                window.DocumentChanged();
                Assert.Same(map, window.Model.Map);
            },
            (app, window) =>
            {
                window.Model.Position.Column = 0;
                Press(app, MainWindow.EditKey);
                Commit(app, window, "8");
                WaitForValue(window, row: 0, column: 1, "16");
            });

        Assert.Contains("…", session.Screens[1].Text(3), StringComparison.Ordinal);
        Assert.Equal(new Color(0x88, 0xC0, 0xD0), session.Screens[2].At("10").Foreground);
        Assert.Contains("        16", session.Screens[^1].Text(2), StringComparison.Ordinal);
    }

    /// <summary>Checks reference-row formatting, commit, parse refusal with caret, and error styling.</summary>
    [Fact]
    public void Running_total_edits_parse_on_the_shown_row_and_invalid_text_stays_open()
    {
        WindowFixture.Session session = Run(
            (app, window) =>
            {
                Press(app, Key.CursorDown);
                Insert(app, window, left: false, "=A2+B1");
                WaitForValue(window, row: 2, column: 1, "10");
                Assert.Equal(["2", "5", "10"], Texts(window, 1));
                Press(app, Key.CursorUp);
                Press(app, MainWindow.EditKey);
                Assert.Equal("=A2+B1", Field(window).Text);
            },
            (app, window) =>
            {
                Commit(app, window, "=C2");
                Assert.True(window.IsEditing);
                Assert.Equal(1, Field(window).InsertionPoint);
                Assert.Equal("A2+B1", Assert.Single(window.Document.Formulas.Columns).Name);
            },
            (app, window) =>
            {
                Commit(app, window, "=A2+B1+1");
                Assert.False(window.IsEditing);
                WaitForValue(window, row: 2, column: 1, "13");
                Assert.Equal(["3", "7", "13"], Texts(window, 1));
            },
            (app, window) =>
            {
                Press(app, new Key('='));
                Assert.Equal("=", Field(window).Text);
                Type(app, "1/0");
                Press(app, Key.Enter);
                WaitForValue(window, row: 0, column: 1, "#DIV/0!");
                Assert.Equal(GridCellStyle.Marked, window.Model.Layout.Data.Style(0, 1));
                Assert.False(window.Model.Layout.RightAligned[1]);
            });

        Assert.Equal("Formula as on row 2", session.Screens[1].Text(WindowFixture.MessageRow));
        Assert.Contains("right of this column", session.Screens[2].Text(WindowFixture.MessageRow), StringComparison.Ordinal);
        Assert.Contains("#DIV/0!", session.Screens[^1].Text(2), StringComparison.Ordinal);
    }

    /// <summary>Checks that Enter and a double-click open the formula and an unchanged commit adds no history.</summary>
    [Fact]
    public void Enter_and_double_click_edit_the_definition_and_unchanged_commit_is_a_noop()
    {
        Run(
            (app, window) => Insert(app, window, left: false, "=A1+1"),
            (app, window) =>
            {
                FormulaSet original = window.Document.Formulas;
                Press(app, Key.Enter);
                Assert.Equal("=A1+1", Field(window).Text);
                Press(app, Key.Enter);
                Assert.Same(original, window.Document.Formulas);
                TerminalScreen screen = Screen(app, window);
                int x = screen.Text(1).IndexOf("B ƒ", StringComparison.Ordinal);
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonDoubleClicked, ScreenPosition = new(x, 2) });
                Assert.Equal("=A1+1", Field(window).Text);
                Press(app, Key.Esc);
                Press(app, MainWindow.UndoKey);
                Assert.Empty(window.Document.Formulas.Columns);
            });
    }

    /// <summary>Checks cancellation and parse refusal in the insertion editor without installing a definition.</summary>
    [Fact]
    public void Esc_leaves_the_map_and_history_untouched_after_an_insert_refusal()
    {
        WindowFixture.Session session = Run(
            (app, window) =>
            {
                ColumnMap map = window.Model.Map;
                Press(app, MainWindow.InsertFormulaLeftKey);
                Assert.True(window.IsEditing);
                Commit(app, window, "invalid");
                Assert.True(window.IsEditing);
                Assert.Same(map, window.Model.Map);
                Assert.Empty(window.Document.Formulas.Columns);
                Assert.Contains("Start a formula with =", Screen(app, window).Text(WindowFixture.MessageRow), StringComparison.Ordinal);
                Press(app, Key.Esc);
                Assert.False(window.IsEditing);
                Assert.Same(map, window.Model.Map);
                Press(app, MainWindow.UndoKey);
            });

        Assert.Equal(MainWindow.NothingToUndo, session.Screens[^1].Text(WindowFixture.MessageRow));
    }

    /// <summary>Checks that formula headers rename in either header mode without editing the file.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rename_uses_the_raw_formula_name_with_or_without_a_file_header(bool hasHeader)
    {
        OpenedCsv file = _fixture.Opened("formulas.csv", Data);
        _fixture.RunWith(file, file.Guess.Layout! with { HasHeader = hasHeader }, _queue, null, null, true, true,
            (app, window) =>
            {
                Insert(app, window, left: false, "=42");
                Press(app, MainWindow.RenameKey);
                Assert.Equal("42", Field(window).Text);
                Commit(app, window, "total");
                Assert.Equal("B ƒ total", window.Model.Layout.Data.Header(1));
                Assert.False(window.Document.IsDirty);
                Press(app, MainWindow.UndoKey);
                Assert.Equal("B ƒ 42", window.Model.Layout.Data.Header(1));
                Press(app, MainWindow.RedoKey);
                Assert.Equal("B ƒ total", window.Model.Layout.Data.Header(1));
            });
        Assert.Equal(Data, WindowFixture.Read(file.Path));
    }

    /// <summary>Checks definition editing and deletion when the file cannot be written.</summary>
    [SkippableFact]
    public void Formula_operations_are_available_in_a_read_only_file()
    {
        Skip.IfNot(OperatingSystem.IsLinux() && Environment.UserName != "root", "This test needs Unix write permissions.");
        OpenedCsv file = _fixture.Opened("readonly.csv", Data);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(file.Path, UnixFileMode.UserRead);
        }

        WindowFixture.Session session = _fixture.Run(file, _queue, null, null,
            (app, window) =>
            {
                Insert(app, window, left: false, "=42");
                Press(app, Key.Enter);
                Commit(app, window, "=43");
                WaitForValue(window, row: 0, column: 1, "43");
                Press(app, MainWindow.RenameKey);
                Commit(app, window, "total");
                Assert.Equal("B ƒ total", window.Model.Layout.Data.Header(1));
                Press(app, MainWindow.DeleteColumnsKey);
                Assert.Empty(window.Document.Formulas.Columns);
            });
        Assert.Contains("[read-only]", session.Screens[0].Text(0), StringComparison.Ordinal);
        Assert.Equal(Data, WindowFixture.Read(file.Path));
    }

    /// <summary>Checks formula-only deletion and cursor fallback through undo and redo.</summary>
    [Fact]
    public void Delete_formula_only_preserves_the_file_and_remaps_the_cursor_to_the_left()
    {
        Run(
            (app, window) =>
            {
                Insert(app, window, left: false, "=1");
                Insert(app, window, left: false, "=B1+1");
                window.Model.Position.Column = 1;
                Press(app, MainWindow.DeleteColumnsKey);
                Assert.Single(window.Document.Formulas.Columns);
                Assert.Equal(0, window.Model.Position.Column);
                WaitForValue(window, row: 0, column: 1, "#REF!");
                Assert.False(window.Document.IsDirty);
                Assert.Equal(["2", "4", "1"], window.Document.Rows.Fields(0));
                Press(app, MainWindow.UndoKey);
                Assert.Equal(["A amount", "B ƒ 1", "C ƒ B1+1", "D price", "E units"], Headers(window));
                Assert.Equal(ColumnId.File(0), window.Model.Map[window.Model.Position.Column]);
                Press(app, MainWindow.RedoKey);
                Assert.Equal(["A amount", "B ƒ B1+1", "C price", "D units"], Headers(window));
                Assert.Equal(ColumnId.File(0), window.Model.Map[window.Model.Position.Column]);
            });
    }

    /// <summary>Checks that mixed deletion installs the transformed file and formula set together in one step.</summary>
    [Fact]
    public void Delete_mixed_targets_removes_both_kinds_in_one_undo_step()
    {
        Run(
            (app, window) =>
            {
                window.Model.Position.Column = 1;
                Insert(app, window, left: false, "=B1+1");
                Press(app, MainWindow.SelectColumnKey);
                Press(app, Key.CursorLeft);
                Press(app, MainWindow.SelectColumnKey);
                Press(app, MainWindow.DeleteColumnsKey);
                WaitForMessage(app, window, "Deleted 2 columns");
                Assert.Equal(["amount", "units"], Headers(window));
                Assert.Equal(["2", "1"], window.Document.Rows.Fields(0));
                Assert.Equal(0, window.Model.Position.Column);
                Assert.Equal([0], window.Model.Selection.SelectedColumns);
                Press(app, MainWindow.UndoKey);
                Assert.Equal(["A amount", "B price", "C ƒ B1+1", "D units"], Headers(window));
                Assert.Equal(["2", "4", "1"], window.Document.Rows.Fields(0));
                Press(app, MainWindow.RedoKey);
                Assert.Equal(["amount", "units"], Headers(window));
                Assert.Equal(["2", "1"], window.Document.Rows.Fields(0));
            });
    }

    /// <summary>Checks that both file insertion commands can target several formulas in a gap.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Insert_file_columns_with_formula_only_targets_uses_the_gap_and_count(bool left)
    {
        Run(
            (app, window) =>
            {
                Insert(app, window, left: false, "=1");
                Press(app, MainWindow.SelectColumnKey);
                Insert(app, window, left: false, "=2");
                Press(app, MainWindow.SelectColumnKey);
                Press(app, left ? MainWindow.InsertLeftKey : MainWindow.InsertRightKey);
                WaitForMessage(app, window, "Inserted 2 columns");
                Assert.Equal(["2", "", "", "4", "1"], window.Document.Rows.Fields(0));
                Assert.Equal(["A amount", "B ƒ 1", "C ƒ 2", "D ", "E ", "F price", "G units"], Headers(window));
                Assert.Equal(3, window.Model.Position.Column);
                Assert.Equal([3, 4], window.Model.Selection.SelectedColumns.Order());
            });
    }

    /// <summary>Checks identity remapping of the cursor, frozen prefix, column selection, and exact rectangles.</summary>
    [Fact]
    public void Map_changes_remap_view_positions_and_drop_a_rectangle_split_by_insertion()
    {
        Run(
            (_, window) =>
            {
                GridPosition position = window.Model.Position;
                position.Column = 2;
                position.FrozenColumns = 2;
                position.AnchorRow = 0;
                position.AnchorColumn = 1;
                window.Model.Selection.ToggleColumn(1);
                InsertIntoMap(window, gap: -1);
                Assert.Equal(3, position.Column);
                Assert.Equal(2, position.AnchorColumn);
                Assert.Equal(3, position.FrozenColumns);
                Assert.Equal([2], window.Model.Selection.SelectedColumns);
                InsertIntoMap(window, gap: 1);
                Assert.Equal(4, position.Column);
                Assert.Null(position.AnchorColumn);
                Assert.Null(position.AnchorRow);
                Assert.Equal(3, position.FrozenColumns);
                Assert.Equal([2], window.Model.Selection.SelectedColumns);
            },
            (app, window) =>
            {
                Press(app, MainWindow.UndoKey);
                Press(app, MainWindow.UndoKey);
                Assert.Equal(2, window.Model.Position.Column);
                Assert.Equal(2, window.Model.Position.FrozenColumns);
                Assert.Equal([1], window.Model.Selection.SelectedColumns);
                Press(app, MainWindow.RedoKey);
                Assert.Equal(3, window.Model.Position.Column);
                Assert.Equal(3, window.Model.Position.FrozenColumns);
                Assert.Equal([2], window.Model.Selection.SelectedColumns);
            });
    }

    /// <summary>Checks carrier keys and the rendered right-click menu, then inserts by the clicked header.</summary>
    [Fact]
    public void Both_menus_offer_the_formula_commands_and_the_header_menu_targets_its_header()
    {
        Assert.Collection(CsveditHints.GridCommands().Where(command => command.Name.Contains("formula column", StringComparison.Ordinal)),
            command => Assert.Equal(new PaletteCommand(InsertLeft, MainWindow.InsertFormulaLeftKey, string.Empty), command),
            command => Assert.Equal(new PaletteCommand(InsertRight, MainWindow.InsertFormulaRightKey, string.Empty), command));

        Run(
            (app, window) =>
            {
                int x = Screen(app, window).Text(1).IndexOf("price", StringComparison.Ordinal);
                Choose(app, () => app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(x, 1) }),
                    InsertRight, menu =>
                    {
                        Assert.True(menu.RowOf(InsertLeft) > menu.RowOf("Delete columns"));
                        Assert.True(menu.RowOf(InsertRight) > menu.RowOf(InsertLeft));
                    });
                Commit(app, window, "=B1");
                Assert.Equal(["A amount", "B price", "C ƒ B1", "D units"], Headers(window));
                WaitForValue(window, row: 0, column: 2, "4");
            });
    }

    /// <summary>Checks drawing, editing, scrolling and copying live columns in basic mode.</summary>
    [Fact]
    public void Basic_mode_draws_and_copies_live_pages()
    {
        string csv = "amount,price,units\n" + string.Concat(Enumerable.Range(1, 800).Select(row => $"{row},4,1\n"));
        OpenedCsv file = _fixture.Opened("basic.csv", csv);
        _fixture.Run(file, _queue, new DocumentOptions { MemorySnapshotLimit = 1 }, null,
            (app, window) =>
            {
                var clipboard = SetClipboard(app, "original");
                Assert.Equal(FormulaMode.Basic, window.Document.FormulaMode);
                Insert(app, window, left: false, "=A1*2");
                Assert.Equal("…", window.Model.Layout.Data.CellText(0, 1));
                Assert.Equal(GridCellStyle.Dim, window.Model.Layout.Data.Style(0, 1));
                WaitForValue(window, 0, 1, "2");
                GoTo(app, "650:2");
                Assert.Equal(CsvGridData.ComputingFormulas, window.Model.Data.FullText(649, 1));
                Screen(app, window);
                _queue.WaitUntil(() => window.Model.Data.FullText(649, 1) == "1300");
                Press(app, Key.CursorLeft);
                Press(app, MainWindow.EditKey);
                Commit(app, window, "8");
                WaitForValue(window, 649, 1, "16");
                // The selection includes rows outside the pages drawn around the cursor.
                window.Model.Position.AnchorRow = 255;
                window.Model.Position.AnchorColumn = 0;
                window.Model.Position.Row = 649;
                window.Model.Position.Column = 1;
                Press(app, MainWindow.CopyKey);
                Assert.Contains("Esc cancels", Message(app, window), StringComparison.Ordinal);
                _queue.WaitUntil(() => clipboard.Writes == 1);
                Assert.StartsWith("256\t512\n257\t514\n", clipboard.Text, StringComparison.Ordinal);
                Assert.EndsWith("\n8\t16", clipboard.Text, StringComparison.Ordinal);
                Assert.Equal(395, clipboard.Text.Split('\n').Length);
            });
    }

    /// <summary>Checks stored entry, stale drawing, mixed copy and recalculation after a row insertion.</summary>
    [Fact]
    public void Stored_running_total_stays_fixed_until_recalculated()
    {
        RunBasic((app, window) =>
        {
            var clipboard = SetClipboard(app, "original");
            Press(app, Key.CursorDown);
            Insert(app, window, left: false, "=A2+B1");
            Assert.Equal("Recalculating…", Message(app, window));
            Assert.Equal("…", window.Model.Data.CellText(0, 1));
            Assert.Equal(GridCellStyle.Dim, window.Model.Data.Style(0, 1));
            WaitForValue(window, 2, 1, "10");
            Assert.Equal(["2", "5", "10"], Texts(window, 1));
            Assert.Equal("B ƒ A2+B1", Headers(window)[1]);
            Assert.Equal(GridCellStyle.Computed, window.Model.Data.Style(0, 1));
            Assert.Equal("Stored column (references its own column)", Message(app, window));

            Press(app, Key.CursorLeft);
            Press(app, MainWindow.EditKey);
            Commit(app, window, "4");
            Assert.Equal("4", window.Document.Rows.Fields(1)[0]);
            Assert.Equal("B ƒ A2+B1", Headers(window)[1]);
            Assert.Equal(["2", "5", "10"], Texts(window, 1));
            Press(app, Key.CursorRight);
            Insert(app, window, left: false, "=B3*2");
            Assert.Equal("C ƒ B3*2", Headers(window)[2]);
            WaitForValue(window, 2, 2, "20");
            SelectRange(window, lastRow: 2, lastColumn: 2);
            Press(app, MainWindow.CopyKey);
            _queue.WaitUntil(() => clipboard.Writes == 1);
            Assert.Equal("2\t2\t4\n4\t5\t10\n5\t10\t20", clipboard.Text);

            Press(app, Key.CursorLeft);
            Press(app, MainWindow.InsertAboveKey);
            Assert.Equal("B ƒ! A2+B1", Headers(window)[1]);
            Assert.Equal("C ƒ! B3*2", Headers(window)[2]);
            Assert.Contains("B ƒ! A2+B1", Screen(app, window).Text(1), StringComparison.Ordinal);
            Assert.Equal("10", window.Model.Data.CellText(2, 1));
            Assert.Equal(GridCellStyle.Dim, window.Model.Data.Style(2, 1));
            WaitForValue(window, 2, 2, "20");
            Assert.Equal(GridCellStyle.Dim, window.Model.Data.Style(2, 2));
            Assert.Equal(TextWidth.Truncate("Stored column (references its own column) · stale: F9 recalculates",
                WindowFixture.Width), Message(app, window));
            InDialog<ValueDialog>(app, MainWindow.ValueKey, dialog =>
            {
                Assert.Equal("10", dialog.SubViews.OfType<TextArea>().Single().Text);
                Press(app, MainWindow.CopyKey);
            });
            Assert.Equal(FormulaEngine.StaleValuesMessage, Message(app, window));
            Press(app, MainWindow.CopyKey);
            WaitForMessage(app, window, FormulaEngine.StaleValuesMessage);
            Assert.Equal(1, clipboard.Writes);

            Press(app, Key.F9);
            Assert.Equal("Recalculating…", Message(app, window));
            Assert.Equal("10", window.Model.Data.CellText(2, 1));
            Assert.Equal(GridCellStyle.Dim, window.Model.Data.Style(2, 1));
            WaitForValue(window, 3, 1, "11");
            Assert.Equal("B ƒ A2+B1", Headers(window)[1]);
            Assert.Equal("C ƒ B3*2", Headers(window)[2]);
            Assert.Equal(GridCellStyle.Computed, window.Model.Data.Style(2, 1));
            Assert.Equal("Stored column (references its own column)", Message(app, window));
        });
    }

    /// <summary>Checks palette dispatch and the full-mode recalculation refusal.</summary>
    [Fact]
    public void Recalculate_from_the_palette_reports_the_full_mode_refusal()
    {
        Assert.Contains(new PaletteCommand("Recalculate formulas", Key.F9, "F9"), CsveditHints.GridCommands());
        Run((app, window) =>
        {
            Assert.Equal(FormulaMode.Full, window.Document.FormulaMode);
            Press(app, Key.F9);
            Assert.Equal("Not needed in full mode", Message(app, window));
            Choose(app, () => Press(app, CommandPalette.OpenKey), "Recalculate formulas");
            Assert.Equal("Not needed in full mode", Message(app, window));
        });
    }

    /// <summary>Pauses the worker during its progress post and checks that Esc closes an editor and cancels copy before recalculation.</summary>
    [Fact]
    public void Esc_cancels_running_recalculation_and_keeps_the_old_values()
    {
        RunBasic((app, window) =>
        {
            var clipboard = SetClipboard(app, "original");
            Insert(app, window, left: false, "=SUM(A:A)");
            WaitForValue(window, 0, 1, "10");
            Action release = _queue.GateNextBackgroundPost();
            try
            {
                Press(app, Key.F9);
                Assert.Equal("Recalculating…", Message(app, window));
                _queue.ApplyNext();
                _queue.ApplyNext();
                Assert.Equal("Recalculating… 0% — Esc cancels", Message(app, window));
                Assert.Equal("10", window.Model.Data.CellText(0, 1));
                Assert.Equal(GridCellStyle.Dim, window.Model.Data.Style(0, 1));
                Press(app, MainWindow.CopyKey);
                Press(app, MainWindow.EditKey);
                Assert.True(window.IsEditing);
                Press(app, Key.Esc);
                Assert.False(window.IsEditing);
                Press(app, Key.Esc);
                Assert.Equal("Copy cancelled", Message(app, window));
                Press(app, Key.Esc);
                Assert.Equal("Recalculation cancelled", Message(app, window));
                Assert.Equal(GridCellStyle.Computed, window.Model.Data.Style(0, 1));
            }
            finally
            {
                release();
            }

            _queue.ApplyNext();
            Assert.Equal("10", window.Model.Data.CellText(0, 1));
            Assert.Equal("Recalculation cancelled", Message(app, window));
            Assert.Equal(0, clipboard.Writes);
        });
    }

    /// <summary>Checks missing values after cancellation on entry and after undo restores a removed definition.</summary>
    [Fact]
    public void Cancelled_entry_and_undo_leave_the_definition_without_values_until_F9()
    {
        RunBasic((app, window) =>
        {
            Insert(app, window, left: false, "=SUM(A:A)");
            Press(app, Key.Esc);
            Assert.Single(window.Document.Formulas.Columns);
            Assert.Equal("Recalculation cancelled", Message(app, window));
            Press(app, MainWindow.ValueKey);
            Assert.Equal(FormulaEngine.NoStoredValuesMessage, Message(app, window));
            Press(app, Key.F9);
            WaitForValue(window, 0, 1, "10");
            Press(app, MainWindow.DeleteColumnsKey);
            Assert.Empty(window.Document.Formulas.Columns);
            Press(app, MainWindow.UndoKey);
            Press(app, Key.CursorRight);
            Assert.Equal("B ƒ! SUM(A:A)", Headers(window)[1]);
            Assert.Equal("…", window.Model.Data.CellText(0, 1));
            Assert.Equal(GridCellStyle.Dim, window.Model.Data.Style(0, 1));
            Assert.Equal(TextWidth.Truncate("Stored column (whole-column range) · no values: F9 recalculates",
                WindowFixture.Width), Message(app, window));
            Press(app, MainWindow.CopyKey);
            WaitForMessage(app, window, FormulaEngine.NoStoredValuesMessage);
            Press(app, Key.F9);
            WaitForValue(window, 0, 1, "10");
            Assert.Equal("Stored column (whole-column range)", Message(app, window));
        });
    }

    /// <summary>Checks a stored-job failure is announced and leaves the definition available for another attempt.</summary>
    [Fact]
    public void Failed_stored_evaluation_shows_its_error()
    {
        var options = new DocumentOptions { MemorySnapshotLimit = 1, FormulaWorkLimit = 1 };
        _fixture.Run(_fixture.Opened("stored-limit.csv", Data), _queue, options, null, (app, window) =>
        {
            Insert(app, window, left: false, "=SUM(A:A)");
            WaitForMessage(app, window, "Formula too costly for this file");
            Assert.Equal("B ƒ! SUM(A:A)", Headers(window)[1]);
            Assert.Equal("…", window.Model.Data.CellText(0, 1));
        });
    }

    /// <summary>Checks insertion and deferred calculation before the index has delivered its first data rows.</summary>
    [Fact]
    public void Index_completion_starts_calculation_for_an_existing_formula_column()
    {
        OpenedCsv file = _fixture.Opened("reading.csv", Data);
        WindowFixture.Session session = _fixture.RunWith(file, file.Guess.Layout!, _queue, null, null, false, false,
            (app, window) =>
            {
                Assert.False(window.Document.Index.Complete);
                Assert.Equal(0, window.Model.Layout.RowCount);
                Insert(app, window, left: false, "=A1+1");
                Assert.Equal("B ƒ A1+1", window.Model.Layout.Data.Header(1));
                Assert.Equal("…", window.Model.Layout.Data.CellText(0, 1));
            },
            (_, window) =>
            {
                WaitForValue(window, row: 2, column: 1, "6");
                Assert.True(window.Document.Index.Complete);
                Assert.Equal(["3", "4", "6"], Texts(window, 1));
            });
        Assert.Contains("B ƒ A1+1", session.Screens[1].Text(1), StringComparison.Ordinal);
    }

    /// <summary>Checks whole-selection refusal before Delete or Cut changes anything.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Clearing_a_mixed_range_refuses_the_entire_selection(bool cut)
    {
        Run((app, window) =>
        {
            var clipboard = SetClipboard(app, "original");
            Insert(app, window, left: false, "=1");
            long version = window.Document.Version;
            SelectRange(window, lastRow: 1, lastColumn: 2);
            Press(app, cut ? MainWindow.CutKey : MainWindow.ClearKey);
            Assert.Equal("Formula cells cannot be cleared", Message(app, window));
            Assert.Equal(version, window.Document.Version);
            Assert.Equal("original", clipboard.Text);
            Assert.Equal(0, clipboard.Writes);
            Assert.Equal(["2", "4", "1"], window.Document.Rows.Fields(0));
        });
    }

    /// <summary>Checks that either paste route uses the widest row of a ragged block.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Paste_refuses_a_footprint_that_crosses_a_formula_column(bool terminal)
    {
        Run((app, window) =>
        {
            const string pasted = "7\n8\t9";
            var clipboard = SetClipboard(app, pasted);
            Insert(app, window, left: false, "=1");
            window.Model.Position.Column = 0;
            window.Model.Position.Row = 2;
            long version = window.Document.Version;
            if (terminal)
            {
                app.RaisePasteEvent(pasted);
            }
            else
            {
                Press(app, MainWindow.PasteKey);
            }

            Assert.Equal("Paste would cover a formula column", Message(app, window));
            Assert.Equal(version, window.Document.Version);
            Assert.Equal(3, window.Document.RowCount);
            Assert.Equal(["5", "8", "3"], window.Document.Rows.Fields(2));
            Assert.Equal(pasted, clipboard.Text);
            Assert.Equal(0, clipboard.Writes);
        });
    }

    /// <summary>Checks that Find skips the formula and starts with the adjacent file cell on the same row.</summary>
    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 0)]
    public void Find_from_a_formula_starts_at_its_gap(bool next, int expectedColumn)
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=1");
            window.Model.Position.Row = 1;
            window.Search.SetQuery(new SearchQuery(".", false, false, true));
            Press(app, next ? MainWindow.FindNextKey : MainWindow.FindPreviousKey);
            _queue.WaitUntil(() => !window.Search.IsSearching);
            Assert.Equal((1, expectedColumn), (window.Model.Position.Row, window.Model.Position.Column));
        });
    }

    /// <summary>Checks that a search posted against an earlier map cannot move the cursor.</summary>
    [Fact]
    public void A_running_find_drops_its_hit_after_a_map_change()
    {
        Run((app, window) =>
        {
            window.Search.SetQuery(new SearchQuery("6", false, false, false));
            Press(app, MainWindow.FindNextKey);
            Assert.True(window.Search.IsSearching);
            InsertIntoMap(window, gap: -1);
            _queue.WaitUntil(() => !window.Search.IsSearching);
            Assert.Equal((0, 1), (window.Model.Position.Row, window.Model.Position.Column));
        });
    }

    /// <summary>Checks all search paths when the selected columns contain only a formula.</summary>
    [Fact]
    public void Find_count_and_replace_refuse_a_formula_only_scope()
    {
        Run((app, window) =>
        {
            const string refused = "Find covers file columns only";
            var clipboard = SetClipboard(app, "original");
            Insert(app, window, left: false, "=1");
            Press(app, MainWindow.SelectColumnKey);
            long version = window.Document.Version;

            Press(app, MainWindow.FindKey);
            Type(app, "1");
            Press(app, Key.Enter);
            _queue.WaitUntil(() => !window.Search.IsSearching);
            Assert.Equal(refused, Message(app, window));
            foreach (Key key in new[] { MainWindow.FindNextKey, MainWindow.FindPreviousKey, MainWindow.CountKey })
            {
                Press(app, key);
                _queue.WaitUntil(() => !window.Search.IsSearching);
                Assert.Equal(refused, Message(app, window));
            }

            bool opened = false;
            using var watch = new DialogWatch(app, "an unexpected Replace dialog", view => view is ReplaceDialog, view =>
            {
                opened = true;
                app.RequestStop((ReplaceDialog)view);
            });
            Press(app, MainWindow.ReplaceKey);
            Assert.False(opened);
            Assert.Equal(refused, Message(app, window));
            Assert.Equal((0, 1), (window.Model.Position.Row, window.Model.Position.Column));
            Assert.Equal(version, window.Document.Version);
            Assert.Equal(0, clipboard.Writes);
        });
    }

    /// <summary>Checks raw values, including error and blank values, in both clipboard formats.</summary>
    [Fact]
    public void Mixed_copy_serializes_file_and_formula_values_in_view_order()
    {
        Run((app, window) =>
        {
            var clipboard = SetClipboard(app, "original");
            Insert(app, window, left: false, "=A1");
            Insert(app, window, left: false, "=1/0");
            Insert(app, window, left: false, "=A$99");
            WaitForValue(window, 0, 2, "#DIV/0!");
            SelectRange(window, lastRow: 1, lastColumn: 4);
            Press(app, MainWindow.CopyKey);
            Assert.Equal("2\t2\t#DIV/0!\t\t4\n3\t3\t#DIV/0!\t\t6", clipboard.Text);
            Press(app, MainWindow.CopyCsvKey);
            Assert.Equal("2,2,#DIV/0!,,4\n3,3,#DIV/0!,,6", clipboard.Text);
            Assert.Equal(2, clipboard.Writes);
        });
    }

    /// <summary>Checks that a waiting copy uses its captured range and writes exactly once.</summary>
    [Fact]
    public void Waiting_copy_completes_once_for_the_original_selection()
    {
        Run((app, window) =>
        {
            var clipboard = SetClipboard(app, "original");
            Insert(app, window, left: false, "=A1*2");
            SelectRange(window, lastRow: 1, lastColumn: 1);
            Press(app, MainWindow.CopyKey);
            Assert.Equal("Computing formulas… Esc cancels", Message(app, window));
            Assert.Equal("original", clipboard.Text);
            Press(app, Key.CursorRight);
            WaitForValue(window, 0, 1, "4");
            Assert.Equal("2\t4\n3\t6", clipboard.Text);
            Assert.Equal("Copied 4 cells", Message(app, window));
            window.DocumentChanged();
            Assert.Equal(1, clipboard.Writes);
        });
    }

    /// <summary>Checks that a copy can wait for both the remaining index scan and calculation.</summary>
    [Fact]
    public void Copy_waits_for_index_completion_when_the_first_rows_are_visible()
    {
        OpenedCsv file = _fixture.Opened("reading-copy.csv", Data);
        _fixture.RunWith(file, file.Guess.Layout!, _queue, null, null, waitForIndex: false, drain: false,
            (app, window) =>
            {
                _queue.ApplyNext();
                Assert.False(window.Document.Index.Complete);
                Assert.True(window.Model.Data.RowCount > 0);
                var clipboard = SetClipboard(app, "original");
                Insert(app, window, left: false, "=A1*2");
                Press(app, MainWindow.CopyCsvKey);
                Assert.Equal("Computing formulas… Esc cancels", Message(app, window));
                Assert.Equal(0, clipboard.Writes);
                WaitForValue(window, 0, 1, "4");
                Assert.True(window.Document.Index.Complete);
                Assert.Equal("4", clipboard.Text);
                Assert.Equal(1, clipboard.Writes);
            });
    }

    /// <summary>Checks that Esc, a cell edit, or a formula edit drops the waiting copy.</summary>
    [Theory]
    [InlineData("Esc", "Copy cancelled")]
    [InlineData("file", "Copy cancelled: the data changed")]
    [InlineData("formula", "Copy cancelled: the data changed")]
    public void Waiting_copy_is_cancelled_when_superseded(string reason, string expected)
    {
        Run((app, window) =>
        {
            var clipboard = SetClipboard(app, "original");
            Insert(app, window, left: false, "=A1*2");
            Press(app, MainWindow.CopyKey);
            Assert.Equal("Computing formulas… Esc cancels", Message(app, window));
            string value = "4";
            if (reason == "Esc")
            {
                Press(app, Key.Esc);
            }
            else
            {
                window.Model.Position.Column = reason == "file" ? 0 : 1;
                Press(app, MainWindow.EditKey);
                Commit(app, window, reason == "file" ? "8" : "=16");
                value = "16";
            }

            WaitForValue(window, 0, 1, value);
            Assert.Equal(expected, Message(app, window));
            Assert.Equal("original", clipboard.Text);
            Assert.Equal(0, clipboard.Writes);
        });
    }

    /// <summary>Checks limit publication, cursor-specific status, and the refusal to copy.</summary>
    [Fact]
    public void Limit_message_is_announced_once_and_persists_only_on_formula_status()
    {
        const string limited = "Formula too costly for this file";
        OpenedCsv file = _fixture.Opened("limited.csv", Data);
        _fixture.Run(file, _queue, new DocumentOptions { FormulaWorkLimit = 1 }, null,
            (app, window) =>
            {
                var clipboard = SetClipboard(app, "original");
                Insert(app, window, left: false, "=SUM(A:A)");
                Press(app, Key.CursorLeft);
                WaitForValue(window, 0, 1, "#NUM!");
                Assert.Equal(limited, Message(app, window));
                Press(app, Key.CursorRight);
                Assert.Equal(limited, Message(app, window));
                Press(app, MainWindow.CopyKey);
                Assert.Equal(limited, Message(app, window));
                Assert.Equal("original", clipboard.Text);
                Assert.Equal(0, clipboard.Writes);
                Press(app, Key.CursorLeft);
                window.DocumentChanged();
                Assert.Equal("A amount: 2", Message(app, window));
            });
    }

    /// <summary>Checks pending and computed status and the full value shown in the viewer.</summary>
    [Fact]
    public void Formula_status_and_viewer_use_the_current_rows_value()
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=A1*2");
            Press(app, Key.CursorDown);
            Assert.Equal("A1*2: …", Message(app, window));
            Assert.Equal("Computing formulas…", window.Model.Data.FullText(1, 1));
            Press(app, MainWindow.ValueKey);
            Assert.Equal("Computing formulas…", Message(app, window));
            WaitForValue(window, 1, 1, "6");
            Assert.Equal("6", window.Model.Data.FullText(1, 1));
            Press(app, Key.CursorUp);
            Press(app, Key.CursorDown);
            Assert.Equal("A1*2: 6 · =A2*2", Message(app, window));
            InDialog<ValueDialog>(app, MainWindow.ValueKey, dialog =>
                Assert.Equal("6", dialog.SubViews.OfType<TextArea>().Single().Text));
        });
    }

    /// <summary>Checks formula names, raw header names, and view numbers in the go-to dialog.</summary>
    [Fact]
    public void Go_to_resolves_names_in_the_interleaved_view()
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=A1*2");
            GoTo(app, "2:PRICE");
            Assert.Equal((1, 2), (window.Model.Position.Row, window.Model.Position.Column));
            GoTo(app, "3:a1*2");
            Assert.Equal((2, 1), (window.Model.Position.Row, window.Model.Position.Column));
            GoTo(app, "1:4");
            Assert.Equal((0, 3), (window.Model.Position.Row, window.Model.Position.Column));
        });
    }

    /// <summary>Checks that a disk reload retains definitions but rebuilds values and clears history.</summary>
    [Fact]
    public void External_reload_keeps_formulas_and_recomputes_their_values()
    {
        OpenedCsv file = _fixture.Opened("reload.csv", Data);
        _fixture.Run(file, _queue, null, null, (app, window) =>
        {
            Insert(app, window, left: false, "=A1*2");
            WaitForValue(window, 0, 1, "4");
            CsvDocument original = window.Document;
            FormulaSet set = original.Formulas;
            File.WriteAllText(file.Path, Data.Replace("2,4,1", "20,4,1", StringComparison.Ordinal));
            window.CheckExternalChange();
            Assert.NotSame(original, window.Document);
            Assert.Same(set, window.Document.Formulas);
            Assert.False(window.Document.Rows.CanUndo);
            WaitForValue(window, 0, 1, "40");
        });
    }

    /// <summary>Checks that accepting a new layout retains the definitions and computes over the new data rows.</summary>
    [Fact]
    public void Layout_change_keeps_formulas_and_recomputes_their_values()
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=A1*2");
            FormulaSet set = window.Document.Formulas;
            InDialog<LayoutDialog>(app, MainWindow.LayoutKey, dialog =>
            {
                dialog.SkipField.Text = "1";
                DialogButtons.Press(dialog, "OK");
            });
            Assert.Equal(1, window.Document.Layout.SkipLines);
            Assert.Same(set, window.Document.Formulas);
            Assert.False(window.Document.Rows.CanUndo);
            WaitForValue(window, 0, 1, "6");
        });
    }

    /// <summary>Checks switching to another file from both a clean session and the discard flow.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Opening_another_file_starts_a_fresh_formula_session(bool discard)
    {
        OpenedCsv first = _fixture.Opened("first.csv", Data);
        OpenedCsv second = _fixture.Opened("second.csv", Data);
        var recent = RecentFiles.Load(Path.Combine(Path.GetDirectoryName(first.Path)!, "recent.json"));
        recent.Add(second.Path);
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(72, 30);
        var steps = new List<ScriptedFlow.Step>
        {
            new("the first window", view => view is MainWindow { Document.Index.Complete: true }, view =>
            {
                var window = (MainWindow)view;
                Insert(app, window, left: false, "=A1*2");
                if (discard)
                {
                    Press(app, Key.CursorLeft);
                    Press(app, MainWindow.EditKey);
                    Commit(app, window, "8");
                }

                Press(app, Key.O.WithCtrl);
            }),
        };
        if (discard)
        {
            steps.Add(new("the unsaved-changes question", view => view is Dialog dialog && dialog.Buttons.Any(button => button.Text == "Discard"),
                view => DialogButtons.Press((Dialog)view, "Discard")));
        }

        steps.Add(new("the file picker", view => view is RecentPicker<OpenedCsv>, _ => Press(app, Key.Enter)));
        steps.Add(new("the second window", view => view is MainWindow { Document.Index.Complete: true }, view =>
        {
            var window = (MainWindow)view;
            Assert.Equal(second.Path, window.Document.Path);
            Assert.Empty(window.Document.Formulas.Columns);
            Press(app, Key.Q.WithCtrl);
        }));
        using var flow = new ScriptedFlow(app, steps.ToArray());
        CsveditHost.RunFlow(app, first, exitOnCancel: true, recent, new LayoutMemory(null));
        flow.Finish();
    }

    /// <summary>Runs an action while the requested modal is open and ensures the modal closes on assertion failure.</summary>
    private static void InDialog<T>(IApplication app, Key key, Action<T> action) where T : View, IRunnable
    {
        using var watch = new DialogWatch(app, typeof(T).Name, view => view is T, view =>
        {
            try
            {
                action((T)view);
            }
            finally
            {
                if (app.TopRunnableView == view)
                {
                    app.RequestStop((T)view);
                }
            }
        });
        Press(app, key);
        watch.Finish();
    }

    /// <summary>Accepts a target typed into the go-to dialog.</summary>
    private static void GoTo(IApplication app, string text) =>
        InDialog<GoToDialog>(app, MainWindow.GoToKey, dialog =>
        {
            dialog.Field.Text = text;
            Press(app, Key.Enter);
            Assert.Empty(dialog.Error.Text);
        });

    /// <summary>Selects a rectangle from the first cell to the given opposite corner.</summary>
    private static void SelectRange(MainWindow window, int lastRow, int lastColumn)
    {
        GridPosition position = window.Model.Position;
        position.AnchorRow = 0;
        position.AnchorColumn = 0;
        position.Row = lastRow;
        position.Column = lastColumn;
    }

    /// <summary>Reads the message row, allowing for the open search bar.</summary>
    private static string Message(IApplication app, MainWindow window) =>
        Screen(app, window).Text(WindowFixture.MessageRow - (window.Search.IsOpen ? 1 : 0));

    /// <summary>Installs a clipboard that records writes made by the window.</summary>
    private static TestClipboard SetClipboard(IApplication app, string initial)
    {
        var clipboard = new TestClipboard(initial);
        app.Driver!.Clipboard = clipboard;
        return clipboard;
    }

    /// <summary>Stores clipboard data in memory and counts publication attempts.</summary>
    private sealed class TestClipboard(string initial) : ClipboardBase
    {
        /// <summary>The current text.</summary>
        public string Text { get; private set; } = initial;

        /// <summary>The number of times the window wrote the clipboard.</summary>
        public int Writes { get; private set; }

        /// <inheritdoc/>
        public override bool IsSupported => true;

        /// <inheritdoc/>
        protected override string GetClipboardDataImpl() => Text;

        /// <inheritdoc/>
        protected override void SetClipboardDataImpl(string text)
        {
            Text = text;
            Writes++;
        }
    }

    /// <summary>Runs the fake terminal over a fresh CSV with an already indexed header and data.</summary>
    private WindowFixture.Session Run(params Action<IApplication, MainWindow>[] steps) =>
        _fixture.Run(_fixture.Opened("formulas.csv", Data), _queue, null, null, steps);

    /// <summary>Runs the same small file with basic mode forced by the memory snapshot limit.</summary>
    private void RunBasic(params Action<IApplication, MainWindow>[] steps) =>
        _fixture.Run(_fixture.Opened("stored-formulas.csv", Data), _queue, new DocumentOptions { MemorySnapshotLimit = 1 }, null, steps);

    /// <summary>Returns the open inline field in the grid.</summary>
    private static CellField Field(MainWindow window) => window.SubViews.OfType<DataGrid>().Single().SubViews.OfType<CellField>().Single();

    /// <summary>Presses a key on the fake keyboard.</summary>
    private static void Press(IApplication app, Key key) => app.Keyboard.RaiseKeyDownEvent(key);

    /// <summary>Types the given text into the focused view.</summary>
    private static void Type(IApplication app, string text)
    {
        foreach (char character in text)
        {
            Press(app, new Key(character));
        }
    }

    /// <summary>Replaces the inline field's text and presses Enter.</summary>
    private static void Commit(IApplication app, MainWindow window, string text)
    {
        Field(window).SelectAll();
        Type(app, text);
        Press(app, Key.Enter);
    }

    /// <summary>Issues the insertion carrier key and commits the formula through the field.</summary>
    private static void Insert(IApplication app, MainWindow window, bool left, string formula)
    {
        Press(app, left ? MainWindow.InsertFormulaLeftKey : MainWindow.InsertFormulaRightKey);
        Commit(app, window, formula);
    }

    /// <summary>Seeds a formula through the document, leaving the window's current cursor and selection for remapping.</summary>
    private static void InsertIntoMap(MainWindow window, int gap)
    {
        FormulaSet set = window.Document.Formulas;
        ColumnId id = ColumnId.Formula(set.NextId);
        var map = new ColumnMap(window.Model.Map.FileColumnCount, set.Placements.Add((id.Index, gap)));
        Formula formula = FormulaParser.Parse("=1", map.View, id, 1).Formula!;
        window.Document.EditFormulas(set.Insert(gap, 0, "one", formula));
        window.DocumentChanged();
    }

    /// <summary>Lists the headers in view order.</summary>
    private static string[] Headers(MainWindow window) =>
        Enumerable.Range(0, window.Model.Map.Count).Select(window.Model.Layout.Data.Header).ToArray();

    /// <summary>Lists the displayed values of a column from top to bottom.</summary>
    private static string[] Texts(MainWindow window, int column) =>
        Enumerable.Range(0, window.Model.Layout.RowCount).Select(row => window.Model.Layout.Data.CellText(row, column)).ToArray();

    /// <summary>Drains UI posts until the expected computed value is published.</summary>
    private void WaitForValue(MainWindow window, int row, int column, string expected) =>
        _queue.WaitUntil(() => window.Model.Layout.Data.CellText(row, column) == expected);

    /// <summary>Drains UI posts until an asynchronous column command reports completion.</summary>
    private void WaitForMessage(IApplication app, MainWindow window, string expected) =>
        _queue.WaitUntil(() => Screen(app, window).Text(WindowFixture.MessageRow) == expected);

    /// <summary>Draws and reads the fake terminal.</summary>
    private static TerminalScreen Screen(IApplication app, View view) =>
        TerminalHarness.Snapshot(app, view, WindowFixture.Width, WindowFixture.Height);

    /// <summary>Opens a commands dialog and chooses the named command, closing the dialog even if an assertion fails.</summary>
    private static void Choose(IApplication app, Action open, string name, Action<TerminalScreen>? inspect = null)
    {
        using var watch = new DialogWatch(app, "the command palette", view => view is Dialog<int?> { Title: "Commands" }, dialog =>
        {
            try
            {
                inspect?.Invoke(Screen(app, dialog));
                Type(app, name);
                Press(app, Key.Enter);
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
        watch.Finish();
    }

    /// <inheritdoc/>
    public void Dispose() => _fixture.Dispose();
}
