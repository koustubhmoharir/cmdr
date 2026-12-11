using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Csvedit.Tui;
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

    /// <summary>Checks the basic-mode placeholder and message without allocating a large test file.</summary>
    [Fact]
    public void Basic_mode_keeps_formula_cells_pending_and_shows_the_mode_message()
    {
        OpenedCsv file = _fixture.Opened("basic.csv", Data);
        WindowFixture.Session session = _fixture.Run(file, _queue, new DocumentOptions { MemorySnapshotLimit = 1 }, null,
            (app, window) =>
            {
                Assert.Equal(FormulaMode.Basic, window.Document.FormulaMode);
                Insert(app, window, left: false, "=1");
                Assert.Equal("…", window.Model.Layout.Data.CellText(0, 1));
                Assert.Equal(GridCellStyle.Dim, window.Model.Layout.Data.Style(0, 1));
            });
        Assert.Contains("unavailable in basic mode", session.Screens[^1].Text(WindowFixture.MessageRow), StringComparison.Ordinal);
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

    /// <summary>Runs the fake terminal over a fresh CSV with an already indexed header and data.</summary>
    private WindowFixture.Session Run(params Action<IApplication, MainWindow>[] steps) =>
        _fixture.Run(_fixture.Opened("formulas.csv", Data), _queue, null, null, steps);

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
