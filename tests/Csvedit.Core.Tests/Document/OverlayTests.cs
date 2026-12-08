using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using static Csvedit.Core.Tests.Document.OverlayTestSupport;

namespace Csvedit.Core.Tests.Document;

public class OverlayTests
{
    private const string FieldsLimitMessage = "This row has more than 1,000 fields; its field count cannot change.";
    private const string TruncatedMessage = "The value is longer than 32,767 characters and cannot be edited.";

    [Fact]
    public void BaseRowsShowTheReadersFieldsTruncationHiddenFieldsAndMalformedRecords()
    {
        Overlay overlay = Messy(out _);

        Assert.Equal(5, overlay.RowCount);
        Assert.Equal(new[] { "1", "ann", "Paris" }, overlay.Fields(0));
        Assert.Equal(CellState.None, overlay.Cell(0, 0));
        Assert.Equal(CellState.Missing, overlay.Cell(0, 3));
        Assert.Equal(new[] { "2", "bob", "Lyon," }, overlay.Fields(1));
        Assert.Equal(CellState.Truncated, overlay.Cell(1, 2));
        Assert.Equal(new[] { "3", "carla", "Rome" }, overlay.Fields(2));
        Assert.Equal(2, overlay.HiddenFields(2));
        Assert.Equal(CellState.Missing, overlay.Cell(2, 3));
        Assert.True(overlay.IsMalformed(4));
        Assert.Equal("Unclosed quote", overlay.MalformedReason(4));
        Assert.False(overlay.IsMalformed(0));
        Assert.Null(overlay.MalformedReason(0));
        Assert.False(overlay.IsDirty);
    }

    [Fact]
    public void EditedCellIsEditedAndRevertingItToTheOriginalRemovesTheEdit()
    {
        Overlay overlay = Messy(out _);

        overlay.SetCells(0, 1, [["ANN"]]);

        Assert.Equal(new[] { "1", "ANN", "Paris" }, overlay.Fields(0));
        Assert.Equal(CellState.Edited, overlay.Cell(0, 1));
        Assert.Equal(CellState.None, overlay.Cell(0, 0));
        Assert.NotNull(overlay.EditOf(0));
        Assert.True(overlay.IsDirty);

        overlay.SetCells(0, 1, [["ann"]]);

        Assert.Null(overlay.EditOf(0));
        Assert.Equal(CellState.None, overlay.Cell(0, 1));
        Assert.False(overlay.IsDirty);
    }

    [Fact]
    public void EditingAMalformedRowMakesItWellFormed()
    {
        Overlay overlay = Messy(out _);

        overlay.SetCells(4, 0, [["9"]]);

        Assert.False(overlay.IsMalformed(4));
        Assert.Null(overlay.MalformedReason(4));
        Assert.Equal("9", overlay.Fields(4)[0]);
    }

    [Fact]
    public void EditingATruncatedCellIsRefusedAndChangesNothing()
    {
        Overlay overlay = Messy(out _);
        long version = overlay.Version;
        var before = Rows(overlay);

        // The first row of the block is valid; the truncated cell makes the whole block refused.
        var exception = Assert.Throws<CsvEditException>(() => overlay.SetCells(0, 1, [["Q", "R"], ["S", "T"]]));

        Assert.Equal(TruncatedMessage, exception.Message);
        Assert.Equal(version, overlay.Version);
        Assert.Equal(before, Rows(overlay));
        Assert.False(overlay.CanUndo);
    }

    [Fact]
    public void ChangingTheFieldCountOfARowWithHiddenFieldsIsRefusedButOtherCellsAreNot()
    {
        Overlay overlay = Messy(out _);
        long version = overlay.Version;

        var exception = Assert.Throws<CsvEditException>(() => overlay.SetCells(2, 3, [["x"]]));
        Assert.Equal(FieldsLimitMessage, exception.Message);
        Assert.Equal(version, overlay.Version);
        Assert.Equal(new[] { "3", "carla", "Rome" }, overlay.Fields(2));

        overlay.SetCells(2, 2, [["Roma"]]);
        Assert.Equal(new[] { "3", "carla", "Roma" }, overlay.Fields(2));
        Assert.Equal(2, overlay.HiddenFields(2));
    }

