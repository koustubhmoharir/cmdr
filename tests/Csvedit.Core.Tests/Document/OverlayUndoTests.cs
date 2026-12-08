using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using static Csvedit.Core.Tests.Document.OverlayTestSupport;

namespace Csvedit.Core.Tests.Document;

public class OverlayUndoTests
{
    /// <summary>Runs an operation, checks that undo restores the rows and the clean state, and that redo re-applies it.</summary>
    private static void AssertUndoAndRedo(Overlay overlay, Action operation)
    {
        var before = State(overlay);
        bool wasDirty = overlay.IsDirty;
        long version = overlay.Version;

        operation();

        var after = State(overlay);
        Assert.NotEqual(before, after);
        Assert.True(overlay.CanUndo);
        Assert.False(overlay.CanRedo);

        Assert.True(overlay.Undo());
        Assert.Equal(before, State(overlay));
        Assert.Equal(wasDirty, overlay.IsDirty);
        Assert.True(overlay.Version > version);

        Assert.True(overlay.Redo());
        Assert.Equal(after, State(overlay));
        Assert.True(overlay.IsDirty);
    }

    /// <summary>The rows, the header and the skipped-lines text.</summary>
    private static List<string> State(Overlay overlay) =>
        Rows(overlay).Append("H:" + string.Join("\u001f", overlay.HeaderFields)).Append("S:" + overlay.SkippedText).ToList();

    [Fact]
    public void EverySetCellsKindIsUndoneAndRedone()
    {
        Overlay overlay = Messy(out _);
        AssertUndoAndRedo(overlay, () => overlay.SetCells(0, 1, [["ANN"]]));

        overlay = Messy(out _);
        AssertUndoAndRedo(overlay, () => overlay.SetCells(4, 0, [["x"], ["y"], ["z"]]));

        overlay = Messy(out _);
        AssertUndoAndRedo(overlay, () => overlay.SetCells(0, 4, [["E"]]));
    }

    [Fact]
    public void InsertDeleteMoveDuplicateAndHeaderAndSkippedAreUndoneAndRedone()
    {
        Overlay overlay = Simple(4, out _);
        AssertUndoAndRedo(overlay, () => overlay.InsertRows(2, 2));

        overlay = Simple(4, out _);
        AssertUndoAndRedo(overlay, () => overlay.DeleteRows(1, 2));

        overlay = Simple(4, out _);
        AssertUndoAndRedo(overlay, () => overlay.MoveRows(0, 2, 2));

        overlay = Simple(4, out _);
        AssertUndoAndRedo(overlay, () => overlay.DuplicateRows(0, 3));

        overlay = Messy(out _);
        AssertUndoAndRedo(overlay, () => overlay.SetHeaderCells(0, ["ID"]));

        overlay = Messy(out _);
        AssertUndoAndRedo(overlay, () => overlay.SetSkippedText("# note"));
    }

    [Fact]
    public void UndoAndRedoWithNothingToDoReturnFalse()
    {
        Overlay overlay = Simple(2, out _);

        Assert.False(overlay.CanUndo);
        Assert.False(overlay.CanRedo);
        Assert.False(overlay.Undo());
        Assert.False(overlay.Redo());
    }

    [Fact]
    public void ANewOperationClearsTheRedoSteps()
    {
        Overlay overlay = Simple(3, out _);
        overlay.SetCells(0, 1, [["A"]]);
        Assert.True(overlay.Undo());
        Assert.True(overlay.CanRedo);

        overlay.SetCells(0, 1, [["B"]]);

        Assert.False(overlay.CanRedo);
        Assert.False(overlay.Redo());
        Assert.Equal(new[] { "r0", "B" }, overlay.Fields(0));
    }

    [Fact]
    public void UndoingADeleteBringsBackTheDeletedRowsEdits()
    {
        Overlay overlay = Simple(3, out _);
        overlay.SetCells(1, 1, [["E"]]);
        overlay.DeleteRows(1, 1);
        Assert.Equal(new[] { "r0", "r2" }, Col0(overlay));

        Assert.True(overlay.Undo());

        Assert.Equal(new[] { "r1", "E" }, overlay.Fields(1));
        Assert.Equal(new BaseRowRef(1), overlay.Resolve(1));
        Assert.NotNull(overlay.EditOf(1));
    }

