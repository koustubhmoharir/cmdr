using Csvedit.Core.Formulas;

namespace Csvedit.Core.Tests.Formulas;

/// <summary>Verifies column placement and conversions between view and file columns.</summary>
public sealed class ColumnMapTests
{
    /// <summary>Checks that an identity map keeps file columns in order, including when there are none.</summary>
    [Fact]
    public void IdentityKeepsFileOrder()
    {
        ColumnMap map = ColumnMap.Identity(2);

        Assert.Equal(2, map.Count);
        Assert.Equal(2, map.FileColumnCount);
        Assert.False(map.HasFormulas);
        Assert.Equal([ColumnId.File(0), ColumnId.File(1)], map.View);
        Assert.Equal(1, map.ViewOfFile(1));
        Assert.Equal(-1, map.ViewOfFile(2));
        Assert.Equal(-1, map.ViewOf(ColumnId.Formula(1)));
        Assert.Empty(ColumnMap.Identity(0).View);
    }

    /// <summary>Checks leading, middle and trailing formulas and order within a gap.</summary>
    [Fact]
    public void PlacesFormulasBetweenFileColumns()
    {
        var map = new ColumnMap(3, [(7, 1), (0, -1), (4, 2), (5, 1), (3, -1)]);

        Assert.True(map.HasFormulas);
        Assert.Equal(8, map.Count);
        Assert.Equal(
            [ColumnId.Formula(0), ColumnId.Formula(3), ColumnId.File(0), ColumnId.File(1),
                ColumnId.Formula(7), ColumnId.Formula(5), ColumnId.File(2), ColumnId.Formula(4)],
            map.View);
        Assert.Equal(ColumnId.Formula(7), map[4]);
        Assert.Equal(0, map.ViewOf(ColumnId.Formula(0)));
        Assert.Equal(2, map.ViewOfFile(0));
        Assert.Equal(6, map.ViewOfFile(2));
        Assert.Equal(2, map.FileColumn(6));
        Assert.Null(map.FileColumn(5));
        Assert.Equal([-1, -1, 0, 1, 1, 1, 2, 2], Enumerable.Range(0, 8).Select(map.GapOf));
        Assert.Equal([0, 2], map.FileColumns([7, 6, 0, 2, 4, 2]));
        Assert.Empty(map.FileColumns([0, 1, 7]));
    }

    /// <summary>Checks that gaps beyond the last file column join the last gap in input order.</summary>
    [Fact]
    public void ClampsGapsPastTheEnd()
    {
        var map = new ColumnMap(2, [(3, 4), (2, 1), (1, 2)]);
        Assert.Equal(
            [ColumnId.File(0), ColumnId.File(1), ColumnId.Formula(3), ColumnId.Formula(2), ColumnId.Formula(1)],
            map.View);
        Assert.Equal(1, map.GapOf(4));

        var emptyFile = new ColumnMap(0, [(1, 0), (2, -1)]);
        Assert.Equal([ColumnId.Formula(1), ColumnId.Formula(2)], emptyFile.View);
        Assert.Equal(-1, emptyFile.GapOf(0));
    }

    /// <summary>Checks that invalid gaps, negative file counts and repeated formula IDs are rejected.</summary>
    [Fact]
    public void RejectsInvalidPlacements()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ColumnMap.Identity(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ColumnMap(2, [(1, -2)]));
        Assert.Throws<ArgumentException>(() => new ColumnMap(2, [(1, -1), (1, 1)]));
    }

    /// <summary>Checks that neither the source placements nor the exposed view can mutate the map.</summary>
    [Fact]
    public void KeepsAnImmutableView()
    {
        (int FormulaId, int Gap)[] placements = [(2, -1)];
        var map = new ColumnMap(1, placements);

        placements[0] = (3, 0);
        Assert.Throws<NotSupportedException>(() => ((IList<ColumnId>)map.View)[0] = ColumnId.Formula(3));
        Assert.Equal(ColumnId.Formula(2), map[0]);
        Assert.Equal(-1, map.ViewOf(ColumnId.Formula(3)));
    }
}
