namespace Dbx.Core.Activity;

/// <summary>
/// How much of the server's sessions the login may see. A load reports it, so the view can say what is missing.
/// </summary>
public enum ActivityVisibility
{
    /// <summary>The login sees every session and every query text.</summary>
    Full,

    /// <summary>
    /// SQL Server without <c>VIEW SERVER STATE</c>: the server shows the login only the session that asks, which is the monitoring
    /// connection and is left out, so the load lists no session; other sessions of the same login are not shown either.
    /// </summary>
    OwnSessionsOnly,

    /// <summary>
    /// The login sees every session but not the query text of the others (PostgreSQL without superuser or <c>pg_read_all_stats</c>).
    /// </summary>
    OthersQueriesHidden,
}
