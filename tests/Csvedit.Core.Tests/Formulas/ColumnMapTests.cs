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

    [Fact]
    public void FormulaAreaFollowsFileColumnsInTheGivenOrder()
    {
        var map = new ColumnMap(3, [7, 0, 4]);
        Assert.True(map.HasFormulas);
        Assert.Equal([ColumnId.File(0), ColumnId.File(1), ColumnId.File(2),
            ColumnId.Formula(7), ColumnId.Formula(0), ColumnId.Formula(4)], map.View);
        Assert.Equal(4, map.ViewOf(ColumnId.Formula(0)));
        Assert.Equal(2, map.FileColumn(2));
        Assert.Null(map.FileColumn(3));
        Assert.Equal([0, 2], map.FileColumns([5, 0, 2, 4, 2]));
        Assert.Empty(map.FileColumns([3, 4, 5]));
        Assert.Equal([ColumnId.Formula(1), ColumnId.Formula(2)], new ColumnMap(0, [1, 2]).View);
    }

    [Fact]
    public void RejectsInvalidPlacements()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ColumnMap.Identity(-1));
        Assert.Throws<ArgumentException>(() => new ColumnMap(2, [1, 1]));
    }

    /// <summary>Checks that neither the source placements nor the exposed view can mutate the map.</summary>
    [Fact]
    public void KeepsAnImmutableView()
    {
        int[] placements = [2];
        var map = new ColumnMap(1, placements);

        placements[0] = 3;
        Assert.Throws<NotSupportedException>(() => ((IList<ColumnId>)map.View)[0] = ColumnId.Formula(3));
        Assert.Equal(ColumnId.Formula(2), map[1]);
        Assert.Equal(-1, map.ViewOf(ColumnId.Formula(3)));
    }
}