    [Theory]
    [InlineData(1)] // a truncated value
    [InlineData(2)] // hidden fields
    public void DuplicatingARowThatWouldLoseDataIsRefusedAndChangesNothing(int row)
    {
        Overlay overlay = Messy(out _);
        long version = overlay.Version;
        var before = Rows(overlay);

        var exception = Assert.Throws<CsvEditException>(() => overlay.DuplicateRows(0, row + 1));

        Assert.StartsWith("A row with a value longer than 32,767 characters or more than 1,000 fields cannot be duplicated", exception.Message);
        Assert.Equal(version, overlay.Version);
        Assert.Equal(before, Rows(overlay));
        Assert.False(overlay.CanUndo);
    }

    [Fact]
    public void SettingAMissingCellAppendsEmptyFieldsUpToIt()
    {
        Overlay overlay = Messy(out _);

        overlay.SetCells(0, 4, [["E"]]);

        Assert.Equal(new[] { "1", "ann", "Paris", "", "E" }, overlay.Fields(0));
        Assert.Equal(CellState.Edited, overlay.Cell(0, 3));
        Assert.Equal(CellState.Edited, overlay.Cell(0, 4));
    }

    [Fact]
    public void ABlockPastTheEndAppendsInsertedRowsOfTheBaseWidth()
    {
        Overlay overlay = Messy(out _);

        overlay.SetCells(4, 0, [["x"], ["y"], ["z"]]);

        Assert.Equal(7, overlay.RowCount);
        Assert.Equal("x", overlay.Fields(4)[0]);
        Assert.False(overlay.IsInserted(4));
        Assert.True(overlay.IsInserted(5));
        // The widest base row has 5 fields (3 shown and 2 hidden).
        Assert.Equal(new[] { "y", "", "", "", "" }, overlay.Fields(5));
        Assert.Equal(new[] { "z", "", "", "", "" }, overlay.Fields(6));
        Assert.Equal(CellState.Edited, overlay.Cell(6, 0));
    }

    [Fact]
    public void ABlockOfCellsSetsEachRowAndColumn()
    {
        Overlay overlay = Messy(out _);

        overlay.SetCells(0, 0, [["a", "b"], ["c"]]);

        Assert.Equal(new[] { "a", "b", "Paris" }, overlay.Fields(0));
        Assert.Equal(new[] { "c", "bob", "Lyon," }, overlay.Fields(1));
    }

    [Fact]
    public void AValueEqualToTheCurrentOneIsNotAnEdit()
    {
        Overlay overlay = Messy(out _);
        long version = overlay.Version;

        overlay.SetCells(0, 0, [["1", "ann"]]);
        overlay.SetCells(1, 2, [["Lyon,"]]);

        Assert.Equal(version, overlay.Version);
        Assert.False(overlay.IsDirty);
    }

    [Fact]
    public void InsertRowsAtTheStartMiddleAndEnd()
    {
        Overlay overlay = Simple(4, out _);

        overlay.InsertRows(0, 1);
        Assert.Equal(new[] { "", "r0", "r1", "r2", "r3" }, Col0(overlay));

        overlay.InsertRows(3, 2);
        Assert.Equal(new[] { "", "r0", "r1", "", "", "r2", "r3" }, Col0(overlay));

        overlay.InsertRows(overlay.RowCount, 1);
        Assert.Equal(new[] { "", "r0", "r1", "", "", "r2", "r3", "" }, Col0(overlay));
        Assert.Equal(new[] { "", "" }, overlay.Fields(0));
        Assert.True(overlay.IsInserted(7));
    }

    [Fact]
    public void DeleteRowsAtTheStartMiddleEndAndAcrossInsertedRows()
    {
        Overlay overlay = Simple(4, out _);
        overlay.DeleteRows(0, 1);
        Assert.Equal(new[] { "r1", "r2", "r3" }, Col0(overlay));

        overlay = Simple(4, out _);
        overlay.DeleteRows(1, 2);
        Assert.Equal(new[] { "r0", "r3" }, Col0(overlay));

        overlay = Simple(4, out _);
        overlay.DeleteRows(2, 2);
        Assert.Equal(new[] { "r0", "r1" }, Col0(overlay));

        overlay = Simple(4, out _);
        overlay.InsertRows(2, 1);
        Assert.Equal(new[] { "r0", "r1", "", "r2", "r3" }, Col0(overlay));
        overlay.DeleteRows(1, 3);
        Assert.Equal(new[] { "r0", "r3" }, Col0(overlay));
    }

