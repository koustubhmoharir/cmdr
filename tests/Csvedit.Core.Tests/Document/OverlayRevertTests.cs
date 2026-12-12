using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using static Csvedit.Core.Tests.Document.OverlayTestSupport;

namespace Csvedit.Core.Tests.Document;

public class OverlayRevertTests
{
    [Fact]
    public void OriginalCellDistinguishesChangedEmptyAndUnchanged()
    {
        var overlay = new Overlay(new FakeBaseRows("h,h\na,\nb,c\n", new CsvFormat(CsvEncoding.Utf8, ',')));
        overlay.SetCells(0, 1, [["x"]]);
        overlay.SetCells(1, 1, [[""]]);
        Assert.True(overlay.TryGetOriginalCell(0, 1, out var empty));
        Assert.Equal("", empty);
        Assert.True(overlay.TryGetOriginalCell(1, 1, out var original));
        Assert.Equal("c", original);
        Assert.False(overlay.TryGetOriginalCell(0, 0, out _));
        overlay.RevertCell(0, 1);
        Assert.Equal("", overlay.Fields(0)[1]);
        Assert.False(overlay.TryGetOriginalCell(0, 1, out _));
        Assert.True(overlay.Undo());
        Assert.Equal("x", overlay.Fields(0)[1]);
        Assert.True(overlay.Redo());
        Assert.Equal("", overlay.Fields(0)[1]);
    }

    [Fact]
    public void MissingCellsTrimTrailingGapsAndKeepLaterValues()
    {
        var overlay = Simple(1, out _);
        overlay.SetCells(0, 4, [["later"]]);
        Assert.False(overlay.TryGetOriginalCell(0, 2, out _));
        overlay.RevertCell(0, 2);
        overlay.SetCells(0, 3, [["middle"]]);
        Assert.True(overlay.TryGetOriginalCell(0, 3, out var original));
        Assert.Null(original);
        overlay.RevertCell(0, 3);
        Assert.Equal(new[] { "r0", "v0", "", "", "later" }, overlay.Fields(0));
        overlay.RevertCell(0, 4);
        Assert.Equal(new[] { "r0", "v0" }, overlay.Fields(0));
        Assert.Null(overlay.EditOf(0));
    }

    [Fact]
    public void RevertingEarlierMissingFieldKeepsLaterEmptyField()
    {
        var overlay = Simple(1, out _);
        overlay.SetCells(0, 2, [["middle", "", ""]]);
        overlay.RevertCell(0, 2);
        Assert.Equal(new[] { "r0", "v0", "", "", "" }, overlay.Fields(0));
        Assert.False(overlay.CanRevertColumn(2));
        overlay.RevertCell(0, 4);
        Assert.Equal(new[] { "r0", "v0", "", "" }, overlay.Fields(0));
        overlay.RevertCell(0, 3);
        Assert.Equal(new[] { "r0", "v0" }, overlay.Fields(0));
    }

    [Fact]
    public void ColumnRevertUsesVisibleBaseRowsAndIsOneUndoStep()
    {
        var overlay = Simple(3, out _);
        overlay.SetCells(0, 1, [["a"], ["b"], ["c"]]);
        overlay.DeleteRows(1, 1);
        overlay.MoveRows(0, 1, 1);
        overlay.InsertRows(0, 1);
        Assert.True(overlay.CanRevertColumn(1));
        Assert.False(overlay.TryGetOriginalCell(0, 1, out _));
        overlay.RevertColumn(1);
        Assert.Equal("v2", overlay.Fields(1)[1]);
        Assert.Equal("v0", overlay.Fields(2)[1]);
        Assert.Equal("b", overlay.EditOf(1)![1]);
        Assert.False(overlay.CanRevertColumn(1));
        Assert.True(overlay.Undo());
        Assert.Equal("c", overlay.Fields(1)[1]);
        Assert.Equal("a", overlay.Fields(2)[1]);
        Assert.True(overlay.Redo());
        Assert.Equal("v2", overlay.Fields(1)[1]);
        long version = overlay.Version;
        overlay.RevertColumn(1);
        overlay.RevertCell(0, 1);
        Assert.Equal(version, overlay.Version);
    }
}
