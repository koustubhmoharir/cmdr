using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using static Csvedit.Core.Tests.Document.SaveFixture;

namespace Csvedit.Core.Tests.Document;

/// <summary>Exact output of saves: untouched bytes, edits, moves, inserts, deletes, the header and the skipped lines.</summary>
public class SavePlanTests
{
    private const string Plain = "id,name,city\n1,ann,Paris\n2,bob,\"Lyon, FR\"\n3,carla,Rome\n4,dan,Oslo\n";

    private static SaveFixture Fixture(string text, CsvEncoding encoding = CsvEncoding.Utf8, string newline = "\n", int skip = 0,
        bool hasHeader = true) =>
        new(Bytes(text, encoding), LayoutOf(encoding, newline, skip, hasHeader));

    [Theory]
    [InlineData(CsvEncoding.Utf8, "id,name\r\n1,ann\r\n2,bob\r\n", "\r\n")]
    [InlineData(CsvEncoding.Utf8, "id,name\n1,ann\n2,bob", "\n")]
    [InlineData(CsvEncoding.Utf8Bom, "id,name\n1,\"a,\"\"b\"\"\"\n", "\n")]
    [InlineData(CsvEncoding.Utf16LE, "id,name\r\n1,ann\r\n", "\r\n")]
    [InlineData(CsvEncoding.Utf16BE, "id,name\n1, spaced \n", "\n")]
    [InlineData(CsvEncoding.Utf8, "id,name\rA,b\rC,d\r", "\r")]
    public void NoEditsWritesTheSourceBytes(CsvEncoding encoding, string text, string newline)
    {
        var fixture = Fixture(text, encoding, newline);

        Assert.Equal(fixture.Source, fixture.Save(fixture.NewOverlay()));
    }

