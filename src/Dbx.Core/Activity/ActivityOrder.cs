namespace Dbx.Core.Activity;

/// <summary>
/// The order of the sessions in the view: the running ones first, longest running first; then the sessions with a transaction open,
/// longest open first; then the other states; then the idle sessions, the most recently active first, so the idle ones sit at the bottom.
/// Ties are broken by session id. A session with no elapsed time goes last within its group.
/// </summary>
public static class ActivityOrder
{
    /// <summary>Sorts the sessions into the view's order. The input is not changed.</summary>
    /// <param name="sessions">The sessions to sort.</param>
    /// <returns>A new list in the view's order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sessions"/> is null.</exception>
    public static IReadOnlyList<SessionActivity> Sort(IEnumerable<SessionActivity> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        return sessions.OrderBy(session => GroupRank(session.State))
            .ThenBy(session => session, Comparer)
            .ToList();
    }

    private static int GroupRank(ActivityState state) => state switch
    {
        ActivityState.Running => 0,
        ActivityState.IdleInTransaction => 1,
        ActivityState.Other => 2,
        _ => 3,
    };

    private static readonly IComparer<SessionActivity> Comparer = Comparer<SessionActivity>.Create(Compare);

    // Within a group: running, transaction and other sessions by elapsed time descending; idle sessions ascending; then session id.
    private static int Compare(SessionActivity left, SessionActivity right)
    {
        int byElapsed = CompareElapsed(left.Elapsed, right.Elapsed, descending: left.State != ActivityState.Idle);
        return byElapsed != 0 ? byElapsed : left.SessionId.CompareTo(right.SessionId);
    }

    // A missing elapsed time sorts after every known one, whichever the direction.
    private static int CompareElapsed(TimeSpan? left, TimeSpan? right, bool descending)
    {
        if (left is null || right is null)
        {
            return left.HasValue == right.HasValue ? 0 : left.HasValue ? -1 : 1;
        }

        int order = left.Value.CompareTo(right.Value);
        return descending ? -order : order;
    }
}
