using Shared.Tui.Grid;

namespace Shared.Tui.Tests.Grid;

/// <summary>
/// The search of a grid's cells over plain data: a dim cell never matches, the scope by columns with the wrap at either end, and a cancelled
/// search throws. The expected cells are worked out by hand from the rules, not taken from the code.
/// </summary>
public sealed class GridSearchTests
{
    [Fact]
    public void A_dim_cell_never_matches_even_when_the_predicate_accepts_everything()
    {
        var data = new FakeGridData(["a", "b"], [["x", "y"]], [(0, 1)], []);

        Assert.False(GridSearch.IsMatch(data, 0, 1, _ => true));
        Assert.True(GridSearch.IsMatch(data, 0, 0, _ => true));
    }

    [Fact]
    public void Find_honours_the_column_scope_and_wraps_to_the_first_match_and_says_so()
    {
        // The match at (1, 1) lies in column 1, which is not searched: the searched columns are 0 and 2.
        var data = new FakeGridData(
            ["a", "b", "c"],
            [["match", "x", "match"], ["x", "match", "x"], ["match", "x", "x"]],
            [],
            []);
        IReadOnlyList<int> columns = [0, 2];
        bool Matches(string text) => text == "match";

        GridCell? afterFirst = GridSearch.Find(data, columns, Matches, new GridCell(0, 0), next: true, out bool wrappedFirst);
        GridCell? afterSecond = GridSearch.Find(data, columns, Matches, new GridCell(0, 2), next: true, out bool wrappedSecond);
        GridCell? afterLast = GridSearch.Find(data, columns, Matches, new GridCell(2, 0), next: true, out bool wrappedLast);

        Assert.Equal(new GridCell(0, 2), afterFirst);
        Assert.False(wrappedFirst);
        Assert.Equal(new GridCell(2, 0), afterSecond);
        Assert.False(wrappedSecond);
        Assert.Equal(new GridCell(0, 0), afterLast);
        Assert.True(wrappedLast);
    }

    [Fact]
    public void A_cancelled_search_throws_operation_canceled()
    {
        var data = new FakeGridData(["a"], [["x"], ["a"]], [], []);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            GridSearch.Find(data, [0], text => text == "a", new GridCell(0, 0), next: true, out _, cancellation.Token));
    }
}