    [Fact]
    public void MoveRowsUpAndDownAndAcrossInsertedRows()
    {
        Overlay overlay = Simple(4, out _);
        overlay.MoveRows(0, 1, 3);
        Assert.Equal(new[] { "r1", "r2", "r3", "r0" }, Col0(overlay));

        overlay = Simple(4, out _);
        overlay.MoveRows(3, 1, 0);
        Assert.Equal(new[] { "r3", "r0", "r1", "r2" }, Col0(overlay));

        overlay = Simple(4, out _);
        overlay.MoveRows(1, 2, 2);
        Assert.Equal(new[] { "r0", "r3", "r1", "r2" }, Col0(overlay));

        overlay = Simple(4, out _);
        overlay.MoveRows(1, 2, 0);
        Assert.Equal(new[] { "r1", "r2", "r0", "r3" }, Col0(overlay));

        overlay = Simple(4, out _);
        overlay.InsertRows(2, 1);
        overlay.MoveRows(2, 2, 0);
        Assert.Equal(new[] { "", "r2", "r0", "r1", "r3" }, Col0(overlay));
    }

    [Fact]
    public void MovingABlockToWhereItIsChangesNothing()
    {
        Overlay overlay = Simple(4, out _);
        long version = overlay.Version;

        overlay.MoveRows(1, 2, 1);

        Assert.Equal(version, overlay.Version);
        Assert.False(overlay.CanUndo);
    }

    [Fact]
    public void EditsFollowTheirRowThroughAMove()
    {
        Overlay overlay = Simple(4, out _);
        overlay.SetCells(1, 1, [["E"]]);

        overlay.MoveRows(1, 1, 3);

        Assert.Equal(new[] { "r1", "E" }, overlay.Fields(3));
        Assert.Equal(new BaseRowRef(1), overlay.Resolve(3));
    }

    [Fact]
    public void DuplicateRowsCopyTheBlockRightAfterIt()
    {
        Overlay overlay = Simple(4, out _);

        overlay.DuplicateRows(1, 2);

        Assert.Equal(new[] { "r0", "r1", "r2", "r1", "r2", "r3" }, Col0(overlay));
        Assert.False(overlay.IsInserted(1));
        Assert.True(overlay.IsInserted(3));
        Assert.True(overlay.IsInserted(4));
        Assert.Equal(new[] { "r1", "v1" }, overlay.Fields(3));

        overlay.DuplicateRows(overlay.RowCount - 1, 1);
        Assert.Equal(new[] { "r0", "r1", "r2", "r1", "r2", "r3", "r3" }, Col0(overlay));
    }

    [Fact]
    public void HeaderCellsAreEditedAndTheHeaderIsRefusedWhenThereIsNone()
    {
        Overlay overlay = Messy(out _);

        overlay.SetHeaderCells(1, ["NAME"]);

        Assert.Equal(new[] { "id", "NAME", "city" }, overlay.HeaderFields);
        Assert.Equal(new string?[] { null, "NAME" }, overlay.HeaderEdit);
        Assert.True(overlay.IsDirty);

        overlay.SetHeaderCells(5, ["x"]);
        Assert.Equal(6, overlay.HeaderFields.Count);
        Assert.Equal("x", overlay.HeaderFields[5]);

        var noHeader = new Overlay(new FakeBaseRows("1,2\n3,4\n", new CsvFormat(CsvEncoding.Utf8, ','), hasHeader: false));
        long version = noHeader.Version;
        var exception = Assert.Throws<CsvEditException>(() => noHeader.SetHeaderCells(0, ["x"]));
        Assert.Equal("The file has no header row.", exception.Message);
        Assert.Equal(version, noHeader.Version);
        Assert.Empty(noHeader.HeaderFields);
    }

