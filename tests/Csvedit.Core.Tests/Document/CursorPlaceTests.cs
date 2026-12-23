using Csvedit.Core.Csv;
using Csvedit.Core.Document;

namespace Csvedit.Core.Tests.Document;

/// <summary>
/// The place of the cursor that each undo step keeps: undo gives where it was when the change was made, redo where it was before the undo,
/// within an overlay, across transformed generations and across a consolidation.
/// </summary>
public sealed class CursorPlaceTests
{
    private static readonly CsvLayout Layout = new(',', 0, true, CsvEncoding.Utf8, "\n", QuoteAll: false);

    private CellPlace? _cursor;

    private CsvDocument Open(TempFolder dir, PostQueue queue)
    {
        string path = dir.File("data.csv");
        File.WriteAllText(path, "a,b\n1,2\n3,4\n5,6\n");
        CsvDocument document = CsvDocument.Open(path, Layout, queue.Post, new DocumentOptions { TempRoot = dir.File("temp") });
        queue.WaitUntil(() => document.Index.Complete);
        document.Cursor = () => _cursor;
        return document;
    }

    // Undoes or redoes, and moves the cursor as a view does.
    private void Step(Func<bool> step, CsvDocument document, CellPlace? expected)
    {
        Assert.True(step());
        Assert.Equal(expected, document.CursorAfterStep);
        _cursor = document.CursorAfterStep ?? _cursor;
    }

    [Fact]
    public void Undo_and_redo_of_edits_and_column_inserts_give_the_places_in_turn()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue);

        _cursor = new CellPlace(0, 1);
        document.Edit(overlay => overlay.InsertRows(1, 1));
        _cursor = new CellPlace(2, 0);
        queue.Await(document.InsertColumnsAsync(1, 1));
        _cursor = new CellPlace(3, 2);
        document.Edit(overlay => overlay.SetCells(3, 2, [["x"]]));
        _cursor = new CellPlace(1, 1);

        for (int round = 0; round < 2; round++)
        {
            Step(document.Undo, document, new CellPlace(3, 2));
            Step(document.Undo, document, new CellPlace(2, 0));
            Step(document.Undo, document, new CellPlace(0, 1));
            Assert.False(document.Undo());
            Assert.Null(document.CursorAfterStep);

            Step(document.Redo, document, new CellPlace(2, 0));
            Step(document.Redo, document, new CellPlace(3, 2));
            Step(document.Redo, document, new CellPlace(1, 1));
            Assert.False(document.Redo());
        }
    }

    [Fact]
    public void A_step_before_a_consolidation_keeps_its_place()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue);

        _cursor = new CellPlace(2, 1);
        document.Edit(overlay => overlay.DeleteRows(2, 1));
        _cursor = new CellPlace(1, 1);
        queue.Await(document.ConsolidateAsync());
        _cursor = new CellPlace(0, 0);

        Step(document.Undo, document, new CellPlace(2, 1));
        Assert.Equal(3, document.RowCount);
        Step(document.Redo, document, new CellPlace(0, 0));
        Assert.Equal(2, document.RowCount);
    }

    [Fact]
    public void Without_a_view_no_place_is_given()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue);
        document.Cursor = null;

        document.Edit(overlay => overlay.DeleteRows(0, 1));
        Step(document.Undo, document, null);
        Step(document.Redo, document, null);
    }
}
