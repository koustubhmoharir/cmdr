using Dbx.Core.Execution;
using Dbx.Tui;

namespace Dbx.Tests;

/// <summary>
/// The results of a query tab as a model: the tabs and the selection, the states of a run, and the status texts (exact strings). No view.
/// </summary>
public sealed class QueryResultsTests
{
    private static readonly ResultColumn Id = new("id", "int4", typeof(int));
    private static readonly ResultColumn Name = new("name", "text", typeof(string));

    [Fact]
    public void Definitions_follow_messages_as_results_arrive_and_survive_the_next_run()
    {
        var results = new QueryResults();
        results.ShowDefinitions();
        Assert.Equal(0, results.SelectedTab);
        Assert.False(results.HasRun);
        results.Start(TimeSpan.Zero);
        Assert.True(results.MessagesSelected);
        results.SelectNextTab();
        results.ResultSetStarted(0, [Id]);
        results.ResultSetStarted(1, [Name]);
        Assert.Equal(3, results.SelectedTab);
        Assert.True(results.DefinitionsSelected);
        results.SelectNextTab();
        Assert.Equal(0, results.SelectedTab);
        results.SelectPreviousTab();
        Assert.True(results.DefinitionsSelected);
        results.Start(TimeSpan.Zero);
        Assert.True(results.HasDefinitions);
        Assert.Equal(2, results.TabCount);
        Assert.True(results.MessagesSelected);
    }

    [Fact]
    public void Before_any_run_there_are_no_tabs_and_nothing_is_selected()
    {
        var results = new QueryResults();

        Assert.False(results.HasRun);
        Assert.Equal(0, results.TabCount);
        Assert.Equal(-1, results.SelectedTab);
        Assert.Equal(RunState.Idle, results.State);
    }

    [Fact]
    public void A_run_that_starts_has_Messages_as_its_only_tab_and_selects_it()
    {
        var results = new QueryResults();

        results.Start(TimeSpan.FromSeconds(1));

        Assert.Equal(1, results.Run);
        Assert.Equal(1, results.TabCount);
        Assert.Equal(0, results.MessagesTab);
        Assert.True(results.MessagesSelected);
        Assert.True(results.Running);
    }

    [Fact]
    public void The_first_result_set_of_a_run_selects_Result_1_and_a_later_one_keeps_the_selection()
    {
        var results = new QueryResults();
        results.Start(TimeSpan.Zero);

        results.ResultSetStarted(0, [Id]);
        Assert.Equal(0, results.SelectedTab);
        Assert.Equal(2, results.TabCount);

        results.SelectTab(results.MessagesTab);
        results.ResultSetStarted(1, [Id]);

        Assert.True(results.MessagesSelected);
        Assert.Equal(2, results.MessagesTab);
        Assert.Equal(3, results.TabCount);
    }

    [Fact]
    public void A_run_that_fails_before_any_result_set_keeps_Messages_selected()
    {
        var results = new QueryResults();
        results.Start(TimeSpan.Zero);
        results.Message(new ExecutionMessage(MessageKind.Error, "syntax error", 12));

        results.Finish(new ExecutionSummary(TimeSpan.FromMilliseconds(40), false, "syntax error", 12));

        Assert.Equal(RunState.Failed, results.State);
        Assert.True(results.MessagesSelected);
        Assert.Equal(0, results.SelectedTab);
    }

    [Fact]
    public void A_new_run_clears_the_previous_results_and_messages()
    {
        var results = new QueryResults();
        results.Start(TimeSpan.Zero);
        results.ResultSetStarted(0, [Id]);
        results.RowsAdded(0, [new object?[] { 1 }]);
        results.ResultSetEnded(0, 1, false);
        results.Message(new ExecutionMessage(MessageKind.Info, "hello", null));
        results.Finish(new ExecutionSummary(TimeSpan.Zero, false, null, null));

        results.Start(TimeSpan.FromSeconds(5));

        Assert.Equal(2, results.Run);
        Assert.Empty(results.ResultSets);
        Assert.Empty(results.Messages);
        Assert.Null(results.Summary);
        Assert.True(results.MessagesSelected);
    }

