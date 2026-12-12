using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Core.Formulas;

namespace Csvedit.Core.Tests.Document;

/// <summary>Verifies formula steps in the overlay and across document generations.</summary>
public sealed class FormulaHistoryTests
{
    private static readonly CsvLayout Layout = new(',', 0, true, CsvEncoding.Utf8, "\n", QuoteAll: false);
    private const string Content = "a,b,c\nx,y,z\n";

    /// <summary>Row operations move the formulas with their cells in the same undo step as the rows.</summary>
    [Fact]
    public void RowOperationsKeepFormulasWithRowsThroughHistory()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        FormulaSet initial = AddFormula(FormulaSet.Empty, text: "=A1");
        Formula first = initial.Columns[0].FormulaAt(0)!;
        var map = new ColumnMap(3, initial.Placements);
        Formula second = Assert.IsType<Formula>(FormulaParser.Parse("=B1", map.View, ColumnId.Formula(0), 1).Formula);
        initial = initial.SetRange(0, 0, FormulaRanges.MaxRow, null).SetRange(0, 0, 0, first).SetRange(0, 2, 2, second);
        using CsvDocument document = Open(dir, queue, initialFormulas: initial, content: "a,b,c\nr0,x,x\nr1,x,x\nr2,x,x\n");

        void Check(string[] rows, params Formula?[] formulas)
        {
            Assert.Equal(rows, Enumerable.Range(0, document.Rows.RowCount).Select(i => document.Rows.Fields(i)[0]));
            Assert.Equal(formulas, Enumerable.Range(0, rows.Length).Select(i => document.Formulas.Columns[0].FormulaAt(i)));
        }

        document.Edit(o => o.InsertRows(1, 1));
        Check(["r0", "", "r1", "r2"], first, null, null, second);
        document.Edit(o => o.MoveRows(3, 1, 1));
        Check(["r0", "r2", "", "r1"], first, second, null, null);
        document.Edit(o => o.DuplicateRows(0, 2));
        Check(["r0", "r2", "r0", "r2", "", "r1"], first, second, first, second, null, null);
        document.Edit(o => o.DeleteRows(1, 2));
        Check(["r0", "r2", "", "r1"], first, second, null, null);

