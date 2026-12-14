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
    private const string InsertLeft = "Insert column left";
    private const string InsertRight = "Insert column right";
    private readonly WindowFixture _fixture = new();
    private readonly PostQueue _queue = new();

    [Fact]
    public void CompletionInsertsFunctionAndReturnsFocusToFormula()
    {
        Run((app, window) =>
        {
            Press(app, MainWindow.FormulaAreaKey);
            Press(app, MainWindow.EditKey);
            Field(window).SelectAll();
            Type(app, "=sUm");
            InDialog<FilterListDialog>(app, Key.Space.WithCtrl, _ => Press(app, Key.Enter));
            Assert.Equal("=SUM(", Field(window).Text);
            Type(app, "A1:A3)");
            Press(app, Key.Enter);
            WaitForValue(window, 0, 3, "10");
        });
    }

    [Fact]
    public void Column_changes_recalculate_references_without_reinterpreting_formula_results()
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=TYPE(A1)&COLUMNTYPE(A1)&RAW(A1)");
            WaitForValue(window, 0, 3, "IntegerInteger2");
            window.Model.SetColumnType([0], CsvColumnType.Decimal);
            WaitForValue(window, 0, 3, "DecimalDecimal2");
            window.Model.SetColumnType([3], CsvColumnType.Integer);
            WaitForValue(window, 0, 3, "DecimalDecimal2");
            Assert.True(window.Model.Data.TypeMismatch(0, 3));
            window.Model.SetColumnType([0], CsvColumnType.Date, "dd/MM/yyyy");
            WaitForValue(window, 0, 3, "TextDate2");
        });
    }

    [Fact]
    public void Numeric_looking_text_results_are_classified_as_text()
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=TEXT(A1,\"0000\")");
            WaitForValue(window, 0, 3, "0002");
            Assert.Equal(CsvColumnType.Text, window.Model.Data.ColumnType(3));
        });
    }

    [Fact]
    public void Formula_cells_fill_down_and_clear_as_individual_undoable_edits()
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=A1*2");
            var column = Assert.Single(window.Document.Formulas.Columns);
            Assert.NotNull(column.FormulaAt(0));
            Assert.Null(column.FormulaAt(1));
            Press(app, MainWindow.ValueKey);
            column = Assert.Single(window.Document.Formulas.Columns);
            Assert.NotNull(column.FormulaAt(2));
            Press(app, MainWindow.UndoKey);
            Assert.Null(Assert.Single(window.Document.Formulas.Columns).FormulaAt(1));
            Press(app, MainWindow.RedoKey);
            Press(app, Key.CursorDown);
            Press(app, MainWindow.EditKey);
            Commit(app, window, "=99");
            column = Assert.Single(window.Document.Formulas.Columns);
            Assert.NotEqual(column.FormulaAt(0), column.FormulaAt(1));
            Assert.Equal(column.FormulaAt(0), column.FormulaAt(2));
            Press(app, Key.CursorUp);
            Press(app, MainWindow.ClearKey);
            Assert.Null(Assert.Single(window.Document.Formulas.Columns).FormulaAt(1));
            Press(app, MainWindow.UndoKey);
            Assert.NotNull(Assert.Single(window.Document.Formulas.Columns).FormulaAt(1));
            Press(app, MainWindow.EditKey);
            Field(window).SelectAll();
            Press(app, Key.Delete);
            Press(app, Key.Enter);
            Assert.Null(Assert.Single(window.Document.Formulas.Columns).FormulaAt(1));
        });
    }

    [Fact]
    public void Fill_down_respects_a_single_column_rectangle_and_undoes_once()
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=A1");
            GridPosition position = window.Model.Position;
            position.AnchorRow = 0;
            position.AnchorColumn = 3;
            position.Row = 1;
            position.Column = 3;
            Press(app, MainWindow.FillDownKey);
            var column = Assert.Single(window.Document.Formulas.Columns);
            Assert.NotNull(column.FormulaAt(1));
            Assert.Null(column.FormulaAt(2));
            Press(app, MainWindow.UndoKey);
            Assert.Null(Assert.Single(window.Document.Formulas.Columns).FormulaAt(1));
        });
    }

    /// <summary>Formula columns are appended and insertion respects the selected edge.</summary>
    [Fact]
    public void Insertions_stay_in_the_formula_area()
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=1");
            Insert(app, window, left: true, "=2");
            Insert(app, window, left: false, "=3");
            Assert.Equal([ColumnId.File(0), ColumnId.File(1), ColumnId.File(2), ColumnId.Formula(1), ColumnId.Formula(2), ColumnId.Formula(0)], window.Model.Map.View);
            Assert.Equal(["A amount", "B price", "C units", "D ƒ", "E ƒ", "F ƒ"], Headers(window));
        });
    }

    /// <summary>Checks pending and published rendering, then recomputation when a file value changes.</summary>
    [Fact]
    public void Publication_redraws_numeric_values_and_file_edits_recompute_them()
    {
        WindowFixture.Session session = Run(
            (app, window) =>
            {
                Insert(app, window, left: false, "=A1*2");
                Press(app, MainWindow.FillDownKey);
                Assert.Equal("…", window.Model.Layout.Data.CellText(0, 3));
                Assert.Equal(GridCellStyle.Dim, window.Model.Layout.Data.Style(0, 3));
                Assert.False(window.Model.Layout.RightAligned[3]);
                AssertFormulaHeader(window, "Text", "ƒ");
                Assert.Equal(12, window.Model.Layout.Widths[3]);
            },
            (_, window) =>
            {
                ColumnMap map = window.Model.Map;
                WaitForValue(window, row: 2, column: 3, "10");
                Assert.True(window.Model.Layout.RightAligned[3]);
                AssertFormulaHeader(window, "Integer", "ƒ");
                Assert.Equal(GridCellStyle.Computed, window.Model.Layout.Data.Style(2, 3));
                Assert.Equal(12, window.Model.Layout.Widths[3]);
                window.DocumentChanged();
                Assert.Same(map, window.Model.Map);
            },
            (app, window) =>
            {
                window.Model.Position.Column = 0;
                Press(app, MainWindow.EditKey);
                Commit(app, window, "8");
                WaitForValue(window, row: 0, column: 3, "16");
            });

        Assert.Contains("…", session.Screens[1].Text(4), StringComparison.Ordinal);
        Assert.Equal(new Color(0x88, 0xC0, 0xD0), session.Screens[2].At("10").Foreground);
        Assert.Contains("        16", session.Screens[^1].Text(3), StringComparison.Ordinal);
    }

    /// <summary>Checks a running total built from distinct first and subsequent row formulas.</summary>
    [Fact]
    public void Running_total_edits_parse_on_the_shown_row_and_invalid_text_stays_open()
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=A1");
            Press(app, Key.CursorDown);
            Press(app, MainWindow.EditKey);
            Commit(app, window, "=A2+D1");
            Press(app, Key.CursorUp);
            Press(app, MainWindow.FillDownKey);
            WaitForValue(window, 2, 3, "10");
            Assert.Equal(["2", "5", "10"], Texts(window, 3));
            Press(app, MainWindow.EditKey);
            Assert.Equal("=A2+D1", Field(window).Text);
            Commit(app, window, "=E2");
            Assert.True(window.IsEditing);
            Assert.Equal(1, Field(window).InsertionPoint);
            Press(app, Key.Esc);
            FormulaSet set = window.Document.Formulas;
            var column = Assert.Single(set.Columns);
            window.Document.EditFormulas(set.SetRange(column.Id, 0, 0, column.FormulaAt(1)));
            window.DocumentChanged();
            Press(app, Key.CursorUp);
            Press(app, MainWindow.EditKey);
            Assert.Equal("=A2+D1", Field(window).Text);
            Assert.Contains("Formula as on row 2", Message(app, window), StringComparison.Ordinal);
            Press(app, Key.Esc);
            Press(app, new Key('='));
            Type(app, "1/0");
            Press(app, Key.Enter);
            WaitForValue(window, 0, 3, "#DIV/0!");
            Assert.Equal(GridCellStyle.Marked, window.Model.Layout.Data.Style(0, 3));
        });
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
                int x = screen.Text(1).IndexOf("D", StringComparison.Ordinal);
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonDoubleClicked, ScreenPosition = new(x, 3) });
                Assert.Equal("=A1+1", Field(window).Text);
                Press(app, Key.Esc);
                Press(app, MainWindow.UndoKey);
                Assert.Null(Assert.Single(window.Document.Formulas.Columns).FormulaAt(0));
            });
    }

    /// <summary>Entering the formula area creates one blank column as an undoable step.</summary>
    [Fact]
    public void Formula_area_creates_a_blank_column_without_opening_an_editor()
    {
        Run((app, window) =>
        {
            Press(app, MainWindow.FormulaAreaKey);
            Assert.False(window.IsEditing);
            Assert.Single(window.Document.Formulas.Columns);
            Assert.Null(window.Document.Formulas.Columns[0].FormulaAt(0));
            Assert.Equal(3, window.Model.Position.Column);
            Press(app, MainWindow.UndoKey);
            Assert.Empty(window.Document.Formulas.Columns);
        });
    }

    /// <summary>F2 switches between caret movement and reference picking for an existing blank formula cell.</summary>
    [Fact]
    public void Blank_formula_cell_f2_toggles_caret_and_reference_arrows_and_esc_cancels()
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=1");
            Press(app, Key.CursorDown);
            GridPosition position = window.Model.Position;
            position.AnchorRow = 0;
            position.AnchorColumn = 3;
            Press(app, MainWindow.EditKey);
            Assert.Equal(string.Empty, Field(window).Text);
            Press(app, Key.CursorLeft);
            Assert.Equal("=C2", Field(window).Text);
            Color target = new(0xA3, 0xBE, 0x8C);
            Press(app, Key.F2);
            Press(app, Key.CursorLeft);
            Assert.Equal("=C2", Field(window).Text);
            Assert.Equal(2, Field(window).InsertionPoint);
            Press(app, Key.F2);
            Press(app, Key.CursorDown);
            Assert.Equal("=C3", Field(window).Text);
            Assert.Equal((1, 3, 0, 3), (position.Row, position.Column, position.AnchorRow, position.AnchorColumn));
            Press(app, Key.Esc);
            Assert.False(window.IsEditing);
            Assert.NotEqual(target, Screen(app, window).At("5").Background);
            Assert.Null(Assert.Single(window.Document.Formulas.Columns).FormulaAt(1));
        });
    }

    /// <summary>F4 cycles the reference under the caret in both arrow modes.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void F4_cycles_the_touched_reference_in_either_mode(bool textMode)
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=A1+1");
            Press(app, MainWindow.EditKey);
            if (textMode)
            {
                Press(app, Key.F2);
            }

            Field(window).InsertionPoint = 2;
            foreach (string expected in new[] { "=$A$1+1", "=A$1+1", "=$A1+1", "=A1+1" })
            {
                Press(app, Key.F4);
                Assert.Equal(expected, Field(window).Text);
            }

            Press(app, Key.Esc);
        });
    }

    /// <summary>F4 transforms every selected reference while retaining the selection.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void F4_cycles_all_selected_references_and_preserves_selection(bool textMode)
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=A1+A2");
            Press(app, MainWindow.EditKey);
            if (textMode)
            {
                Press(app, Key.F2);
            }

            Field(window).SelectAll();
            Press(app, Key.F4);
            Assert.Equal("=$A$1+$A$2", Field(window).Text);
            Press(app, Key.F4);
            Assert.Equal("=A$1+A$2", Field(window).Text);
            Type(app, "=1");
            Assert.Equal("=1", Field(window).Text);
            Press(app, Key.Esc);
        });
    }

    /// <summary>Changing locks on a picked reference does not end the pick.</summary>
    [Fact]
    public void F4_then_arrow_continues_the_pick_with_its_locks()
    {
        Run((app, window) =>
        {
            Press(app, MainWindow.FormulaAreaKey);
            Press(app, MainWindow.EditKey);
            Press(app, Key.CursorLeft);
            Press(app, Key.F4);
            Assert.Equal("=$C$1", Field(window).Text);
            Press(app, Key.CursorDown);
            Assert.Equal("=$C$2", Field(window).Text);
            Press(app, Key.Esc);
            Assert.Null(Assert.Single(window.Document.Formulas.Columns).FormulaAt(0));
        });
    }

    /// <summary>F2 retains its multiline edit action for ordinary file cells.</summary>
    [Fact]
    public void File_cell_f2_still_opens_multiline_editor()
    {
        Run((app, window) =>
        {
            Press(app, MainWindow.EditKey);
            using var watch = new DialogWatch(app, "the multiline editor", view => view is ValueEditorDialog, view =>
            {
                if (view is IRunnable runnable)
                {
                    app.RequestStop(runnable);
                }
            });
            Press(app, Key.F2);
            watch.Finish();
        });
    }

    /// <summary>Invalid text leaves the existing blank column intact when editing is cancelled.</summary>
    [Fact]
    public void Invalid_formula_can_be_cancelled_after_insertion()
    {
        Run((app, window) =>
        {
            Press(app, MainWindow.FormulaAreaKey);
            Press(app, MainWindow.EditKey);
            Commit(app, window, "invalid");
            Assert.True(window.IsEditing);
            Press(app, Key.Esc);
            Assert.False(window.IsEditing);
            Assert.Null(Assert.Single(window.Document.Formulas.Columns).FormulaAt(0));
        });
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
                Assert.Equal(string.Empty, Field(window).Text);
                Commit(app, window, "total");
                Assert.Equal("D total ƒ", window.Model.Layout.Data.Header(3));
                AssertFormulaHeader(window, "Text", "ƒ");
                if (hasHeader)
                {
                    Assert.Equal("total", window.Model.Layout.HeaderName(3).TrimEnd());
                }
                Assert.False(window.Document.IsDirty);
                Press(app, MainWindow.UndoKey);
                Assert.Equal("D ƒ", window.Model.Layout.Data.Header(3));
                Press(app, MainWindow.RedoKey);
                Assert.Equal("D total ƒ", window.Model.Layout.Data.Header(3));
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
                WaitForValue(window, row: 0, column: 3, "43");
                Press(app, MainWindow.RenameKey);
                Commit(app, window, "total");
                Assert.Equal("D total ƒ", window.Model.Layout.Data.Header(3));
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
                Insert(app, window, left: false, "=D1+1");
                foreach (int selected in window.Model.Selection.SelectedColumns.ToArray())
                    window.Model.Selection.ToggleColumn(selected);
                window.Model.Position.Column = 3;
                Press(app, MainWindow.DeleteColumnsKey);
                Assert.Single(window.Document.Formulas.Columns);
                Assert.Equal(2, window.Model.Position.Column);
                WaitForValue(window, row: 0, column: 3, "#REF!");
                Assert.False(window.Document.IsDirty);
                Assert.Equal(["2", "4", "1"], window.Document.Rows.Fields(0));
                Press(app, MainWindow.UndoKey);
                Assert.Equal(["A amount", "B price", "C units", "D ƒ", "E ƒ"], Headers(window));
                Assert.Equal(ColumnId.File(2), window.Model.Map[window.Model.Position.Column]);
                Press(app, MainWindow.RedoKey);
                Assert.Equal(["A amount", "B price", "C units", "D ƒ"], Headers(window));
                Assert.Equal(ColumnId.File(2), window.Model.Map[window.Model.Position.Column]);
            });
    }

    /// <summary>Insertion creates the selected number of empty formula columns.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Insert_formula_columns_uses_the_selected_count(bool left)
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=1");
            Insert(app, window, left: false, "=2");
            window.Model.Selection.ToggleAllColumns(3, 3);
            Press(app, left ? MainWindow.InsertLeftKey : MainWindow.InsertRightKey);
            Assert.Equal(4, window.Document.Formulas.Columns.Length);
            Assert.Equal(["2", "4", "1"], window.Document.Rows.Fields(0));
            Press(app, MainWindow.UndoKey);
            Assert.Equal(2, window.Document.Formulas.Columns.Length);
        });
    }

    /// <summary>The palette and header menu expose the area and insertion commands.</summary>
    [Fact]
    public void Menus_offer_area_and_column_commands()
    {
        var commands = CsveditHints.GridCommands();
        Assert.Contains(new PaletteCommand(InsertLeft, MainWindow.InsertLeftKey, "^⇧I"), commands);
        Assert.Contains(new PaletteCommand(InsertRight, MainWindow.InsertRightKey, "^I"), commands);
        Run((app, window) =>
        {
            Choose(app, () => Press(app, CommandPalette.OpenKey), "Formula area");
            Assert.Single(window.Document.Formulas.Columns);
            Assert.False(window.IsEditing);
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
                Assert.Equal(13, window.Model.Layout.Widths[3]);
                Press(app, MainWindow.FillDownKey);
                Assert.Equal("…", window.Model.Layout.Data.CellText(0, 3));
                Assert.Equal(GridCellStyle.Dim, window.Model.Layout.Data.Style(0, 3));
                WaitForValue(window, 0, 3, "2");
                GoTo(app, "650:4");
                Assert.Equal(CsvGridData.ComputingFormulas, window.Model.Data.FullText(649, 3));
                Screen(app, window);
                _queue.WaitUntil(() => window.Model.Data.FullText(649, 3) == "1300");
                Press(app, MainWindow.FormulaAreaKey);
                window.Model.Position.Column = 0;
                Press(app, MainWindow.EditKey);
                Commit(app, window, "8");
                WaitForValue(window, 649, 3, "16");
                // The selection includes rows outside the pages drawn around the cursor.
                window.Model.Position.AnchorRow = 255;
                window.Model.Position.AnchorColumn = 3;
                window.Model.Position.Row = 649;
                window.Model.Position.Column = 3;
                Press(app, MainWindow.CopyKey);
                Assert.Contains("Esc cancels", Message(app, window), StringComparison.Ordinal);
                _queue.WaitUntil(() => clipboard.Writes == 1);
                Assert.StartsWith("512\n514\n", clipboard.Text, StringComparison.Ordinal);
                Assert.EndsWith("\n16", clipboard.Text, StringComparison.Ordinal);
                Assert.Equal(395, clipboard.Text.Split('\n').Length);
            });
    }

    /// <summary>Checks stored running totals, stale values and blank inserted rows.</summary>
    [Fact]
    public void Stored_running_total_stays_fixed_until_recalculated()
    {
        RunBasic((app, window) =>
        {
            var clipboard = SetClipboard(app, "original");
            Insert(app, window, left: false, "=A1");
            Press(app, Key.CursorDown);
            Press(app, MainWindow.EditKey);
            Commit(app, window, "=A2+D1");
            Press(app, Key.CursorUp);
            Press(app, MainWindow.FillDownKey);
            WaitForValue(window, 2, 3, "10");
            Assert.Equal(["2", "5", "10"], Texts(window, 3));
            Press(app, MainWindow.FormulaAreaKey);
            window.Model.Position.Column = 0;
            Press(app, MainWindow.EditKey);
            Commit(app, window, "4");
            Assert.Equal(["2", "5", "10"], Texts(window, 3));
            Press(app, Key.F9);
            WaitForValue(window, 2, 3, "11");
            Assert.Equal(["2", "6", "11"], Texts(window, 3));
            window.Model.Position.Row = 0;
            window.Model.Position.Column = 3;
            Insert(app, window, left: false, "=D1*2");
            Press(app, MainWindow.FillDownKey);
            WaitForValue(window, 2, 4, "22");
            window.Model.Position.Row = 2;
            window.Model.Position.Column = 0;
            Press(app, MainWindow.InsertKey);
            _queue.WaitUntil(() => window.Document.RowCount == 4);
            Assert.Null(window.Document.Formulas.Columns[0].FormulaAt(3));
            Assert.Equal("D ƒ!", Headers(window)[3]);
            AssertFormulaHeader(window, null, "ƒ!");
            Assert.Contains("ƒ!", Headers(window)[4], StringComparison.Ordinal);
            Assert.Equal(GridCellStyle.Dim, window.Model.Data.Style(2, 3));
            Assert.Equal(GridCellStyle.Dim, window.Model.Data.Style(2, 4));
            window.Model.Position.Row = 2;
            window.Model.Position.Column = 3;
            InDialog<ValueDialog>(app, MainWindow.ShowValuePaletteKey, dialog =>
            {
                Assert.Equal("11", dialog.SubViews.OfType<TextArea>().Single().Text);
                Press(app, MainWindow.CopyKey);
            });
            Assert.Equal(0, clipboard.Writes);
            Assert.Equal(FormulaEngine.StaleValuesMessage, Message(app, window));
            Press(app, MainWindow.CopyKey);
            WaitForMessage(app, window, FormulaEngine.StaleValuesMessage);
            Press(app, Key.F9);
            WaitForValue(window, 3, 3, "");
            WaitForValue(window, 2, 4, "22");
            _queue.WaitUntil(() => window.Model.Data.Style(2, 3) == GridCellStyle.Computed);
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
            WaitForValue(window, 0, 3, "10");
            Action release = _queue.GateNextBackgroundPost();
            try
            {
                Press(app, Key.F9);
                Assert.Equal("Recalculating…", Message(app, window));
                _queue.ApplyNext();
                _queue.ApplyNext();
                Assert.Equal("Recalculating… 0% — Esc cancels", Message(app, window));
                Assert.Equal("10", window.Model.Data.CellText(0, 3));
                Assert.Equal(GridCellStyle.Dim, window.Model.Data.Style(0, 3));
                Press(app, MainWindow.CopyKey);
                Press(app, MainWindow.EditKey);
                Assert.True(window.IsEditing);
                Press(app, Key.Esc);
                Assert.False(window.IsEditing);
                Press(app, Key.Esc);
                Assert.Equal("Copy cancelled", Message(app, window));
                Press(app, Key.Esc);
                Assert.Equal("Recalculation cancelled", Message(app, window));
                Assert.Equal(GridCellStyle.Computed, window.Model.Data.Style(0, 3));
            }
            finally
            {
                release();
            }

            _queue.ApplyNext();
            Assert.Equal("10", window.Model.Data.CellText(0, 3));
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
            Press(app, MainWindow.ShowValuePaletteKey);
            Assert.Equal(FormulaEngine.NoStoredValuesMessage, Message(app, window));
            Press(app, Key.F9);
            WaitForValue(window, 0, 3, "10");
            Press(app, MainWindow.DeleteColumnsKey);
            Assert.Empty(window.Document.Formulas.Columns);
            Press(app, MainWindow.UndoKey);
            Press(app, Key.CursorRight);
            Assert.Equal("D ƒ!", Headers(window)[3]);
            Assert.Equal("…", window.Model.Data.CellText(0, 3));
            Assert.Equal(GridCellStyle.Dim, window.Model.Data.Style(0, 3));
            Assert.Equal(TextWidth.Truncate("Stored column (whole-column range) · no values: F9 recalculates",
                WindowFixture.Width), Message(app, window));
            Press(app, MainWindow.CopyKey);
            WaitForMessage(app, window, FormulaEngine.NoStoredValuesMessage);
            Press(app, Key.F9);
            WaitForValue(window, 0, 3, "10");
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
            Assert.Equal("D ƒ!", Headers(window)[3]);
            Assert.Equal("…", window.Model.Data.CellText(0, 3));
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
                Press(app, MainWindow.FillDownKey);
                Assert.Equal("The file is still being read.", Message(app, window));
                InsertIntoMap(window);
                Assert.Equal("D one ƒ", window.Model.Layout.Data.Header(3));
                Assert.Equal("…", window.Model.Layout.Data.CellText(0, 3));
            },
            (app, window) =>
            {
                _queue.WaitUntil(() => window.Document.Index.Complete);
                Press(app, MainWindow.FillDownKey);
                WaitForValue(window, row: 2, column: 3, "1");
                Assert.True(window.Document.Index.Complete);
                Assert.Equal(["1", "1", "1"], Texts(window, 3));
            });
        Assert.Contains("Text ƒ", session.Screens[1].Text(1), StringComparison.Ordinal);
    }

    /// <summary>Shift selection remains within the active area.</summary>
    [Fact]
    public void Selection_stays_in_the_active_area()
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=1");
            Press(app, Key.CursorLeft.WithShift);
            Assert.True(window.Model.Position.Column >= 3);
            Assert.True(window.Model.Position.AnchorColumn is null or >= 3);
        });
    }

    /// <summary>Paste cannot cross from the file area into the formula area.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Paste_refuses_a_footprint_that_crosses_the_separator(bool terminal)
    {
        Run((app, window) =>
        {
            const string pasted = "7\n8\t9";
            var clipboard = SetClipboard(app, pasted);
            Insert(app, window, left: false, "=1");
            Press(app, MainWindow.FormulaAreaKey);
            window.Model.Position.Column = 2;
            window.Model.Position.Row = 2;
            long version = window.Document.Version;
            if (terminal) app.RaisePasteEvent(pasted);
            else Press(app, MainWindow.PasteKey);
            Assert.Equal("Paste would cover a formula column", Message(app, window));
            Assert.Equal(version, window.Document.Version);
            Assert.Equal(["5", "8", "3"], window.Document.Rows.Fields(2));
            Assert.Equal(0, clipboard.Writes);
        });
    }

    /// <summary>Find begins in the file area when invoked from a formula.</summary>
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 2)]
    public void Find_from_a_formula_starts_in_the_file_area(bool next, int expectedColumn)
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=1");
            window.Model.Position.Row = 1;
            window.Search.SetQuery(new SearchQuery(".", false, false, true));
            Press(app, next ? MainWindow.FindNextKey : MainWindow.FindPreviousKey);
            _queue.WaitUntil(() => !window.Search.IsSearching);
            Assert.Equal((next ? 2 : 1, expectedColumn), (window.Model.Position.Row, window.Model.Position.Column));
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
            InsertIntoMap(window);
            _queue.WaitUntil(() => !window.Search.IsSearching);
            Assert.Equal((0, 0), (window.Model.Position.Row, window.Model.Position.Column));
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
            Assert.Equal((0, 3), (window.Model.Position.Row, window.Model.Position.Column));
            Assert.Equal(version, window.Document.Version);
            Assert.Equal(0, clipboard.Writes);
        });
    }

    /// <summary>Copies formula values, errors and blanks in formula-area order.</summary>
    [Fact]
    public void Formula_copy_serializes_values_in_view_order()
    {
        Run((app, window) =>
        {
            var clipboard = SetClipboard(app, "original");
            Insert(app, window, left: false, "=A1");
            Insert(app, window, left: false, "=1/0");
            Insert(app, window, left: false, "=A$99");
            WaitForValue(window, 0, 4, "#DIV/0!");
            window.Model.Position.AnchorRow = 0;
            window.Model.Position.AnchorColumn = 3;
            window.Model.Position.Row = 1;
            window.Model.Position.Column = 5;
            Press(app, MainWindow.CopyKey);
            Assert.Equal("2\t#DIV/0!\t\n\t\t", clipboard.Text);
            Press(app, MainWindow.CopyCsvKey);
            Assert.Equal("2,#DIV/0!,\n,,", clipboard.Text);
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
            SelectRange(window, lastRow: 1, lastColumn: 3);
            Press(app, MainWindow.CopyKey);
            Assert.Equal("Computing formulas… Esc cancels", Message(app, window));
            Assert.Equal("original", clipboard.Text);
            Press(app, Key.CursorRight);
            WaitForValue(window, 0, 3, "4");
            Assert.Equal("4\n", clipboard.Text);
            Assert.Equal("Copied 2 cells", Message(app, window));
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
                // Other callbacks can arrive before the index's first batch. Stop before the completion post.
                while (window.Model.Data.RowCount == 0 && !window.Document.Index.Complete)
                {
                    _queue.ApplyNext();
                }
                Assert.False(window.Document.Index.Complete);
                Assert.True(window.Model.Data.RowCount > 0);
                var clipboard = SetClipboard(app, "original");
                Insert(app, window, left: false, "=A1*2");
                Press(app, MainWindow.CopyCsvKey);
                Assert.Equal("Computing formulas… Esc cancels", Message(app, window));
                Assert.Equal(0, clipboard.Writes);
                WaitForValue(window, 0, 3, "4");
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
                window.Model.Position.Column = reason == "file" ? 0 : 3;
                Press(app, MainWindow.EditKey);
                Commit(app, window, reason == "file" ? "8" : "=16");
                value = "16";
            }

            WaitForValue(window, 0, 3, value);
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
                Press(app, MainWindow.FormulaAreaKey);
                window.Model.Position.Column = 0;
                WaitForValue(window, 0, 3, "#NUM!");
                Assert.Equal(limited, Message(app, window));
                Press(app, MainWindow.FormulaAreaKey);
                Assert.Equal(limited, Message(app, window));
                Press(app, MainWindow.CopyKey);
                Assert.Equal(limited, Message(app, window));
                Assert.Equal("original", clipboard.Text);
                Assert.Equal(0, clipboard.Writes);
                Press(app, MainWindow.FormulaAreaKey);
                window.Model.Position.Column = 0;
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
            WaitForValue(window, 0, 3, "4");
            window.DocumentChanged();
            Assert.Equal("D: 4 · =A1*2", Message(app, window));
            InDialog<ValueDialog>(app, MainWindow.ShowValuePaletteKey, dialog =>
                Assert.Equal("4", dialog.SubViews.OfType<TextArea>().Single().Text));
            Press(app, Key.CursorDown);
            Press(app, MainWindow.EditKey);
            Assert.Equal(string.Empty, Field(window).Text);
            Press(app, Key.Esc);
        });
    }

    /// <summary>Checks formula names, raw header names, and view numbers in the go-to dialog.</summary>
    [Fact]
    public void Go_to_resolves_names_in_the_combined_view()
    {
        Run((app, window) =>
        {
            Insert(app, window, left: false, "=A1*2");
            Press(app, MainWindow.RenameKey);
            Commit(app, window, "total");
            GoTo(app, "2:PRICE");
            Assert.Equal((1, 1), (window.Model.Position.Row, window.Model.Position.Column));
            GoTo(app, "3:total");
            Assert.Equal((2, 3), (window.Model.Position.Row, window.Model.Position.Column));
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
            WaitForValue(window, 0, 3, "4");
            CsvDocument original = window.Document;
            FormulaSet set = original.Formulas;
            File.WriteAllText(file.Path, Data.Replace("2,4,1", "20,4,1", StringComparison.Ordinal));
            window.CheckExternalChange();
            Assert.NotSame(original, window.Document);
            Assert.Same(set, window.Document.Formulas);
            Assert.False(window.Document.Rows.CanUndo);
            WaitForValue(window, 0, 3, "40");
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
            WaitForValue(window, 0, 3, "6");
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
                    Press(app, MainWindow.FormulaAreaKey);
                    window.Model.Position.Column = 0;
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

        using var flow = new ScriptedFlow(app, steps.ToArray());
        var layouts = new LayoutMemory(null);
        OpenedCsv? next = RunGrid(app, first, layouts, () => (PickOutcome.Chosen, second));
        flow.Finish();
        Assert.NotNull(next);

        using IApplication secondApp = Application.Create();
        secondApp.Init("ansi");
        secondApp.Driver!.SetScreenSize(72, 30);
        using var secondFlow = new ScriptedFlow(secondApp, new ScriptedFlow.Step("the second window", view => view is MainWindow { Document.Index.Complete: true }, view =>
        {
            var window = (MainWindow)view;
            Assert.Equal(second.Path, window.Document.Path);
            Assert.Empty(window.Document.Formulas.Columns);
            Press(secondApp, Key.Q.WithCtrl);
        }));
        RunGrid(secondApp, next, layouts, () => (PickOutcome.Back, null));
        secondFlow.Finish();
    }

    // Opens a file as the grid does (its layout resolved, then its window) and runs the window until it stops. Returns the file that the
    // window switched to, or null.
    private static OpenedCsv? RunGrid(IApplication app, OpenedCsv file, LayoutMemory layouts, Func<(PickOutcome Outcome, OpenedCsv? File)> pick)
    {
        CsveditHost.Opening opening = CsveditHost.ResolveOpening(app, file, layouts)!;
        using var window = new MainWindow(opening.File, opening.Layout, opening.FrozenColumns, layouts, pick, action => app.Invoke(action));
        app.Run(window);
        return window.SwitchTo;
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
        position.AnchorColumn = 3;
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

    /// <summary>Inserts a blank formula column and commits its first formula through the field.</summary>
    private static void Insert(IApplication app, MainWindow window, bool left, string formula)
    {
        if (window.Model.Position.Column < window.Model.Map.FileColumnCount)
        {
            Press(app, MainWindow.FormulaAreaKey);
        }
        else
        {
            Press(app, left ? MainWindow.InsertLeftKey : MainWindow.InsertRightKey);
        }
        Press(app, MainWindow.EditKey);
        Commit(app, window, formula);
        Press(app, Key.CursorUp);
    }

    /// <summary>Seeds a formula through the document, leaving the window's current cursor and selection for remapping.</summary>
    private static void InsertIntoMap(MainWindow window)
    {
        FormulaSet set = window.Document.Formulas;
        ColumnId id = ColumnId.Formula(set.NextId);
        var map = new ColumnMap(window.Model.Map.FileColumnCount, set.Placements.Append(id.Index).ToArray());
        Formula formula = FormulaParser.Parse("=1", map.View, id, 1).Formula!;
        window.Document.EditFormulas(set.Insert(0, "one", formula));
        window.DocumentChanged();
    }

    /// <summary>Lists the headers in view order.</summary>
    private static string[] Headers(MainWindow window) =>
        Enumerable.Range(0, window.Model.Map.Count).Select(window.Model.Layout.Data.Header).ToArray();

    /// <summary>Checks the formula label, inferred type, and right-edge state marker.</summary>
    private static void AssertFormulaHeader(MainWindow window, string? type, string marker)
    {
        string header = window.Model.Layout.Header(3);
        Assert.StartsWith("D ", header, StringComparison.Ordinal);
        Assert.EndsWith(marker, header, StringComparison.Ordinal);
        string actualType = header[2..^marker.Length].Trim();
        if (type is null)
        {
            Assert.Contains(actualType, new[] { "Text", "Integer" });
        }
        else
        {
            Assert.Equal(type, actualType);
        }
    }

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
        using var watch = new DialogWatch(app, "the command palette", view => view is CommandPaletteDialog, dialog =>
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
