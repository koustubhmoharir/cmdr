using Dbx.Core.Execution;
using Dbx.Tui;
using Shared.Tui.Grid;

namespace Dbx.Tests;

/// <summary>
/// The search of a result set's cells without a view: the matching of values (NULL never matches, the full text is matched), the next and
/// previous match from a cursor, the scope by columns, and the wrap at either end.
/// </summary>
public sealed class GridSearchTests
{
    // The matches of "a" are (0, 1), (1, 1), (2, 1), (2, 2) and (3, 2): the NULLs at (1, 2) and (3, 1) never are.
    private static readonly object?[][] Rows =
    [
        [1, "alpha", "x"],
        [2, "bravo", null],
        [3, "charlie", "a"],
        [4, null, "delta"],
    ];

    // A NULL, a DBNull, an empty text, a text of more than 200 characters and the number 42, in one column.
    private static readonly object?[][] Values = [[null], [DBNull.Value], [""], [new string('x', 200) + "end"], [42]];

    private static readonly IGridData Cells = ResultGridData.Layout([Column("id", typeof(int)), Column("name", typeof(string)), Column("note", typeof(string))], Rows).Data;

    private static readonly IGridData ValueCells = ResultGridData.Layout([Column("value", typeof(object))], Values).Data;

    private static readonly IReadOnlyList<int> All = [0, 1, 2];

    // Matches the texts that contain the letter a.
    private static bool HasA(string text) => text.Contains('a', StringComparison.Ordinal);

    private static ResultColumn Column(string name, Type type) => new(name, "text", type);

    // The data of rows with the given number of columns, each of type object.
    private static IGridData DataOf(object?[][] rows, int columns) =>
        ResultGridData.Layout([.. Enumerable.Range(0, columns).Select(i => Column($"c{i}", typeof(object)))], rows).Data;

    [Fact]
    public void A_null_value_never_matches_even_when_the_predicate_accepts_everything()
    {
        Assert.False(GridSearch.IsMatch(ValueCells, 0, 0, _ => true));
        Assert.False(GridSearch.IsMatch(ValueCells, 1, 0, _ => true));
        Assert.True(GridSearch.IsMatch(ValueCells, 2, 0, _ => true));
    }

    [Fact]
    public void A_value_matches_by_its_full_text_not_the_text_the_grid_shows()
    {
        Assert.True(GridSearch.IsMatch(ValueCells, 3, 0, candidate => candidate.EndsWith("end", StringComparison.Ordinal)));
        Assert.True(GridSearch.IsMatch(ValueCells, 4, 0, candidate => candidate == "42"));
    }

    [Fact]
    public void The_next_match_after_the_cursor_is_found_and_the_cursor_cell_is_skipped()
    {
        GridCell? found = GridSearch.Find(Cells, All, HasA, new GridCell(0, 0), next: true, out bool wrapped);

        Assert.Equal(new GridCell(0, 1), found);
        Assert.False(wrapped);
    }

    [Fact]
    public void The_next_match_is_taken_in_row_order_so_the_rest_of_a_row_comes_before_the_next_row()
    {
        // From (2, 1), the rest of row 2 comes first: (2, 2) matches, before row 3's (3, 2).
        GridCell? found = GridSearch.Find(Cells, All, HasA, new GridCell(2, 1), next: true, out bool wrapped);

        Assert.Equal(new GridCell(2, 2), found);
        Assert.False(wrapped);
    }

    [Fact]
    public void The_previous_match_is_the_last_one_before_the_cursor()
    {
        // From (3, 2), the cursor cell is skipped, and (3, 1) is a NULL: the previous match is (2, 2).
        GridCell? found = GridSearch.Find(Cells, All, HasA, new GridCell(3, 2), next: false, out bool wrapped);

        Assert.Equal(new GridCell(2, 2), found);
        Assert.False(wrapped);
    }

    [Fact]
    public void Going_forward_past_the_last_match_wraps_to_the_first_and_says_so()
    {
        // (3, 2) is the last cell and a match: nothing follows it, so the search goes round to (0, 1).
        GridCell? found = GridSearch.Find(Cells, All, HasA, new GridCell(3, 2), next: true, out bool wrapped);

        Assert.Equal(new GridCell(0, 1), found);
        Assert.True(wrapped);
    }

