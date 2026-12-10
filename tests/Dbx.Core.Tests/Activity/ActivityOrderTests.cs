using Dbx.Core.Activity;

namespace Dbx.Core.Tests.Activity;

/// <summary>The view's order: running first, then transactions, other states, and idle sessions last.</summary>
public sealed class ActivityOrderTests
{
    [Fact]
    public void Running_sessions_come_first_longest_first_then_transactions_then_other_then_idle_most_recent_first()
    {
        SessionActivity[] sessions =
        [
            ActivitySamples.Session(1, ActivityState.Idle, 5),
            ActivitySamples.Session(2, ActivityState.Running, 10),
            ActivitySamples.Session(3, ActivityState.IdleInTransaction, 100),
            ActivitySamples.Session(4, ActivityState.Other, 7),
            ActivitySamples.Session(5, ActivityState.Idle, 1),
            ActivitySamples.Session(6, ActivityState.Running, 30),
            ActivitySamples.Session(7, ActivityState.IdleInTransaction, 2),
        ];

        IReadOnlyList<int> ids = ActivityOrder.Sort(sessions).Select(session => session.SessionId).ToList();

        Assert.Equal([6, 2, 3, 7, 4, 5, 1], ids);
    }

    [Fact]
    public void A_session_with_no_elapsed_time_goes_last_within_its_group()
    {
        SessionActivity[] sessions =
        [
            ActivitySamples.Session(1, ActivityState.Running, null),
            ActivitySamples.Session(2, ActivityState.Running, 3),
            ActivitySamples.Session(3, ActivityState.Idle, null),
            ActivitySamples.Session(4, ActivityState.Idle, 3),
        ];

        IReadOnlyList<int> ids = ActivityOrder.Sort(sessions).Select(session => session.SessionId).ToList();

        Assert.Equal([2, 1, 4, 3], ids);
    }

    [Fact]
    public void Equal_elapsed_times_are_ordered_by_session_id()
    {
        SessionActivity[] sessions =
        [
            ActivitySamples.Session(9, ActivityState.Running, 4),
            ActivitySamples.Session(3, ActivityState.Running, 4),
            ActivitySamples.Session(5, ActivityState.Idle, 4),
            ActivitySamples.Session(2, ActivityState.Idle, 4),
        ];

        IReadOnlyList<int> ids = ActivityOrder.Sort(sessions).Select(session => session.SessionId).ToList();

        Assert.Equal([3, 9, 2, 5], ids);
    }

    [Fact]
    public void Sort_does_not_change_its_input_and_returns_every_session_once()
    {
        var sessions = new List<SessionActivity>
        {
            ActivitySamples.Session(2, ActivityState.Idle, 1),
            ActivitySamples.Session(1, ActivityState.Running, 1),
        };

        IReadOnlyList<SessionActivity> sorted = ActivityOrder.Sort(sessions);

        Assert.Equal([2, 1], sessions.Select(session => session.SessionId));
        Assert.Equal([1, 2], sorted.Select(session => session.SessionId));
    }

    [Fact]
    public void An_empty_input_gives_an_empty_list()
    {
        Assert.Empty(ActivityOrder.Sort([]));
    }

    [Fact]
    public void A_null_input_is_an_argument_error()
    {
        Assert.Throws<ArgumentNullException>(() => ActivityOrder.Sort(null!));
    }
}
