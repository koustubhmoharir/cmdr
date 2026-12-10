using Dbx.Core.Activity;

namespace Dbx.Core.Tests.Activity;

/// <summary>The database and search filters of the activity view, and the database list the filter offers.</summary>
public sealed class ActivityFilterTests
{
    private static readonly SessionActivity[] Sessions =
    [
        ActivitySamples.Session(1, ActivityState.Running, 1, "Sales", "SELECT * FROM orders WHERE total > 10"),
        ActivitySamples.Session(2, ActivityState.Idle, 2, "sales", null),
        ActivitySamples.Session(3, ActivityState.Idle, 3, "hr", "select name\nfrom Employees"),
        ActivitySamples.Session(4, ActivityState.Running, 4, null, "update orders set x = 1"),
    ];

    [Fact]
    public void A_null_database_keeps_every_database()
    {
        Assert.Equal([1, 2, 3, 4], Ids(ActivityFilter.Apply(Sessions, null, string.Empty)));
    }

    [Fact]
    public void A_database_is_matched_ignoring_case_and_a_session_with_no_database_never_matches()
    {
        Assert.Equal([1, 2], Ids(ActivityFilter.Apply(Sessions, "SALES", string.Empty)));
        Assert.Empty(ActivityFilter.Apply(Sessions, string.Empty, string.Empty));
    }

    [Fact]
    public void Every_search_word_must_occur_in_the_query_ignoring_case()
    {
        Assert.Equal([1], Ids(ActivityFilter.Apply(Sessions, null, "ORDERS total")));
        Assert.Equal([1, 4], Ids(ActivityFilter.Apply(Sessions, null, "orders")));
        Assert.Empty(ActivityFilter.Apply(Sessions, null, "orders employees"));
    }

    [Fact]
    public void Search_words_are_split_on_white_space_including_line_breaks()
    {
        Assert.Equal([3], Ids(ActivityFilter.Apply(Sessions, null, "  select\t\nemployees  ")));
    }

    [Fact]
    public void An_empty_or_blank_search_matches_every_session_including_one_with_no_query()
    {
        Assert.Equal([1, 2, 3, 4], Ids(ActivityFilter.Apply(Sessions, null, string.Empty)));
        Assert.Equal([1, 2, 3, 4], Ids(ActivityFilter.Apply(Sessions, null, "   ")));
    }

    [Fact]
    public void A_session_with_no_query_matches_only_the_empty_search()
    {
        Assert.Empty(ActivityFilter.Apply(Sessions, "sales", "x"));
        Assert.Equal([1, 2], Ids(ActivityFilter.Apply(Sessions, "sales", string.Empty)));
    }

    [Fact]
    public void Database_and_search_both_apply()
    {
        Assert.Equal([4], Ids(ActivityFilter.Apply(Sessions, null, "update")));
        Assert.Empty(ActivityFilter.Apply(Sessions, "sales", "update"));
    }

    [Fact]
    public void Databases_are_the_distinct_names_sorted_ignoring_case_without_nulls()
    {
        SessionActivity[] sessions =
        [
            ActivitySamples.Session(1, ActivityState.Idle, database: "sales"),
            ActivitySamples.Session(2, ActivityState.Idle, database: "Alpha"),
            ActivitySamples.Session(3, ActivityState.Idle, database: "SALES"),
            ActivitySamples.Session(4, ActivityState.Idle, database: null),
            ActivitySamples.Session(5, ActivityState.Idle, database: "beta"),
        ];

        IReadOnlyList<string> databases = ActivityFilter.Databases(sessions);

        Assert.Equal(["Alpha", "beta", "sales"], databases);
    }

    [Fact]
    public void Databases_of_no_sessions_is_empty()
    {
        Assert.Empty(ActivityFilter.Databases([]));
    }

    [Fact]
    public void Null_arguments_are_argument_errors()
    {
        Assert.Throws<ArgumentNullException>(() => ActivityFilter.Apply(null!, null, string.Empty));
        Assert.Throws<ArgumentNullException>(() => ActivityFilter.Apply(Sessions, null, null!));
        Assert.Throws<ArgumentNullException>(() => ActivityFilter.Databases(null!));
    }

    private static IReadOnlyList<int> Ids(IEnumerable<SessionActivity> sessions) => sessions.Select(session => session.SessionId).ToList();
}
