using Shared.Tui.Grid;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests.Grid;

/// <summary>
/// The asynchronous search of the grid search controller: a finder's result moves the cursor and says what the synchronous search says; a result
/// whose host changed meanwhile is dropped; a cancel says so; a timeout says so. The finder is a fake whose task the test completes, so the
/// completion runs at a known point, and the host is a fake that records what the controller shows.
/// </summary>
public sealed class GridSearchAsyncTests
{
    // Four rows of one column: the matches are the rows 1 and 3.
    private static readonly string[][] Rows = [["x"], ["match"], ["x"], ["match"]];

    [Fact]
    public void A_finder_result_moves_the_cursor_to_the_match_and_clears_the_message()
    {
        var fixture = new Fixture();
        fixture.Search("match");

        fixture.Controller.Find(next: true);
        Assert.Equal([GridSearchController.Searching], fixture.Host.Messages);

        fixture.Finish((new GridCell(1, 0), false));

        Assert.Equal(1, fixture.Model.Position.Row);
        Assert.Equal(1, fixture.Host.Redraws);
        Assert.Equal([GridSearchController.Searching, string.Empty], fixture.Host.Messages);
    }

    [Fact]
    public void A_result_that_wrapped_says_so()
    {
        var fixture = new Fixture();
        fixture.Search("match");
        fixture.Controller.Find(next: true);

        fixture.Finish((new GridCell(1, 0), true));

        Assert.Equal(GridSearchController.Wrapped, fixture.Host.Messages[^1]);
    }

    [Fact]
    public void A_finder_with_no_match_says_no_matches_and_moves_nothing()
    {
        var fixture = new Fixture();
        fixture.Search("match");
        fixture.Controller.Find(next: true);

        fixture.Finish((null, false));

        Assert.Equal(GridSearchController.NoMatches, fixture.Host.Messages[^1]);
        Assert.Equal(0, fixture.Model.Position.Row);
    }

    [Fact]
    public void A_result_is_dropped_when_the_host_changed_while_the_search_ran()
    {
        var fixture = new Fixture();
        fixture.Search("match");
        fixture.Controller.Find(next: true);

        fixture.Host.Version++;
        fixture.Finish((new GridCell(1, 0), false));

        Assert.Equal(0, fixture.Model.Position.Row);
        Assert.Equal(0, fixture.Host.Redraws);
        Assert.Equal([GridSearchController.Searching], fixture.Host.Messages);
    }

    [Fact]
    public void A_result_is_dropped_when_another_grid_is_shown_meanwhile()
    {
        var fixture = new Fixture();
        fixture.Search("match");
        fixture.Controller.Find(next: true);

        fixture.Host.Model = new FakeGridModel(new FakeGridData(["a"], Rows, [], []));
        fixture.Finish((new GridCell(1, 0), false));

        Assert.Equal(0, fixture.Model.Position.Row);
    }

    [Fact]
    public void Cancel_says_cancelled_and_the_result_that_comes_later_is_dropped()
    {
        var fixture = new Fixture();
        fixture.Search("match");
        fixture.Controller.Find(next: true);

        fixture.Controller.CancelSearch();
        fixture.Finish((new GridCell(1, 0), false));

        Assert.Equal(GridSearchController.Cancelled, fixture.Host.Messages[^1]);
        Assert.Equal(0, fixture.Model.Position.Row);
        Assert.False(fixture.Controller.IsSearching);
    }

    [Fact]
    public void Cancel_with_no_search_running_shows_nothing()
    {
        var fixture = new Fixture();
        fixture.Search("match");

        fixture.Controller.CancelSearch();

        Assert.Empty(fixture.Host.Messages);
    }

    [Fact]
    public void A_timed_out_pattern_says_so()
    {
        var fixture = new Fixture();
        fixture.Search("match");
        fixture.Controller.Find(next: true);

        fixture.Finish(new TimeoutException());

        Assert.Equal(GridSearchController.TimedOut, fixture.Host.Messages[^1]);
        Assert.Equal(0, fixture.Model.Position.Row);
    }

