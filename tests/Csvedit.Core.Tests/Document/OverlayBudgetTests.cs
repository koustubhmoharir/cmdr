using Csvedit.Core.Document;
using static Csvedit.Core.Tests.Document.OverlayTestSupport;

namespace Csvedit.Core.Tests.Document;

public class OverlayBudgetTests
{
    [Fact]
    public void TheBudgetIsThirtyTwoMegabytes()
    {
        Assert.Equal(32L * 1024 * 1024, Overlay.BudgetBytes);
    }

    [Fact]
    public void AnEmptyOverlayHasOnePieceAndEstimatesIt()
    {
        Overlay overlay = Simple(3, out _);

        Assert.Equal(48, overlay.EstimatedBytes);
        Assert.False(overlay.OverBudget);
    }

    [Fact]
    public void EstimateGrowsWithEditsAndInsertedRows()
    {
        Overlay overlay = Simple(3, out _);
        long initial = overlay.EstimatedBytes;

        overlay.SetCells(0, 1, [["hello"]]);
        long afterEdit = overlay.EstimatedBytes;
        Assert.True(afterEdit > initial);

        overlay.InsertRows(1, 10);
        long afterInsert = overlay.EstimatedBytes;
        Assert.True(afterInsert > afterEdit);
        Assert.False(overlay.OverBudget);
    }

    [Fact]
    public void OneHugeValueMakesTheOverlayOverBudgetAndIsNotRefused()
    {
        Overlay overlay = Simple(3, out _);
        string huge = new('x', 17_000_000);

        overlay.SetCells(0, 1, [[huge]]);

        Assert.True(overlay.EstimatedBytes > Overlay.BudgetBytes);
        Assert.True(overlay.OverBudget);
        Assert.Equal(huge, overlay.Fields(0)[1]);
    }

    [Fact]
    public void UndoKeepsTheValueInTheHistorySoTheEstimateStaysOverBudget()
    {
        Overlay overlay = Simple(3, out _);
        overlay.SetCells(0, 1, [[new string('x', 17_000_000)]]);

        Assert.True(overlay.Undo());

        Assert.Equal("v0", overlay.Fields(0)[1]);
        Assert.True(overlay.OverBudget);
    }
}