    [Fact]
    public void Going_backward_past_the_first_match_wraps_to_the_last_and_says_so()
    {
        GridCell? found = GridSearch.Find(Cells, All, HasA, new GridCell(0, 1), next: false, out bool wrapped);

        Assert.Equal(new GridCell(3, 2), found);
        Assert.True(wrapped);
    }

    [Fact]
    public void A_cursor_on_the_last_cell_that_is_not_a_match_wraps_forward_to_the_only_match()
    {
        // Only "x" matches, at (0, 2): from the last cell (3, 2), the search goes round.
        GridCell? found = GridSearch.Find(Cells, All, text => text == "x", new GridCell(3, 2), next: true, out bool wrapped);

        Assert.Equal(new GridCell(0, 2), found);
        Assert.True(wrapped);
    }

    [Fact]
    public void When_the_cursor_cell_is_the_only_match_a_move_finds_it_again_by_wrapping()
    {
        var rows = new object?[][] { ["none"], ["a"], ["none"] };
        IGridData data = DataOf(rows, 1);
        IReadOnlyList<int> columns = [0];

        GridCell? forward = GridSearch.Find(data, columns, HasA, new GridCell(1, 0), next: true, out bool wrappedForward);
        GridCell? backward = GridSearch.Find(data, columns, HasA, new GridCell(1, 0), next: false, out bool wrappedBackward);

        Assert.Equal(new GridCell(1, 0), forward);
        Assert.True(wrappedForward);
        Assert.Equal(new GridCell(1, 0), backward);
        Assert.True(wrappedBackward);
    }

    [Fact]
    public void Only_the_searched_columns_are_visited()
    {
        // Column 2 has matches, but it is not searched, and column 0 has none: the search of column 1 finds "alpha" and a search of column 0 finds nothing.
        IReadOnlyList<int> nameOnly = [1];

        GridCell? found = GridSearch.Find(Cells, nameOnly, HasA, new GridCell(0, 0), next: true, out bool wrapped);
        GridCell? none = GridSearch.Find(Cells, [0], HasA, new GridCell(0, 0), next: true, out bool wrappedNone);

        Assert.Equal(new GridCell(0, 1), found);
        Assert.False(wrapped);
        Assert.Null(none);
        Assert.False(wrappedNone);
    }

    [Fact]
    public void A_cursor_in_an_unsearched_column_still_moves_by_position()
    {
        // The cursor is in column 2, which is not searched: row 0 has no searched cell after it, so the next match is in row 1.
        IReadOnlyList<int> nameOnly = [1];

        GridCell? found = GridSearch.Find(Cells, nameOnly, HasA, new GridCell(0, 2), next: true, out bool wrapped);

        Assert.Equal(new GridCell(1, 1), found);
        Assert.False(wrapped);
    }

    [Fact]
    public void NULL_cells_are_skipped_in_both_directions()
    {
        // Every non-NULL cell matches, so the NULLs at (0, 1) and (1, 0) are the ones skipped.
        var rows = new object?[][] { ["a", null], [null, "b"] };
        IGridData data = DataOf(rows, 2);
        IReadOnlyList<int> columns = [0, 1];

        GridCell? forward = GridSearch.Find(data, columns, _ => true, new GridCell(0, 0), next: true, out _);
        GridCell? backward = GridSearch.Find(data, columns, _ => true, new GridCell(1, 1), next: false, out _);

        Assert.Equal(new GridCell(1, 1), forward);
        Assert.Equal(new GridCell(0, 0), backward);
    }

    [Fact]
    public void No_match_gives_null_and_no_wrap()
    {
        GridCell? found = GridSearch.Find(Cells, All, text => text == "zzz", new GridCell(0, 0), next: true, out bool wrapped);

        Assert.Null(found);
        Assert.False(wrapped);
    }

    [Fact]
    public void An_empty_set_has_no_match()
    {
        GridCell? found = GridSearch.Find(DataOf([], 3), All, _ => true, new GridCell(0, 0), next: true, out bool wrapped);

        Assert.Null(found);
        Assert.False(wrapped);
    }

    [Fact]
    public void The_full_text_of_a_long_value_is_searched_and_found_in_its_cell()
    {
        var rows = new object?[][] { ["short"], [new string('x', 100) + "needle"] };
        IGridData data = DataOf(rows, 1);

        GridCell? found = GridSearch.Find(data, [0], text => text.Contains("needle", StringComparison.Ordinal), new GridCell(0, 0), next: true, out _);

        Assert.Equal(new GridCell(1, 0), found);
    }
}