        Assert.True(document.Undo());
        Check(["r0", "r2", "r0", "r2", "", "r1"], first, second, first, second, null, null);
        Assert.True(document.Undo());
        Check(["r0", "r2", "", "r1"], first, second, null, null);
        Assert.True(document.Undo());
        Check(["r0", "", "r1", "r2"], first, null, null, second);
        Assert.True(document.Undo());
        Check(["r0", "r1", "r2"], first, null, second);
        Assert.False(document.Undo());
        for (int i = 0; i < 4; i++) Assert.True(document.Redo());
        Check(["r0", "r2", "", "r1"], first, second, null, null);
    }

    /// <summary>Rows appended by a paste start blank even when future formula ranges are populated.</summary>
    [Fact]
    public void PasteAppendInsertsBlankFormulaRowsAndSharesHistory()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        FormulaSet initial = AddFormula(FormulaSet.Empty);
        Formula formula = initial.Columns[0].FormulaAt(0)!;
        using CsvDocument document = Open(dir, queue, initialFormulas: initial);

        document.Edit(o => o.SetCells(0, 0, [["edited"], ["appended"]]));
        Assert.Equal(2, document.Rows.RowCount);
        Assert.Equal("edited", document.Rows.Fields(0)[0]);
        Assert.Null(document.Formulas.Columns[0].FormulaAt(1));
        Assert.Same(formula, document.Formulas.Columns[0].FormulaAt(2));
        Assert.True(document.Undo());
        Assert.Same(initial, document.Formulas);
        Assert.Equal("x", document.Rows.Fields(0)[0]);
        Assert.Equal(1, document.Rows.RowCount);
        Assert.True(document.Redo());
        Assert.Null(document.Formulas.Columns[0].FormulaAt(1));
        Assert.Equal("appended", document.Rows.Fields(1)[0]);
    }

    /// <summary>A formula edit changes the version and leaves a clean file as the live base.</summary>
    [Fact]
    public void FormulaEditKeepsTheFileCleanAndSkipsTheFileSnapshot()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue);
        FormulaSet next = AddFormula(FormulaSet.Empty);
        DocumentSnapshot before = document.Snapshot();

        document.EditFormulas(next);

        Assert.False(document.IsDirty);
        Assert.True(document.Version > before.Version);
        Assert.Same(FormulaSet.Empty, before.Formulas);
        Assert.Same(next, document.Snapshot().Formulas);
        using (SnapshotReader reader = document.Snapshot().OpenReader())
        {
            // A snapshot reader opens a stream over the current base, which is still the original file.
            File.WriteAllText(document.Path, "a,b,c\np,q,r\n");
            Assert.Equal(["p", "q", "r"], document.Snapshot().Fields(0, reader));
        }

        File.AppendAllText(document.Path, "new,row\n");
        Assert.Throws<FileChangedException>(() => SetCell(document, "edit"));
        Assert.Same(next, document.Formulas);
    }

    /// <summary>Formula and row edits undo and redo in the order they were made.</summary>
    [Fact]
    public void FormulaAndCellEditsShareAHistory()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue);
        FormulaSet added = AddFormula(FormulaSet.Empty);
        FormulaSet renamed = added.Rename(0, "Renamed");
        document.EditFormulas(added);
        SetCell(document, "edit");
        document.EditFormulas(renamed);

        Assert.True(document.Undo());
        AssertState(document, added, "edit");
        Assert.True(document.Undo());
        AssertState(document, added, "x");
        Assert.False(document.IsDirty);
        Assert.True(document.Undo());
        AssertState(document, FormulaSet.Empty, "x");
        Assert.False(document.Undo());

        Assert.True(document.Redo());
        AssertState(document, added, "x");
        Assert.True(document.Redo());
        AssertState(document, added, "edit");
        Assert.True(document.Redo());
        AssertState(document, renamed, "edit");
        Assert.False(document.Redo());
    }

    /// <summary>A no-op preserves formula redo, and a cell edit discards it.</summary>
    [Fact]
    public void CellEditDropsFormulaRedo()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue);
        FormulaSet added = AddFormula(FormulaSet.Empty);
        var overlay = (Overlay)document.Rows;
        long originalBytes = overlay.EstimatedBytes;
        document.EditFormulas(added);
        long editedBytes = overlay.EstimatedBytes;
        Assert.True(document.Undo());
        Assert.Equal(editedBytes, overlay.EstimatedBytes);

        long version = document.Version;
        document.EditFormulas(FormulaSet.Empty);
        Assert.Equal(version, document.Version);
        Assert.True(document.Redo());
        Assert.Same(added, document.Formulas);

        Assert.True(document.Undo());
        SetCell(document, "edit");
        Assert.True(overlay.EstimatedBytes > originalBytes);
        Assert.False(document.Redo());
        AssertState(document, FormulaSet.Empty, "edit");
    }

    /// <summary>A new formula step discards both local redo steps and future generations.</summary>
    [Fact]
    public void FormulaEditDropsRedoAcrossGenerations()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue);
        FormulaSet added = AddFormula(FormulaSet.Empty);
        document.EditFormulas(added);
        queue.Await(document.InsertColumnsAsync(0, 1));
        Assert.True(document.Undo());
        Assert.True(document.Undo());
        Assert.Same(FormulaSet.Empty, document.Formulas);

        document.EditFormulas(FormulaSet.Empty);
        Assert.True(document.Redo());
        Assert.Same(added, document.Formulas);
        Assert.True(document.Redo());
        Assert.Equal(["", "a", "b", "c"], document.Rows.HeaderFields);
        Assert.True(document.Undo());
        Assert.True(document.Undo());
        FormulaSet branch = AddFormula(FormulaSet.Empty, "Branch");
        document.EditFormulas(branch);

        Assert.False(document.Redo());
        AssertState(document, branch, "x");
        Assert.Equal(["a", "b", "c"], document.Rows.HeaderFields);
    }

    /// <summary>Consolidation carries the formula set and leaves its history traversable in both directions.</summary>
    [Fact]
    public void FormulaStepsCrossAConsolidationBoundary()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, budget: 2048);
        FormulaSet added = AddFormula(FormulaSet.Empty);
        document.EditFormulas(added);
        string cell = new('v', 600);
        SetCell(document, cell);
        Assert.True(document.NeedsConsolidation);

        queue.Await(document.ConsolidateAsync());
        Assert.Same(added, ((Overlay)document.Rows).InitialFormulas);
        AssertState(document, added, cell);
        Assert.False(document.NeedsConsolidation);
        FormulaSet renamed = added.Rename(0, "Renamed");
        document.EditFormulas(renamed);

        Assert.True(document.Undo());
        AssertState(document, added, cell);
        Assert.True(document.Undo());
        AssertState(document, added, "x");
        Assert.Null(document.LastNote);
        Assert.True(document.Undo());
        AssertState(document, FormulaSet.Empty, "x");

        Assert.True(document.Redo());
        AssertState(document, added, "x");
        Assert.True(document.Redo());
        AssertState(document, added, cell);
        Assert.True(document.Redo());
        AssertState(document, renamed, cell);
        Assert.False(document.Redo());
    }

    /// <summary>Formula history can collapse a generation while its initial set survives for undo.</summary>
    [Fact]
    public void UndoIntoACollapsedGenerationRestoresItsInitialFormulaSet()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        FormulaSet initial = AddFormula(FormulaSet.Empty);
        using CsvDocument document = Open(dir, queue, budget: 1024, initialFormulas: initial);
        Assert.False(document.Undo());
        FormulaSet renamed = initial.Rename(0, new string('f', 2000));
        document.EditFormulas(renamed);
        SetCell(document, "edit");
        Assert.False(document.NeedsConsolidation);
        queue.Await(document.ConsolidateAsync());
        AssertState(document, renamed, "edit");

        Assert.True(document.Undo());
        AssertState(document, initial, "x");
        Assert.Same(initial, ((Overlay)document.Rows).InitialFormulas);
        Assert.Equal("Undo went back over 2 edits at once.", document.LastNote);
        Assert.False(document.IsDirty);
    }

    /// <summary>Column commands change the file and formula columns in the same step, in both history directions.</summary>
    [Fact]
    public void ColumnTransformsRewriteFormulasAndUndoRestoresThem()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        FormulaSet initial = AddFormula(FormulaSet.Empty);
        initial = AddFormula(initial, text: "=A1+B1+C1+D1");
        using CsvDocument document = Open(dir, queue, initialFormulas: initial);

        queue.Await(document.InsertColumnsAsync(1, 1));
        FormulaSet inserted = document.Formulas;
        Assert.Equal<int>([0, 1], inserted.Placements);
        Assert.Equal("=A1+C1+D1+E1", Display(inserted, 4));
        Assert.Equal(["a", "", "b", "c"], document.Rows.HeaderFields);

        queue.Await(document.DeleteColumnsAsync([0, 3], removedFormulaIds: [0]));
        FormulaSet deleted = document.Formulas;
        Assert.Equal<int>([1], deleted.Placements);
        Assert.Equal("=#REF!+B1+#REF!+#REF!", Display(deleted, 2));
        Assert.Equal(["", "b"], document.Rows.HeaderFields);

        Assert.True(document.Undo());
        Assert.Same(inserted, document.Formulas);
        Assert.Equal(["a", "", "b", "c"], document.Rows.HeaderFields);
        Assert.True(document.Undo());
        Assert.Same(initial, document.Formulas);
        Assert.Equal(["a", "b", "c"], document.Rows.HeaderFields);
        Assert.False(document.Undo());
        Assert.True(document.Redo());
        Assert.Same(inserted, document.Formulas);
        Assert.True(document.Redo());
        Assert.Same(deleted, document.Formulas);
    }

    /// <summary>Cancellation during a column delete leaves the original set and file generation in place.</summary>
    [Fact]
    public void CancelledColumnDeleteLeavesFormulasInPlace()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        FormulaSet initial = AddFormula(FormulaSet.Empty);
        string content = Content + string.Concat(Enumerable.Repeat("x,y,z\n", 1100));
        using CsvDocument document = Open(dir, queue, initialFormulas: initial, content: content);
        using var cancel = new CancellationTokenSource();

        Task task = document.DeleteColumnsAsync([0], _ => cancel.Cancel(), cancel.Token, removedFormulaIds: [0]);
        Assert.Throws<InvalidOperationException>(() => document.EditFormulas(initial.WithoutFormulas([0])));
        Assert.ThrowsAny<OperationCanceledException>(() => queue.Await(task));

        AssertState(document, initial, "x");
        Assert.Equal(["a", "b", "c"], document.Rows.HeaderFields);
        Assert.False(document.IsDirty);
        Assert.False(document.Undo());
    }

    /// <summary>A refused column delete leaves the formula set untouched.</summary>
    [Fact]
    public void FailedColumnDeleteLeavesFormulasInPlace()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        FormulaSet initial = AddFormula(FormulaSet.Empty);
        string content = Content + string.Join(',', Enumerable.Repeat("x", 1001)) + "\n";
        using CsvDocument document = Open(dir, queue, initialFormulas: initial, content: content);

        Task task = document.DeleteColumnsAsync([0], removedFormulaIds: [0]);
        Assert.Throws<CsvEditException>(() => queue.Await(task));

        AssertState(document, initial, "x");
        Assert.False(document.IsDirty);
        Assert.False(document.Undo());
    }

    /// <summary>Save carries the formula set into the new file generation and clears its history.</summary>
    [Fact]
    public void SaveKeepsFormulaDefinitionsAndClearsHistory()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue);
        FormulaSet added = AddFormula(FormulaSet.Empty);
        document.EditFormulas(added);
        SetCell(document, "edit");
        document.EditFormulas(added.Rename(0, "Future"));
        Assert.True(document.Undo());

        Task save = document.SaveAsync();
        Assert.Throws<InvalidOperationException>(() => document.EditFormulas(added.WithoutFormulas([0])));
        queue.Await(save);
        queue.WaitUntil(() => document.Index.Complete);

        AssertState(document, added, "edit");
        Assert.Same(added, ((Overlay)document.Rows).InitialFormulas);
        Assert.False(document.IsDirty);
        Assert.False(document.Undo());
        Assert.False(document.Redo());
        Assert.Equal("a,b,c\nedit,y,z\n", File.ReadAllText(document.Path));
    }

    /// <summary>Names and formula text are included in the history estimate without triggering consolidation.</summary>
    [Fact]
    public void FormulaHistoryBytesDoNotTriggerConsolidation()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        const int budget = 256;
        using CsvDocument document = Open(dir, queue, budget: budget);
        var overlay = (Overlay)document.Rows;
        FormulaSet added = AddFormula(FormulaSet.Empty, text: "=\"" + new string('x', 1000) + "\"");
        long initialBytes = overlay.EstimatedBytes;

        document.EditFormulas(added);
        Assert.True(overlay.EstimatedBytes > budget);
        Assert.False(document.NeedsConsolidation);
        document.EditFormulas(added.Rename(0, new string('n', 1000)));
        Assert.True(overlay.EstimatedBytes > 4000);
        Assert.False(document.NeedsConsolidation);
        Assert.True(document.Undo());
        Assert.True(document.Undo());
        Assert.True(overlay.EstimatedBytes > budget);
        Assert.False(document.NeedsConsolidation);

        document.EditFormulas(AddFormula(FormulaSet.Empty));
        Assert.InRange(overlay.EstimatedBytes, initialBytes + 1, budget);
        Assert.False(document.NeedsConsolidation);
        Assert.False(document.Redo());
    }

    /// <summary>Opens a three-column test document and waits for its index.</summary>
    private static CsvDocument Open(TempFolder dir, PostQueue queue, long budget = Overlay.BudgetBytes,
        FormulaSet? initialFormulas = null, string content = Content)
    {
        string path = dir.File("data.csv");
        File.WriteAllText(path, content);
        var options = new DocumentOptions { TempRoot = dir.File("temp"), OverlayBudgetBytes = budget, DiskBudgetBytes = 1L << 40 };
        CsvDocument document = CsvDocument.Open(path, Layout, queue.Post, options, initialFormulas);
        queue.WaitUntil(() => document.Index.Complete);
        return document;
    }

    /// <summary>Binds and inserts a formula at the end of the formula area.</summary>
    private static FormulaSet AddFormula(FormulaSet set, string name = "Formula", string text = "=A1")
    {
        var map = new ColumnMap(3, [.. set.Placements, set.NextId]);
        FormulaParseResult result = FormulaParser.Parse(text, map.View, ColumnId.Formula(set.NextId), 1);
        Assert.Null(result.Message);
        return set.Insert(set.Columns.Length, name, Assert.IsType<Formula>(result.Formula));
    }

    /// <summary>Formats the final formula in the view on the first data row.</summary>
    private static string Display(FormulaSet set, int fileColumns) =>
        FormulaFormatter.Format(set.Columns[^1].FormulaAt(0)!, new ColumnMap(fileColumns, set.Placements).View, 1).Text;

    /// <summary>Sets the first cell through the regular document edit path.</summary>
    private static void SetCell(CsvDocument document, string value) => document.Edit(overlay => overlay.SetCells(0, 0, [[value]]));

    /// <summary>Checks the current formula set and first data cell.</summary>
    private static void AssertState(CsvDocument document, FormulaSet set, string cell)
    {
        Assert.Same(set, document.Formulas);
        Assert.Equal(cell, document.Rows.Fields(0)[0]);
    }
}