    [Fact]
    public void A_new_search_supersedes_the_one_running_and_only_the_new_result_applies()
    {
        var fixture = new Fixture();
        fixture.Search("match");
        fixture.Controller.Find(next: true);
        fixture.Controller.Find(next: true);

        // The first search's finder ignores its cancelled token and completes anyway: its result is not the running one, so it is dropped.
        fixture.FinishAt(0, (new GridCell(1, 0), false));
        Assert.Equal(0, fixture.Model.Position.Row);
        Assert.True(fixture.Controller.IsSearching);

        fixture.FinishAt(1, (new GridCell(3, 0), false));
        Assert.Equal(3, fixture.Model.Position.Row);
    }

    [Fact]
    public void Completion_goes_through_invoke_when_the_host_gives_one()
    {
        var fixture = new Fixture();
        var queued = new List<Action>();
        fixture.Controller.Invoke = queued.Add;
        fixture.Search("match");
        fixture.Controller.Find(next: true);

        fixture.Finish((new GridCell(1, 0), false));

        Assert.Equal(0, fixture.Model.Position.Row);
        Assert.Single(queued);

        foreach (Action action in queued)
        {
            action();
        }

        Assert.Equal(1, fixture.Model.Position.Row);
    }

    [Fact]
    public void A_finder_that_throws_before_it_returns_says_so_without_moving()
    {
        var fixture = new Fixture();
        fixture.Controller.FindAsync = (_, _, _, _, _) => throw new InvalidOperationException("The search failed here.");
        fixture.Search("match");

        fixture.Controller.Find(next: true);

        Assert.Equal("The search failed here.", fixture.Host.Messages[^1]);
        Assert.Equal(0, fixture.Model.Position.Row);
    }

    // The controller over a fake host and a grid of Rows, with a finder that hands out the task the test completes.
    private sealed class Fixture
    {
        // The finder's tasks, in the order the searches started; each is completed by the test.
        private readonly List<TaskCompletionSource<(GridCell? Cell, bool Wrapped)>> _completions = [];

        public Fixture()
        {
            Model = new FakeGridModel(new FakeGridData(["a"], Rows, [], []));
            Host = new FakeHost { Model = Model };
            Controller = new GridSearchController(Host)
            {
                FindAsync = (_, _, _, _, _) =>
                {
                    var completion = new TaskCompletionSource<(GridCell? Cell, bool Wrapped)>();
                    _completions.Add(completion);
                    return completion.Task;
                },
            };
        }

        public FakeGridModel Model { get; }

        public FakeHost Host { get; }

        public GridSearchController Controller { get; }

        // Opens the bar and types the query into its field, which raises the controller's query change (SetQuery would not).
        public void Search(string text)
        {
            Controller.Open(focusBar: false);
            Controller.Bar.SubViews.OfType<TextField>().Single().Text = text;
        }

        // Completes the search started last with a result. The continuation runs before this returns: with no invoke, it runs where the task completes.
        public void Finish((GridCell? Cell, bool Wrapped) result) => FinishAt(_completions.Count - 1, result);

        // Completes the search started last with an exception.
        public void Finish(Exception error) => _completions[^1].SetException(error);

        // Completes the search at an index (the order it started in) with a result.
        public void FinishAt(int index, (GridCell? Cell, bool Wrapped) result) => _completions[index].SetResult(result);
    }

    // The host of the tests: it records the messages and the redraws, and holds the version and the model it shows.
    private sealed class FakeHost : IGridSearchHost
    {
        public List<string> Messages { get; } = [];

        public int Redraws { get; private set; }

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

        public void SetHighlights(Func<int, int, bool>? match)
        {
        }

        public void RedrawGrid() => Redraws++;
    }
}