    [Fact]
    public void SkippedTextIsReplacedAndNullRestoresTheOriginal()
    {
        Overlay overlay = Messy(out _);
        Assert.Null(overlay.SkippedText);

        overlay.SetSkippedText("# changed");
        Assert.Equal("# changed", overlay.SkippedText);
        Assert.True(overlay.IsDirty);

        overlay.SetSkippedText(null);
        Assert.Null(overlay.SkippedText);
        Assert.False(overlay.IsDirty);
    }

    [Fact]
    public void TheOpenPieceGrowsWithTheBaseBeforeAndAfterSplitsAndInsertionsAtTheEndStayAtTheEnd()
    {
        string csv = "k,v\n" + string.Concat(Enumerable.Range(0, 8).Select(i => $"r{i},v{i}\n"));
        var baseRows = new FakeBaseRows(csv, new CsvFormat(CsvEncoding.Utf8, ',')) { RowCount = 3 };
        var overlay = new Overlay(baseRows);
        Assert.Equal(3, overlay.RowCount);

        overlay.InsertRows(3, 1);
        Assert.Equal(new[] { "r0", "r1", "r2", "" }, Col0(overlay));

        baseRows.RowCount = 6;
        Assert.Equal(new[] { "r0", "r1", "r2", "r3", "r4", "r5", "" }, Col0(overlay));

        // Split the open piece in the middle, then grow the base again.
        overlay.InsertRows(1, 1);
        Assert.Equal(new[] { "r0", "", "r1", "r2", "r3", "r4", "r5", "" }, Col0(overlay));

        baseRows.RowCount = 8;
        Assert.Equal(new[] { "r0", "", "r1", "r2", "r3", "r4", "r5", "r6", "r7", "" }, Col0(overlay));
        Assert.True(overlay.IsInserted(9));

        IReadOnlyList<Piece> pieces = overlay.Pieces;
        Assert.Equal(4, pieces.Count);
        Assert.Equal(new BasePiece(0, 1, false), pieces[0]);
        Assert.IsType<InsertedPiece>(pieces[1]);
        Assert.Equal(new BasePiece(1, 7, true), pieces[2]);
        Assert.IsType<InsertedPiece>(pieces[3]);
    }

    [Fact]
    public void DeletingTheWholeOpenPieceLeavesAnEmptyOpenPieceThatReceivesLaterRows()
    {
        string csv = "k,v\n" + string.Concat(Enumerable.Range(0, 5).Select(i => $"r{i},v{i}\n"));
        var baseRows = new FakeBaseRows(csv, new CsvFormat(CsvEncoding.Utf8, ',')) { RowCount = 3 };
        var overlay = new Overlay(baseRows);

        overlay.DeleteRows(0, 3);
        Assert.Equal(0, overlay.RowCount);
        Assert.True(overlay.IsDirty);

        baseRows.RowCount = 5;
        Assert.Equal(new[] { "r3", "r4" }, Col0(overlay));
    }

    [Fact]
    public void AnInsertionAtTheEndStaysAfterTheRowsThatArriveLater()
    {
        string csv = "k,v\n" + string.Concat(Enumerable.Range(0, 5).Select(i => $"r{i},v{i}\n"));
        var baseRows = new FakeBaseRows(csv, new CsvFormat(CsvEncoding.Utf8, ','));
        var overlay = new Overlay(baseRows);
        baseRows.RowCount = 2;

        overlay.InsertRows(2, 1);
        baseRows.RowCount = 4;

        Assert.Equal(new[] { "r0", "r1", "r2", "r3", "" }, Col0(overlay));
    }

    [Fact]
    public void SetCellValuesSetsSeveralCellsInOneUndoStep()
    {
        Overlay overlay = Simple(3, out _);

        overlay.SetCellValues([new CellWrite(0, 1, "A"), new CellWrite(2, 0, "C"), new CellWrite(2, 1, "D")]);

        Assert.Equal(new[] { "r0", "A" }, overlay.Fields(0));
        Assert.Equal(new[] { "C", "D" }, overlay.Fields(2));
        Assert.Equal(1, overlay.UndoSteps);
        Assert.Equal(CellState.None, overlay.Cell(1, 1));
        Assert.Equal(CellState.Edited, overlay.Cell(0, 1));
    }

