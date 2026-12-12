using System.Collections.Concurrent;
using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Csvedit.Core.Tests.Document;
using TempFolder = Csvedit.Core.Tests.Document.TempFolder;

namespace Csvedit.Core.Tests.Formulas;

/// <summary>Exercises stored calculations, history, live dependents, copy and guarded publication.</summary>
public sealed class StoredFormulaEngineTests
{
    [Fact]
    public void PartialDefinitionsInvalidateDownstreamStoredResults()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "1\n2\n3\n");
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1", "=SUM(B:B)");
        using var engine = new FormulaEngine(document, queue.Post);
        engine.Update(map);
        queue.WaitUntil(() => engine.StoredProgress is null);
        Assert.Equal(6, Read(engine, 1, 0).Number);

        Formula two = FormulaParser.Parse("=2", map.View, ColumnId.Formula(0), 1).Formula!;
        document.EditFormulas(document.Formulas.SetRange(0, 0, 0, null).SetRange(0, 1, 1, two));
        engine.Update(map);
        queue.WaitUntil(() => engine.StoredProgress is null);
        Assert.Equal(StoredFormulaState.Fresh, engine.StoredState(1));
        Assert.Equal(5, Read(engine, 1, 0).Number);
        Assert.Equal(FormulaValue.Blank, Read(engine, 0, 0));
    }

    /// <summary>Checks a running total and a whole-column range over a live column against full mode.</summary>
    [Fact]
    public void EvaluatesOnEntryAndReportsStructuralStaleness()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "x,y,1\nx,y,2\nx,y,3\n");
        Assert.Equal(FormulaMode.Basic, document.FormulaMode);
        ColumnMap map = FormulaTestDocument.Install(document, 3, 2, "=C2+0", "=E1+D2", "=SUM(D:D)", "=E2+F2", "=G2");
        FormulaJobs.Outcome full = FormulaJobs.Evaluate(document.Snapshot(), map, new(), default);
        using var engine = new FormulaEngine(document, queue.Post);
        engine.Update(map);
        Assert.Equal(StoredFormulaState.Computing, engine.StoredState(1));
        Assert.False(engine.TryGetValue(1, 0, out _));
        queue.WaitUntil(() => engine.StoredState(2) == StoredFormulaState.Fresh);
        Assert.Equal(full.Values![1], Enumerable.Range(0, 3).Select(row => Read(engine, 1, row)));
        Assert.Equal(full.Values![2], Enumerable.Range(0, 3).Select(row => Read(engine, 2, row)));

        engine.TryGetValue(4, 2, out _);
        queue.WaitUntil(() => engine.TryGetPublishedValue(4, 2, out _));
        Assert.Equal(full.Values[4][2], Read(engine, 4, 2));
        Assert.False(engine.IsStaleDependent(3));
        Assert.False(engine.IsStaleDependent(4));

        document.Edit(rows => rows.SetCells(0, 2, [["9"]]));
        engine.Update(map);
        Assert.Equal(StoredFormulaState.Fresh, engine.StoredState(1));
        Assert.Equal(6, Read(engine, 1, 2).Number);

        document.Edit(rows => rows.InsertRows(1, 1));
        engine.Update(map);
        Assert.Equal(StoredFormulaState.Stale, engine.StoredState(1));
        Assert.Equal(StoredFormulaState.Stale, engine.StoredState(2));
        Assert.True(engine.IsStaleDependent(3));
        Assert.True(engine.IsStaleDependent(4));
        Assert.Equal(6, Read(engine, 1, 2).Number);
        Assert.Equal(FormulaValue.Blank, Read(engine, 1, 3));
        engine.TryGetValue(4, 2, out _);
        queue.WaitUntil(() => engine.TryGetPublishedValue(4, 2, out _));
        Assert.Equal(full.Values[4][2], Read(engine, 4, 2));
        Assert.True(document.Undo());
        engine.Update(map);
        Assert.Equal(StoredFormulaState.Stale, engine.StoredState(1));
        Assert.True(engine.Recalculate(out string? reason));
        Assert.Null(reason);
        queue.WaitUntil(() => engine.StoredProgress is null);
        Assert.Equal(StoredFormulaState.Fresh, engine.StoredState(1));
        Assert.Equal(StoredFormulaState.Fresh, engine.StoredState(2));
        Assert.False(engine.IsStaleDependent(4));
        Assert.Equal(14, Read(engine, 1, 2).Number);
        Assert.Equal(14, Read(engine, 2, 2).Number);
    }

    /// <summary>Retains all previous spills when a completed recalculation is cancelled before publication.</summary>
    [Fact]
    public void CancellingBeforePublicationKeepsAllPreviousResults()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "1\n2\n3\n", budget: 0);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=SUM(A:A)", "=SUM(B:B)");
        using var gate = new BlockingCollection<Action>();
        using var engine = new FormulaEngine(document, gate.Add);
        engine.Update(map);
        RunUntil(gate, () => engine.StoredProgress is null);
        string[] firstSpills = SpillFiles(dir);
        Assert.Equal(2, firstSpills.Length);
        document.Edit(rows => rows.SetCells(0, 0, [["9"]]));
        engine.Update(map);

        Assert.True(engine.Recalculate());
        RunUntil(gate, () => engine.StoredProgress == (6, 6));
        Assert.Equal(6, Read(engine, 0, 0).Number);
        Assert.Equal(18, Read(engine, 1, 0).Number);
        engine.CancelStored();
        RunNext(gate);

        Assert.Equal(firstSpills, SpillFiles(dir));
        Assert.Equal(6, Read(engine, 0, 0).Number);
        Assert.Equal(18, Read(engine, 1, 0).Number);
        Assert.Equal(StoredFormulaState.Fresh, engine.StoredState(0));
    }

    /// <summary>Clears removed spills and reruns just the edited definition. Undo and redo restorations wait for F9.</summary>
    [Fact]
    public void EditsAndHistoryOnlyReplaceTheAffectedStores()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "1\n2\n3\n", budget: 0);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=SUM(A:A)", "=SUM(A:A)+1");
        using var engine = new FormulaEngine(document, queue.Post);
        engine.Update(map);
        queue.WaitUntil(() => engine.StoredProgress is null);
        string[] previous = SpillFiles(dir);

        Formula edited = FormulaParser.Parse("=SUM(A:A)+2", map.View, ColumnId.Formula(0), 1).Formula!;
        document.EditFormulas(document.Formulas.ReplaceFormula(0, edited));
        engine.Update(map);
        Assert.Equal(StoredFormulaState.Computing, engine.StoredState(0));
        Assert.Equal(StoredFormulaState.Fresh, engine.StoredState(1));
        queue.WaitUntil(() => engine.StoredProgress is null);
        Assert.Equal(8, Read(engine, 0, 0).Number);
        Assert.Equal(7, Read(engine, 1, 0).Number);
        string unaffected = Assert.Single(previous.Intersect(SpillFiles(dir)));

        document.EditFormulas(document.Formulas.WithoutFormulas([0]));
        engine.Update(new ColumnMap(1, document.Formulas.Placements));
        Assert.Equal(unaffected, Assert.Single(SpillFiles(dir)));
        Assert.Null(engine.StoredProgress);
        Assert.True(document.Undo());
        engine.Update(map);
        Assert.Equal(StoredFormulaState.NoValues, engine.StoredState(0));
        Assert.False(engine.TryGetValue(0, 0, out _));
        Assert.Equal(FormulaEngine.NoStoredValuesMessage, Assert.Throws<InvalidOperationException>(() =>
        {
            _ = engine.CopyBasicAsync(0, 0, [0], (_, _, _) => null, (_, _) => { }, default);
        }).Message);
        Assert.True(document.Redo());
        engine.Update(new ColumnMap(1, document.Formulas.Placements));
        Assert.Equal(unaffected, Assert.Single(SpillFiles(dir)));
        engine.Dispose();
        Assert.Empty(SpillFiles(dir));
    }

    /// <summary>Copies file cells, a stored column and its live dependent across a page boundary.</summary>
    [Fact]
    public async Task CopiesMixedColumnsAndRefusesStaleValues()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, string.Concat(Enumerable.Repeat("1\n", 260)), budget: 14000);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=SUM(A:A)", "=B1+1");
        using var engine = new FormulaEngine(document, queue.Post);
        engine.Update(map);
        queue.WaitUntil(() => engine.StoredProgress is null);
        var progress = new List<int>();
        Task<string?> copy = engine.CopyBasicAsync(255, 257, [0, 1], (snapshot, read, _) =>
        {
            using SnapshotReader reader = snapshot.OpenReader();
            return string.Join("\n", Enumerable.Range(255, 3).Select(row =>
                $"{snapshot.RowForReplace(row, reader).Fields[0]},{read(0, row).ToText()},{read(1, row).ToText()}"));
        }, (done, _) => progress.Add(done), default);
        queue.Await(copy);
        Assert.Equal("1,260,261\n1,260,261\n1,260,261", await copy);
        Assert.Equal([1, 2], progress);

        document.Edit(rows => rows.MoveRows(0, 1, 2));
        engine.Update(map);
        foreach (int id in new[] { 0, 1 })
        {
            Assert.Equal(FormulaEngine.StaleValuesMessage, Assert.Throws<InvalidOperationException>(() =>
            {
                _ = engine.CopyBasicAsync(255, 257, [id], (_, _, _) => null, (_, _) => { }, default);
            }).Message);
        }
    }

    /// <summary>Publishes after a cell edit and rejects a snapshot invalidated by a row insertion.</summary>
    [Theory]
    [InlineData(false, StoredFormulaState.Fresh)]
    [InlineData(true, StoredFormulaState.NoValues)]
    public void PublicationSurvivesDocumentEdits(bool structural, StoredFormulaState expected)
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "1\n2\n3\n");
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=SUM(A:A)");
        using var gate = new BlockingCollection<Action>();
        using var engine = new FormulaEngine(document, gate.Add);
        engine.Update(map);
        RunUntil(gate, () => engine.StoredProgress == (3, 3));
        if (structural) document.Edit(rows => rows.InsertRows(0, 1));
        else document.Edit(rows => rows.SetCells(0, 0, [["9"]]));
        engine.Update(map);
        RunNext(gate);
        Assert.Equal(expected, engine.StoredState(0));
        if (structural)
        {
            Assert.Equal(FormulaValue.Blank, Read(engine, 0, 0));
            Assert.True(engine.Recalculate());
            RunUntil(gate, () => engine.StoredProgress is null);
            Assert.Equal(6, Read(engine, 0, 1).Number);
        }
        else Assert.Equal(6, Read(engine, 0, 0).Number);
    }

    /// <summary>Rejects and releases a result if the file base changed before the publish action runs.</summary>
    [Fact]
    public void FileStatChangeDropsTheCompleteResult()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "1\n2\n3\n", budget: 0);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=SUM(A:A)");
        using var gate = new BlockingCollection<Action>();
        using var engine = new FormulaEngine(document, gate.Add);
        engine.Update(map);
        RunUntil(gate, () => engine.StoredProgress == (3, 3));
        File.AppendAllText(document.Path, "100\n");
        RunNext(gate);
        Assert.Equal(StoredFormulaState.NoValues, engine.StoredState(0));
        Assert.Contains("changed on disk", engine.StoredMessage);
        Assert.Empty(SpillFiles(dir));
    }

    /// <summary>Disposes completed spills on close even if the queued publication is never run.</summary>
    [Fact]
    public void DisposeReleasesSpillsWithoutDrainingPublication()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "1\n2\n3\n", budget: 0);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=SUM(A:A)");
        using var gate = new BlockingCollection<Action>();
        using var engine = new FormulaEngine(document, gate.Add);
        engine.Update(map);
        RunUntil(gate, () => engine.StoredProgress == (3, 3));
        Assert.True(gate.TryTake(out Action? publication, TimeSpan.FromSeconds(30)));
        Assert.Single(SpillFiles(dir));
        engine.Dispose();
        Assert.Empty(SpillFiles(dir));
        publication!();
    }

    /// <summary>Leaves all columns unavailable and deletes partial spills when any column exceeds the work or disk limit.</summary>
    [Theory]
    [InlineData(4, 1000, "Formula too costly")]
    [InlineData(1000, 30, "disk budget")]
    public void FailureInTheSecondColumnDropsTheFirstColumn(long work, long disk, string message)
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = FormulaTestDocument.Open(dir.File("data.csv"), queue, "1\n2\n3\n", new DocumentOptions
        {
            MemorySnapshotLimit = 1,
            FormulaResultBudgetBytes = 0,
            FormulaWorkLimit = work,
            DiskBudgetBytes = disk,
            TempRoot = dir.File("temp"),
        });
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=SUM(A:A)", "=SUM(B:B)");
        using var engine = new FormulaEngine(document, queue.Post);
        engine.Update(map);
        queue.WaitUntil(() => engine.StoredProgress is null);
        Assert.Equal(StoredFormulaState.NoValues, engine.StoredState(0));
        Assert.Equal(StoredFormulaState.NoValues, engine.StoredState(1));
        Assert.Contains(message, engine.StoredMessage);
        Assert.Empty(SpillFiles(dir));
    }

    /// <summary>Runs UI actions one at a time until the test reaches its publication gate.</summary>
    private static void RunUntil(BlockingCollection<Action> gate, Func<bool> ready)
    {
        while (!ready()) RunNext(gate);
    }

    /// <summary>Runs one posted UI action with a bounded wait.</summary>
    private static void RunNext(BlockingCollection<Action> gate)
    {
        Assert.True(gate.TryTake(out Action? action, TimeSpan.FromSeconds(30)));
        action!();
    }

    /// <summary>Reads a published formula value and requires that it be available.</summary>
    private static FormulaValue Read(FormulaEngine engine, int id, int row)
    {
        Assert.True(engine.TryGetPublishedValue(id, row, out FormulaValue value));
        return value;
    }

    /// <summary>Lists formula spill files separately from generation files.</summary>
    private static string[] SpillFiles(TempFolder dir) =>
        Directory.GetFiles(dir.Path, "formula-*", SearchOption.AllDirectories).Order().ToArray();

    /// <summary>Opens and indexes a real document, forcing basic formula mode.</summary>
    private static CsvDocument Open(TempFolder dir, PostQueue queue, string csv, long budget = 1 << 20) =>
        FormulaTestDocument.Open(dir.File("data.csv"), queue, csv,
            new DocumentOptions { MemorySnapshotLimit = 1, FormulaResultBudgetBytes = budget, TempRoot = dir.File("temp") });
}