    [Fact]
    public void OneEditedCellKeepsEveryOtherByteAndTheQuotingOfItsField()
    {
        var fixture = Fixture(Plain);
        var overlay = fixture.NewOverlay();

        overlay.SetCells(1, 2, [["Lyon"]]);

        // The changed field was quoted, so it stays quoted; the other rows are copied byte for byte.
        Assert.Equal("id,name,city\n1,ann,Paris\n2,bob,\"Lyon\"\n3,carla,Rome\n4,dan,Oslo\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void AnEditedCellKeepsThePaddingOfTheOtherFields()
    {
        var fixture = Fixture("id, name\n1, ann ,x\n2,bob,z\n");
        var overlay = fixture.NewOverlay();

        overlay.SetCells(0, 2, [["y"]]);

        Assert.Equal("id, name\n1, ann ,y\n2,bob,z\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void DeletingTheFirstRowWritesTheRest()
    {
        var fixture = Fixture(Plain);
        var overlay = fixture.NewOverlay();

        overlay.DeleteRows(0, 1);

        Assert.Equal("id,name,city\n2,bob,\"Lyon, FR\"\n3,carla,Rome\n4,dan,Oslo\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void DeletingTheMiddleRowsWritesTheRest()
    {
        var fixture = Fixture(Plain);
        var overlay = fixture.NewOverlay();

        overlay.DeleteRows(1, 2);

        Assert.Equal("id,name,city\n1,ann,Paris\n4,dan,Oslo\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void DeletingTheLastRowWritesTheRest()
    {
        var fixture = Fixture(Plain);
        var overlay = fixture.NewOverlay();

        overlay.DeleteRows(3, 1);

        Assert.Equal("id,name,city\n1,ann,Paris\n2,bob,\"Lyon, FR\"\n3,carla,Rome\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void DeletingEveryRowWritesTheHeaderOnly()
    {
        var fixture = Fixture(Plain);
        var overlay = fixture.NewOverlay();

        overlay.DeleteRows(0, 4);

        Assert.Equal("id,name,city\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void InsertingAtTheStartWritesTheNewRowFirst()
    {
        var fixture = Fixture(Plain);
        var overlay = fixture.NewOverlay();

        overlay.InsertRows(0, 1);
        overlay.SetCells(0, 0, [["0", "zero", "Z"]]);

        Assert.Equal("id,name,city\n0,zero,Z\n1,ann,Paris\n2,bob,\"Lyon, FR\"\n3,carla,Rome\n4,dan,Oslo\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void InsertingInTheMiddleWritesTheNewRowBetween()
    {
        var fixture = Fixture(Plain);
        var overlay = fixture.NewOverlay();

        overlay.InsertRows(1, 1);
        overlay.SetCells(1, 0, [["new", "n", "x"]]);

        Assert.Equal("id,name,city\n1,ann,Paris\nnew,n,x\n2,bob,\"Lyon, FR\"\n3,carla,Rome\n4,dan,Oslo\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void InsertingAtTheEndWritesTheNewRowLast()
    {
        var fixture = Fixture(Plain);
        var overlay = fixture.NewOverlay();

        overlay.InsertRows(4, 1);
        overlay.SetCells(4, 0, [["end", "e", "d"]]);

        Assert.Equal("id,name,city\n1,ann,Paris\n2,bob,\"Lyon, FR\"\n3,carla,Rome\n4,dan,Oslo\nend,e,d\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void MovingARowUpWritesItsOriginalBytes()
    {
        var fixture = Fixture(Plain);
        var overlay = fixture.NewOverlay();

        overlay.MoveRows(1, 1, 0);

        // bob's quoted field is copied as it was in the file.
        Assert.Equal("id,name,city\n2,bob,\"Lyon, FR\"\n1,ann,Paris\n3,carla,Rome\n4,dan,Oslo\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void MovingARowDownWritesItsOriginalBytes()
    {
        var fixture = Fixture(Plain);
        var overlay = fixture.NewOverlay();

        overlay.MoveRows(0, 1, 3);

        Assert.Equal("id,name,city\n2,bob,\"Lyon, FR\"\n3,carla,Rome\n4,dan,Oslo\n1,ann,Paris\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void DuplicatingARowWritesTheCopyAfterIt()
    {
        var fixture = Fixture(Plain);
        var overlay = fixture.NewOverlay();

        overlay.DuplicateRows(1, 1);

        Assert.Equal("id,name,city\n1,ann,Paris\n2,bob,\"Lyon, FR\"\n2,bob,\"Lyon, FR\"\n3,carla,Rome\n4,dan,Oslo\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void AnEditedHeaderIsWrittenWithTheRestUnchanged()
    {
        var fixture = Fixture(Plain);
        var overlay = fixture.NewOverlay();

        overlay.SetHeaderCells(1, ["NAME"]);

        Assert.Equal("id,NAME,city\n1,ann,Paris\n2,bob,\"Lyon, FR\"\n3,carla,Rome\n4,dan,Oslo\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void AReplacedSkippedLineIsWrittenAsItIsWithTheNewlineAdded()
    {
        var fixture = Fixture("# comment\nid,name\n1,ann\n", skip: 1);
        var overlay = fixture.NewOverlay();

        overlay.SetSkippedText("# new");

        Assert.Equal("# new\nid,name\n1,ann\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void AReplacedSkippedLineWithItsOwnNewlineIsWrittenOnce()
    {
        var fixture = Fixture("# comment\nid,name\n1,ann\n", skip: 1);
        var overlay = fixture.NewOverlay();

        overlay.SetSkippedText("# new\n");

        Assert.Equal("# new\nid,name\n1,ann\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void EmptySkippedTextRemovesTheSkippedLines()
    {
        var fixture = Fixture("# comment\nid,name\n1,ann\n", skip: 1);
        var overlay = fixture.NewOverlay();

        overlay.SetSkippedText("");

        Assert.Equal("id,name\n1,ann\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void EditingTheLastRowOfAFileWithoutAFinalNewlineKeepsItWithout()
    {
        var fixture = Fixture("id,name\n1,ann\n2,bob");
        var overlay = fixture.NewOverlay();

        overlay.SetCells(1, 1, [["BOB"]]);

        Assert.Equal("id,name\n1,ann\n2,BOB", fixture.SaveText(overlay));
    }

    [Fact]
    public void DeletingTheLastRowOfAFileWithoutAFinalNewlineKeepsTheNewlineOfThePrevious()
    {
        var fixture = Fixture("id,name\n1,ann\n2,bob");
        var overlay = fixture.NewOverlay();

        overlay.DeleteRows(1, 1);

        Assert.Equal("id,name\n1,ann\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void DeletingARowBeforeTheLastKeepsTheLastRowUnterminated()
    {
        var fixture = Fixture("id,name\n1,ann\n2,bob");
        var overlay = fixture.NewOverlay();

        overlay.DeleteRows(0, 1);

        Assert.Equal("id,name\n2,bob", fixture.SaveText(overlay));
    }

    [Fact]
    public void AppendingAfterAFileWithoutAFinalNewlineAddsTheNewlineBeforeTheRow()
    {
        var fixture = Fixture("id,name\n1,ann\n2,bob");
        var overlay = fixture.NewOverlay();

        overlay.InsertRows(2, 1);
        overlay.SetCells(2, 0, [["z", "y"]]);

        Assert.Equal("id,name\n1,ann\n2,bob\nz,y", fixture.SaveText(overlay));
    }

    [Fact]
    public void CrlfFileEditKeepsTheOtherLineEndings()
    {
        var fixture = Fixture("id,name\r\n1,ann\r\n2,bob\r\n", newline: "\r\n");
        var overlay = fixture.NewOverlay();

        overlay.SetCells(0, 1, [["ANN"]]);

        Assert.Equal("id,name\r\n1,ANN\r\n2,bob\r\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void MovedRowsKeepTheirOwnLineEndings()
    {
        var fixture = Fixture("id,name\r\n1,ann\n2,bob\r\n3,carla\n", newline: "\r\n");
        var overlay = fixture.NewOverlay();

        overlay.MoveRows(0, 1, 2);

        // ann is moved to the end with its own LF terminator; the rows that stay keep theirs.
        Assert.Equal("id,name\r\n2,bob\r\n3,carla\n1,ann\n", fixture.SaveText(overlay));
    }

    [Fact]
    public void AnOpenPieceOfUnknownCountIsCopiedToTheEndAndRowsAppendedAfterItFollow()
    {
        // The index has seen 2 of the 3 data rows; the save runs while it still scans (baseRowCount -1).
        var fixture = new SaveFixture(Bytes("id,name\n1,ann\n2,bob\n3,carla\n", CsvEncoding.Utf8), LayoutOf(), visibleRows: 2);
        var overlay = fixture.NewOverlay();

        overlay.InsertRows(2, 1);
        overlay.SetCells(2, 0, [["n", "m"]]);

        Assert.Equal("id,name\n1,ann\n2,bob\n3,carla\nn,m\n", fixture.SaveText(overlay, baseRowCount: -1));
    }

    [Fact]
    public void DeletingVisibleRowsWhileTheIndexScansWritesTheUnseenRowsAfterTheOpenPiece()
    {
        var fixture = new SaveFixture(Bytes("id,name\n1,ann\n2,bob\n3,carla\n", CsvEncoding.Utf8), LayoutOf(), visibleRows: 2);
        var overlay = fixture.NewOverlay();

        overlay.DeleteRows(0, 1);

        Assert.Equal("id,name\n2,bob\n3,carla\n", fixture.SaveText(overlay, baseRowCount: -1));
    }

    [Fact]
    public void ALargeMoveWritesTheRunOnceAndFetchesEachRowAFewTimes()
    {
        const int rows = 3000;
        string text = "k,v\n" + string.Concat(Enumerable.Range(0, rows).Select(i => $"r{i},v{i}\n"));
        var fixture = Fixture(text);
        var overlay = fixture.NewOverlay();
        overlay.MoveRows(0, 1500, 1500);
        var fetches = new int[rows];

        byte[] output = fixture.Save(overlay, baseRecord: i =>
        {
            fetches[i]++;
            return fixture.Rows[i];
        });

        string expected = "k,v\n" + string.Concat(Enumerable.Range(1500, rows - 1500).Select(i => $"r{i},v{i}\n"))
            + string.Concat(Enumerable.Range(0, 1500).Select(i => $"r{i},v{i}\n"));
        Assert.Equal(expected, Decode(output, CsvEncoding.Utf8));
        Assert.True(fetches.Max() <= 3, $"A row was fetched {fetches.Max()} times.");
    }
}