    [Fact]
    public void SetCellValuesWithValuesEqualToTheCurrentOnesChangesNothing()
    {
        Overlay overlay = Simple(2, out _);
        long version = overlay.Version;

        overlay.SetCellValues([new CellWrite(0, 0, "r0"), new CellWrite(1, 1, "v1")]);

        Assert.Equal(version, overlay.Version);
        Assert.False(overlay.CanUndo);
        Assert.False(overlay.IsDirty);
    }

    [Fact]
    public void SetCellValuesSettingABaseFieldBackToItsOriginalRemovesItsEdit()
    {
        Overlay overlay = Simple(2, out _);
        overlay.SetCellValues([new CellWrite(1, 1, "X")]);
        Assert.NotNull(overlay.EditOf(1));

        overlay.SetCellValues([new CellWrite(1, 1, "v1")]);

        Assert.Null(overlay.EditOf(1));
        Assert.False(overlay.IsDirty);
        Assert.Equal(2, overlay.UndoSteps);
    }

    [Fact]
    public void SetCellValuesRefusesATruncatedChangeAndChangesNothingEvenForTheValidWrites()
    {
        Overlay overlay = Messy(out _);
        long version = overlay.Version;
        var before = Rows(overlay);

        // Row 1's column 2 is the truncated "Lyon, FR"; the write to row 0 is valid but is refused with the whole call.
        var exception = Assert.Throws<CsvEditException>(() => overlay.SetCellValues([new CellWrite(0, 1, "ANN"), new CellWrite(1, 2, "X")]));

        Assert.Equal(TruncatedMessage, exception.Message);
        Assert.Equal(version, overlay.Version);
        Assert.Equal(before, Rows(overlay));
        Assert.False(overlay.CanUndo);
    }

    [Fact]
    public void SetCellValuesRefusesAMissingCellAndChangesNothing()
    {
        Overlay overlay = Simple(2, out _);
        long version = overlay.Version;

        // Each row has two fields: column 2 does not exist, so it is not appended.
        Assert.Throws<ArgumentOutOfRangeException>(() => overlay.SetCellValues([new CellWrite(0, 1, "A"), new CellWrite(0, 2, "B")]));
        Assert.Equal(version, overlay.Version);
        Assert.Equal(new[] { "r0", "v0" }, overlay.Fields(0));
        Assert.False(overlay.CanUndo);
    }

    [Fact]
    public void SetCellValuesRefusesARowPastTheEndAndANegativeColumn()
    {
        Overlay overlay = Simple(2, out _);
        long version = overlay.Version;

        Assert.Throws<ArgumentOutOfRangeException>(() => overlay.SetCellValues([new CellWrite(2, 0, "x")]));
        Assert.Throws<ArgumentOutOfRangeException>(() => overlay.SetCellValues([new CellWrite(0, -1, "x")]));
        Assert.Throws<ArgumentOutOfRangeException>(() => overlay.SetCellValues([new CellWrite(-1, 0, "x")]));
        Assert.Equal(version, overlay.Version);
    }

    [Fact]
    public void SetCellValuesEditsInsertedRowsAndWritesNoStepWhenEmpty()
    {
        Overlay overlay = Simple(2, out _);
        overlay.InsertRows(1, 1);

        overlay.SetCellValues([new CellWrite(1, 0, "new"), new CellWrite(1, 1, "")]);
        Assert.Equal(new[] { "new", "" }, overlay.Fields(1));
        Assert.True(overlay.IsInserted(1));

        long version = overlay.Version;
        overlay.SetCellValues([]);
        Assert.Equal(version, overlay.Version);
    }

    [Fact]
    public void SetCellValuesOnAMalformedRowMakesItWellFormed()
    {
        Overlay overlay = Messy(out _);

        overlay.SetCellValues([new CellWrite(4, 0, "9")]);

        Assert.False(overlay.IsMalformed(4));
        Assert.Equal("9", overlay.Fields(4)[0]);
    }
}
