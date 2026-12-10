namespace Dbx.Core.Activity;

/// <summary>
/// The filters of the activity view: one database, and the words of a search over the query text.
/// </summary>
public static class ActivityFilter
{
    /// <summary>
    /// The sessions in one database and matching a search. A null database keeps every database. The database is compared ignoring
    /// case. The search is split on white space, and every word must occur in the query text, ignoring case; an empty search matches
    /// every session, and a session with no query text matches only an empty search.
    /// </summary>
    /// <param name="sessions">The sessions to filter.</param>
    /// <param name="database">The database to keep, or null for all.</param>
    /// <param name="search">The words to find in the query text.</param>
    /// <returns>The sessions that pass, in their input order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sessions"/> or <paramref name="search"/> is null.</exception>
    public static IReadOnlyList<SessionActivity> Apply(IEnumerable<SessionActivity> sessions, string? database, string search)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(search);
        string[] words = search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return sessions
            .Where(session => database is null || string.Equals(session.Database, database, StringComparison.OrdinalIgnoreCase))
            .Where(session => words.All(word => session.Query?.Contains(word, StringComparison.OrdinalIgnoreCase) == true))
            .ToList();
    }

    /// <summary>The databases the sessions are in: the distinct non-null names, sorted ignoring case.</summary>
    /// <param name="sessions">The sessions to read.</param>
    /// <exception cref="ArgumentNullException"><paramref name="sessions"/> is null.</exception>
    public static IReadOnlyList<string> Databases(IEnumerable<SessionActivity> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        return sessions
            .Select(session => session.Database)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
