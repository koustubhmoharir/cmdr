namespace Dbx.Core.Activity;

/// <summary>
/// How much of the server's sessions the login may see. A load reports it, so the view can say what is missing.
/// </summary>
public enum ActivityVisibility
{
    /// <summary>The login sees every session and every query text.</summary>
    Full,

    /// <summary>
    /// The login sees only its own sessions (SQL Server without <c>VIEW SERVER STATE</c>). Other sessions are not in the load.
    /// </summary>
    OwnSessionsOnly,

    /// <summary>
    /// The login sees every session but not the query text of the others (PostgreSQL without superuser or <c>pg_read_all_stats</c>).
    /// </summary>
    OthersQueriesHidden,
}