    [Fact]
    public void Rows_accumulate_in_batches_and_the_end_of_a_result_set_records_the_count_and_the_cap()
    {
        var results = new QueryResults(10);
        results.Start(TimeSpan.Zero);
        results.ResultSetStarted(0, [Id]);

        results.RowsAdded(0, [new object?[] { 1 }, new object?[] { 2 }]);
        results.RowsAdded(0, [new object?[] { 3 }]);
        results.ResultSetEnded(0, 12, true);

        ResultSetData set = results.ResultSets[0];
        Assert.Equal(3, set.Rows.Count);
        Assert.Equal(12, set.RowCount);
        Assert.True(set.Capped);
        Assert.Equal(10, results.RowCap);
    }

    [Fact]
    public void A_result_set_out_of_order_is_refused()
    {
        var results = new QueryResults();
        results.Start(TimeSpan.Zero);

        Assert.Throws<InvalidOperationException>(() => results.ResultSetStarted(1, [Id]));
    }

    [Fact]
    public void Finish_sets_the_state_from_the_summary()
    {
        var done = new QueryResults();
        done.Start(TimeSpan.Zero);
        done.Finish(new ExecutionSummary(TimeSpan.Zero, false, null, null));

        var cancelled = new QueryResults();
        cancelled.Start(TimeSpan.Zero);
        cancelled.Finish(new ExecutionSummary(TimeSpan.Zero, true, null, null));

        Assert.Equal(RunState.Done, done.State);
        Assert.Equal(RunState.Cancelled, cancelled.State);
        Assert.False(done.Running);
    }

    [Fact]
    public void Selecting_moves_within_the_tabs_and_wraps_both_ways()
    {
        var results = new QueryResults();
        results.Start(TimeSpan.Zero);
        results.ResultSetStarted(0, [Id]);
        results.ResultSetStarted(1, [Id]);

        // The first result set is selected when it starts.
        Assert.Equal(0, results.SelectedTab);

        results.SelectNextTab();
        Assert.Equal(1, results.SelectedTab);

        results.SelectNextTab();
        Assert.Equal(2, results.SelectedTab);
        Assert.True(results.MessagesSelected);

        results.SelectNextTab();
        Assert.Equal(0, results.SelectedTab);

        results.SelectPreviousTab();
        Assert.Equal(2, results.SelectedTab);
        Assert.True(results.MessagesSelected);
    }

    [Fact]
    public void Selecting_a_tab_that_does_not_exist_is_refused()
    {
        var results = new QueryResults();
        results.Start(TimeSpan.Zero);

        Assert.Throws<ArgumentOutOfRangeException>(() => results.SelectTab(1));
    }

    [Fact]
    public void Status_while_running_counts_whole_seconds_from_the_start()
    {
        var results = new QueryResults();
        results.Start(TimeSpan.FromSeconds(10));

        Assert.Equal("Running… 0 s", ResultsStatus.Text(results, results.SelectedTab, TimeSpan.FromSeconds(10)));
        Assert.Equal("Running… 3 s", ResultsStatus.Text(results, results.SelectedTab, TimeSpan.FromSeconds(13.4)));
    }

    [Fact]
    public void Status_of_a_result_set_with_one_row_and_the_run_time()
    {
        var results = new QueryResults();
        results.Start(TimeSpan.Zero);
        results.ResultSetStarted(0, [Id]);
        results.ResultSetEnded(0, 1, false);
        results.Finish(new ExecutionSummary(TimeSpan.FromMilliseconds(120), false, null, null));

        Assert.Equal("1 row · 0.12 s", ResultsStatus.Text(results, 0, TimeSpan.FromSeconds(99)));
    }