    [Fact]
    public void UndoingEverythingIsClean()
    {
        Overlay overlay = Messy(out _);
        overlay.SetCells(0, 1, [["ANN"]]);
        overlay.InsertRows(1, 2);
        overlay.MoveRows(0, 1, 3);
        overlay.DeleteRows(0, 2);
        overlay.DuplicateRows(1, 1); // row 0 is now the truncated one, which cannot be duplicated
        overlay.SetHeaderCells(0, ["ID"]);
        overlay.SetSkippedText("# note");
        Assert.True(overlay.IsDirty);

        while (overlay.Undo())
        {
        }

        Assert.False(overlay.IsDirty);
        Assert.Equal(5, overlay.RowCount);
        Assert.Equal(new[] { "1", "ann", "Paris" }, overlay.Fields(0));
        Assert.Null(overlay.HeaderEdit);
        Assert.Null(overlay.SkippedText);
    }

    [Fact]
    public void ARefusedOperationLeavesNoUndoStep()
    {
        Overlay overlay = Messy(out _);

        Assert.Throws<CsvEditException>(() => overlay.SetCells(1, 2, [["x"]]));

        Assert.False(overlay.CanUndo);
    }

    [Fact]
    public void AnEditedMalformedRecordIsSavedWellFormed()
    {
        const string text = "id,name,city\n1,ann,Paris\n5,\"unclosed,x\n";
        var fixture = new SaveFixture(Encoding.UTF8.GetBytes(text), SaveFixture.LayoutOf());
        Overlay overlay = fixture.NewOverlay();
        Assert.True(overlay.IsMalformed(1));
        IReadOnlyList<string> shown = overlay.Fields(1);

        overlay.SetCells(1, 0, [["6"]]);
        string saved = fixture.SaveText(overlay);

        // The saved file reads back with no malformed record, and the row holds the edit and the values the grid showed.
        var reread = new SaveFixture(Encoding.UTF8.GetBytes(saved), SaveFixture.LayoutOf()).NewOverlay();
        Assert.False(reread.IsMalformed(1));
        Assert.Equal(["6", .. shown.Skip(1)], reread.Fields(1));
        Assert.StartsWith("id,name,city\n1,ann,Paris\n", saved);
    }

    [Fact]
    public void SetCellValuesSavesExactBytesAndUndoAndRedoRestoreThem()
    {
        const string text = "id,name\n1,ann\n2,bob\n3,carla\n";
        var fixture = new SaveFixture(Encoding.UTF8.GetBytes(text), SaveFixture.LayoutOf());
        Overlay overlay = fixture.NewOverlay();

        overlay.SetCellValues([new CellWrite(0, 1, "ANN"), new CellWrite(2, 1, "CARLA")]);

        const string changed = "id,name\n1,ANN\n2,bob\n3,CARLA\n";
        Assert.Equal(changed, fixture.SaveText(overlay));
        Assert.True(overlay.Undo());
        Assert.Equal(text, fixture.SaveText(overlay));
        Assert.True(overlay.Redo());
        Assert.Equal(changed, fixture.SaveText(overlay));
    }

    [Fact]
    public void SetCellValuesKeepsTheQuotesOfAQuotedFieldAndQuotesAValueThatNeedsThem()
    {
        const string text = "id,name\n1,\"ann\"\n2,bob\n";
        var fixture = new SaveFixture(Encoding.UTF8.GetBytes(text), SaveFixture.LayoutOf());
        Overlay overlay = fixture.NewOverlay();

        overlay.SetCellValues([new CellWrite(0, 1, "x,y")]);

        const string changed = "id,name\n1,\"x,y\"\n2,bob\n";
        Assert.Equal(changed, fixture.SaveText(overlay));
        Assert.True(overlay.Undo());
        Assert.Equal(text, fixture.SaveText(overlay));
        Assert.True(overlay.Redo());
        Assert.Equal(changed, fixture.SaveText(overlay));
    }

    [Fact]
    public void SetCellValuesOnAnInsertedRowSavesItsValuesAndUndoRemovesThem()
    {
        const string text = "id,name\n1,ann\n";
        var fixture = new SaveFixture(Encoding.UTF8.GetBytes(text), SaveFixture.LayoutOf());
        Overlay overlay = fixture.NewOverlay();
        overlay.InsertRows(1, 1);

        overlay.SetCellValues([new CellWrite(1, 0, "7"), new CellWrite(1, 1, "zed")]);
        Assert.Equal("id,name\n1,ann\n7,zed\n", fixture.SaveText(overlay));

        Assert.True(overlay.Undo());
        Assert.Equal("id,name\n1,ann\n,\n", fixture.SaveText(overlay));
        Assert.True(overlay.Undo());
        Assert.Equal(text, fixture.SaveText(overlay));
    }
}
