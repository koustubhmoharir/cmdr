namespace Dbx.Core.Activity;

/// <summary>
/// One session of the database server, as the server reports it at the time of a load. The times are measured on the server's clock,
/// so a client whose clock is wrong still shows the right durations.
/// </summary>
/// <param name="SessionId">The server's id of the session: the backend process id in PostgreSQL, the session id (SPID) in SQL Server.</param>
/// <param name="Database">The database the session is in, or null when the server does not say.</param>
/// <param name="User">The login the session runs as, or null when the server does not say.</param>
/// <param name="Host">The client's host name, or its address when the name is not known; null when neither is.</param>
/// <param name="Program">The name the client gave itself, or null when it gave none.</param>
/// <param name="State">What the session is doing, classified for dbx.</param>
/// <param name="StateText">The provider's own word for the state, such as <c>active</c> or <c>idle in transaction</c>.</param>
/// <param name="Wait">What the session waits on, such as <c>Lock: transactionid</c>; null when it is not waiting.</param>
/// <param name="BlockedBy">The sessions that block this one; empty when it is not blocked.</param>
/// <param name="Elapsed">
/// How long the state has lasted on the server: a running query since it started, an open transaction since it started, an idle session
/// since its last request ended. Null when the server does not say.
/// </param>
/// <param name="Started">When the current query started, or for an idle session the last one; null when unknown.</param>
/// <param name="Connected">When the session connected, that is logged in on the server; null when unknown.</param>
/// <param name="Query">
/// The full text of the current statement, or for an idle session the last statement. Null when the text is unknown or hidden.
/// </param>
/// <param name="QueryHidden">True when the server has the text but hid it because the login may not see it.</param>
public sealed record SessionActivity(
    int SessionId,
    string? Database,
    string? User,
    string? Host,
    string? Program,
    ActivityState State,
    string StateText,
    string? Wait,
    IReadOnlyList<int> BlockedBy,
    TimeSpan? Elapsed,
    DateTimeOffset? Started,
    DateTimeOffset? Connected,
    string? Query,
    bool QueryHidden);