    [Fact]
    public void Status_of_a_result_set_groups_the_digits_by_three_with_a_space()
    {
        var results = new QueryResults();
        results.Start(TimeSpan.Zero);
        results.ResultSetStarted(0, [Id]);
        results.ResultSetEnded(0, 10_000, false);
        results.Finish(new ExecutionSummary(TimeSpan.FromMilliseconds(500), false, null, null));

        Assert.Equal("10 000 rows · 0.50 s", ResultsStatus.Text(results, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Status_of_a_capped_result_set_shows_the_cap_and_the_total()
    {
        var results = new QueryResults(10_000);
        results.Start(TimeSpan.Zero);
        results.ResultSetStarted(0, [Id]);
        results.ResultSetEnded(0, 12_345, true);
        results.Finish(new ExecutionSummary(TimeSpan.FromMilliseconds(500), false, null, null));

        Assert.Equal("first 10 000 of 12 345 rows · 0.50 s", ResultsStatus.Text(results, 0, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(false, null, "Done · 1.00 s")]
    [InlineData(true, null, "Cancelled · 1.00 s")]
    [InlineData(false, "boom", "Error · 1.00 s")]
    public void Status_of_Messages_is_the_outcome_of_the_run(bool cancelled, string? error, string expected)
    {
        var results = new QueryResults();
        results.Start(TimeSpan.Zero);
        results.Finish(new ExecutionSummary(TimeSpan.FromSeconds(1), cancelled, error, null));

        Assert.Equal(expected, ResultsStatus.Text(results, results.MessagesTab, TimeSpan.Zero));
    }

    [Fact]
    public void No_status_before_a_run()
    {
        Assert.Equal(string.Empty, ResultsStatus.Text(new QueryResults(), -1, TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData(0L, "0")]
    [InlineData(999L, "999")]
    [InlineData(1000L, "1 000")]
    [InlineData(12345L, "12 345")]
    [InlineData(1234567L, "1 234 567")]
    public void Counts_are_grouped_by_three_digits(long count, string expected) => Assert.Equal(expected, ResultsStatus.Group(count));

    [Theory]
    [InlineData("select 1", 0, "", "select 1", 1)]
    [InlineData("a\nb\nselect 2", 4, "select 2", "select 2", 3)]
    [InlineData("a\r\nb\r\nc", 6, "c", "c", 3)]
    [InlineData("a\rb", 2, "b", "b", 2)]
    public void A_run_takes_the_selection_or_the_whole_text_and_the_selections_line(string text, int start, string selected, string expectedText, int expectedLine)
    {
        (string runText, int firstLine) = RunInput.Of(text, start, selected);

        Assert.Equal(expectedText, runText);
        Assert.Equal(expectedLine, firstLine);
    }

    [Fact]
    public void A_result_set_starts_with_no_column_selected_and_its_search_covers_every_column()
    {
        var set = new ResultSetData([Id, Name]);

        Assert.Empty(set.SelectedColumns);
        Assert.False(set.AllColumnsSelected);
        Assert.Equal([0, 1], set.SearchColumns);
        Assert.True(set.InSearchScope(1));
    }

    [Fact]
    public void Toggling_a_column_selects_it_and_toggling_it_again_clears_it()
    {
        var set = new ResultSetData([Id, Name]);

        set.ToggleColumn(1);

        Assert.Equal([1], set.SelectedColumns.Order().ToList());
        Assert.Equal([1], set.SearchColumns);
        Assert.False(set.InSearchScope(0));
        Assert.True(set.InSearchScope(1));

        set.ToggleColumn(1);

        Assert.Empty(set.SelectedColumns);
        Assert.Equal([0, 1], set.SearchColumns);
    }

    [Fact]
    public void Toggling_all_columns_selects_every_column_unless_all_are_selected_and_then_clears_them()
    {
        var set = new ResultSetData([Id, Name]);
        set.ToggleColumn(0);

        set.ToggleAllColumns();

        Assert.True(set.AllColumnsSelected);
        Assert.Equal([0, 1], set.SearchColumns);

        set.ToggleAllColumns();

        Assert.Empty(set.SelectedColumns);
        Assert.False(set.AllColumnsSelected);
    }

    [Fact]
    public void A_column_that_does_not_exist_cannot_be_toggled()
    {
        var set = new ResultSetData([Id, Name]);

        Assert.Throws<ArgumentOutOfRangeException>(() => set.ToggleColumn(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => set.ToggleColumn(-1));
    }

    [Fact]
    public void A_result_set_with_no_columns_is_never_all_selected()
    {
        var set = new ResultSetData([]);

        set.ToggleAllColumns();

        Assert.False(set.AllColumnsSelected);
        Assert.Empty(set.SelectedColumns);
    }
}
