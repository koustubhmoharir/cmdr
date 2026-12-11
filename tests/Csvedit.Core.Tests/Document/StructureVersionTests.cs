using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Core.Tests.Formulas;
using Shared.Core;

namespace Csvedit.Core.Tests.Document;

/// <summary>Checks which document operations invalidate position-based formula values.</summary>
public sealed class StructureVersionTests
{
    /// <summary>Advances on each structural step in either direction, including a paste that adds rows.</summary>
    [Fact]
    public void RowOperationsAndHistoryAdvanceTheVersion()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue);
        Assert.Equal(0, document.StructureVersion);
        Step(rows => rows.InsertRows(1, 1));
        Step(rows => rows.DeleteRows(1, 1));
        Step(rows => rows.MoveRows(0, 1, 2));
        Step(rows => rows.DuplicateRows(1, 1));
        Step(rows => rows.SetCells(rows.RowCount - 1, 0, [["in bounds"], ["appended"]]));

        long version = document.StructureVersion;
        document.Edit(rows => rows.MoveRows(0, 1, 0));
        Assert.Equal(version, document.StructureVersion);
        Assert.Throws<ArgumentOutOfRangeException>(() => document.Edit(rows => rows.DeleteRows(0, 999)));
        Assert.Equal(version, document.StructureVersion);

        void Step(Action<Overlay> edit)
        {
            long before = document.StructureVersion;
            document.Edit(edit);
            Assert.Equal(++before, document.StructureVersion);
            Assert.True(document.Undo());
            Assert.Equal(++before, document.StructureVersion);
            Assert.True(document.Redo());
            Assert.Equal(++before, document.StructureVersion);
        }
    }

    /// <summary>Leaves the version unchanged after value, header, formula and consolidation steps.</summary>
    [Fact]
    public void NonstructuralEditsAndConsolidationKeepTheVersion()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue);
        document.Edit(rows => rows.SetCells(0, 0, [["cell"]]));
        document.Edit(rows => rows.SetHeaderCells(0, ["header"]));
        FormulaTestDocument.Install(document, 1, 1, "=A1");
        Assert.Equal(0, document.StructureVersion);
        queue.Await(document.ConsolidateAsync());
        Assert.Equal(0, document.StructureVersion);
        for (int i = 0; i < 3; i++)
        {
            Assert.True(document.Undo());
            Assert.Equal(0, document.StructureVersion);
        }
        for (int i = 0; i < 3; i++)
        {
            Assert.True(document.Redo());
            Assert.Equal(0, document.StructureVersion);
        }
    }

    /// <summary>Advances on transform install and when undo or redo crosses the transformed boundary.</summary>
    [Fact]
    public void TransformAndItsHistoryAdvanceTheVersion()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue);
        queue.Await(document.TransformAsync((input, output, _, _) =>
        {
            input.CopyTo(output);
            return 0;
        }));
        Assert.Equal(1, document.StructureVersion);
        Assert.True(document.Undo());
        Assert.Equal(2, document.StructureVersion);
        Assert.True(document.Redo());
        Assert.Equal(3, document.StructureVersion);
    }

    /// <summary>Invalidates positions when a collapsed overlay loses structural edits and redo restores their rows.</summary>
    [Fact]
    public void CrossingACollapsedOverlayAdvancesTheVersionWhenItChangesPositions()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, budget: 2048);
        document.Edit(rows => rows.InsertRows(0, 1));
        document.Edit(rows => rows.SetCells(0, 0, [[new string('x', 3000)]]));
        queue.Await(document.ConsolidateAsync());
        Assert.Equal(1, document.StructureVersion);
        document.Edit(rows => rows.SetCells(0, 0, [["short"]]));
        Assert.True(document.Undo());
        Assert.Equal(1, document.StructureVersion);
        Assert.True(document.Undo());
        Assert.Equal(3, document.RowCount);
        Assert.Equal(2, document.StructureVersion);
        Assert.True(document.Redo());
        Assert.Equal(4, document.RowCount);
        Assert.Equal(3, document.StructureVersion);
    }

    /// <summary>Advances after either replace path and its undo and redo; a replace that changes nothing does not.</summary>
    [Theory]
    [InlineData(64, true)]
    [InlineData(Overlay.BudgetBytes, false)]
    public async Task ReplaceAndItsHistoryAdvanceTheVersion(long budget, bool asGeneration)
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, budget);
        SearchPattern pattern = SearchPattern.Create(new SearchQuery("match", true, false, false), out _)!;
        Task<ReplaceResult> replace = document.ReplaceAsync(pattern, "changed", new ReplaceScope(0, 3, [0]));
        queue.Await(replace);
        Assert.Equal(asGeneration, (await replace).AsGeneration);
        Assert.Equal(1, document.StructureVersion);
        Assert.True(document.Undo());
        Assert.Equal(2, document.StructureVersion);
        Assert.True(document.Redo());
        Assert.Equal(3, document.StructureVersion);
        queue.Await(document.ReplaceAsync(pattern, "other", new ReplaceScope(0, 3, [0])));
        Assert.Equal(3, document.StructureVersion);
    }

    /// <summary>Opens and indexes a document with one header and three data rows.</summary>
    private static CsvDocument Open(TempFolder dir, PostQueue queue, long budget = Overlay.BudgetBytes)
    {
        string path = dir.File("rows.csv");
        File.WriteAllText(path, "name\nmatch\n2\n3\n");
        var layout = new CsvLayout(',', 0, true, CsvEncoding.Utf8, "\n", QuoteAll: false);
        CsvDocument document = CsvDocument.Open(path, layout, queue.Post,
            new DocumentOptions { TempRoot = dir.File("temp"), OverlayBudgetBytes = budget });
        queue.WaitUntil(() => document.Index.Complete);
        return document;
    }
}
