using Shared.Core;
using Shared.Tui.Grid;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests.Grid;

/// <summary>
/// The query set in code (<see cref="GridSearchController.SetQuery"/>) and the query the search uses now
/// (<see cref="GridSearchController.CurrentQuery"/>): a set query is what F3 finds with the bar closed, it is compiled at once with the bar open,
/// it is remembered as a term, and the current query is the bar's while the bar shows a text. The grid is one column with the matches in rows 1 and 3.
/// </summary>
public sealed class GridSearchQueryTests
{
    // Four rows of one column: the matches of "match" are the rows 1 and 3.
    private static readonly string[][] Rows = [["x"], ["match"], ["x"], ["match"]];

    [Fact]
    public void SetQuery_while_the_bar_is_closed_makes_Find_look_for_the_new_query()
    {
        var fixture = new Fixture();

        fixture.Controller.SetQuery(new SearchQuery("match", false, false, false));
        fixture.Controller.Find(next: true);

        Assert.True(fixture.Controller.IsOpen);
        Assert.Equal(1, fixture.Model.Position.Row);
    }

    [Fact]
    public void A_move_to_a_match_asks_for_its_row_to_be_centred_at_the_next_scroll_once()
    {
        var fixture = new Fixture();

        fixture.Controller.SetQuery(new SearchQuery("match", false, false, false));
        fixture.Controller.Find(next: true);

        Assert.True(fixture.Model.Position.TakeCentredRowRequest());
        Assert.False(fixture.Model.Position.TakeCentredRowRequest());
    }

    [Fact]
    public void SetQuery_while_the_bar_is_open_recompiles_the_pattern_and_the_highlights_at_once()
    {
        var fixture = new Fixture();
        fixture.Controller.Open(focusBar: false);
        fixture.Controller.SetQuery(new SearchQuery("x", false, false, false));

        Assert.NotNull(fixture.Controller.Pattern);
        Assert.True(fixture.Controller.Pattern!.Count("x") > 0);

        fixture.Controller.SetQuery(new SearchQuery("match", false, false, false));

        Assert.Equal(0, fixture.Controller.Pattern!.Count("x"));
        Assert.True(fixture.Controller.Pattern.Count("match") > 0);
        Assert.NotNull(fixture.Host.Highlights);
        Assert.True(fixture.Host.Highlights!(1, 0));
        Assert.False(fixture.Host.Highlights(0, 0));
    }

    [Fact]
    public void SetQuery_is_remembered_as_a_term_of_the_bar_history()
    {
        var fixture = new Fixture();

        fixture.Controller.SetQuery(new SearchQuery("match", false, false, false));

        Assert.Equal(1, fixture.Controller.Bar.History.Count);
        Assert.Equal("match", fixture.Controller.Bar.History.Older(string.Empty));
    }

    [Fact]
    public void SetQuery_cancels_a_running_search_without_a_message()
    {
        var fixture = new Fixture();
        var started = new TaskCompletionSource<(GridCell? Cell, bool Wrapped)>();
        CancellationToken seen = default;
        fixture.Controller.FindAsync = (_, _, _, _, token) =>
        {
            seen = token;
            token.Register(() => started.TrySetCanceled(token));
            return started.Task;
        };
        fixture.Controller.Open(focusBar: false);
        fixture.Controller.SetQuery(new SearchQuery("match", false, false, false));
        fixture.Controller.Find(next: true);
        Assert.True(fixture.Controller.IsSearching);

        fixture.Controller.SetQuery(new SearchQuery("x", false, false, false));

        Assert.True(seen.IsCancellationRequested);
        Assert.False(fixture.Controller.IsSearching);
        // Only the message of the search that started (Searching…); the cancel says nothing, as a change of the bar does not.
        Assert.Equal([GridSearchController.Searching], fixture.Host.Messages);
    }

    [Fact]
    public void CurrentQuery_is_the_last_query_when_the_bar_is_closed_and_the_bars_query_when_it_is_open()
    {
        var fixture = new Fixture();
        fixture.Controller.SetQuery(new SearchQuery("match", true, false, false));

        Assert.Equal(new SearchQuery("match", true, false, false), fixture.Controller.CurrentQuery);

        fixture.Controller.Open(focusBar: false);
        fixture.Controller.Bar.SetQuery(new SearchQuery("x", false, true, false));

        Assert.Equal(new SearchQuery("x", false, true, false), fixture.Controller.CurrentQuery);
    }

    [Fact]
    public void CurrentQuery_keeps_the_last_query_when_the_bar_text_is_cleared()
    {
        var fixture = new Fixture();
        fixture.Controller.SetQuery(new SearchQuery("match", false, false, false));
        fixture.Controller.Open(focusBar: false);

        fixture.Controller.Bar.SubViews.OfType<TextField>().Single().Text = string.Empty;

        Assert.Equal("match", fixture.Controller.CurrentQuery.Text);
    }

    [Fact]
    public void CurrentQuery_is_empty_when_no_query_was_ever_used()
    {
        var fixture = new Fixture();

        Assert.Equal(string.Empty, fixture.Controller.CurrentQuery.Text);
    }

    // The controller over a fake host and a grid of Rows; the search runs synchronously unless a test sets FindAsync.
    private sealed class Fixture
    {
        public Fixture()
        {
            Model = new FakeGridModel(new FakeGridData(["a"], Rows, [], []));
            Host = new RecordingHost { Model = Model };
            Controller = new GridSearchController(Host);
        }

        public FakeGridModel Model { get; }

        public RecordingHost Host { get; }

        public GridSearchController Controller { get; }
    }

    // The host of the tests: it records the messages and the highlight function the controller sets.
    private sealed class RecordingHost : IGridSearchHost
    {
        public List<string> Messages { get; } = [];

        public Func<int, int, bool>? Highlights { get; private set; }

        public long Version { get; set; }

        public IGridModel? Model { get; set; }

        public IGridModel? ShownModel => Model;

        long IGridSearchHost.ModelVersion => Version;

        public void ShowSearchBar(bool open)
        {
        }

        public void FocusGrid()
        {
        }

        public void ShowMessage(string text) => Messages.Add(text);

        public void SetHighlights(Func<int, int, bool>? match) => Highlights = match;

        public void RedrawGrid()
        {
        }
    }
}
