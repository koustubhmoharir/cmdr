using System.Globalization;
using Dbx.Core.Activity;

namespace Dbx.Tui;

/// <summary>One session as the Sessions tab shows it: the session, and the note of the query tab of dbx that owns it (empty for none).</summary>
/// <param name="Session">The session.</param>
/// <param name="Tab">
/// The owner's note, which follows the session id in its cell: <c>[#N]</c> for a query tab of this connection, where N is the tab's number in the
/// connection's tab bar, or <c>[connection #N]</c> for a tab of another connection; empty for none.
/// </param>
internal sealed record ActivityRow(SessionActivity Session, string Tab);

/// <summary>One cell of the Sessions grid: its text, and whether it has no value (drawn dim).</summary>
/// <param name="Text">The text, one line.</param>
/// <param name="Dim">True when the cell has no value.</param>
internal readonly record struct ActivityCell(string Text, bool Dim);

/// <summary>
/// What the Sessions tab's status row says: the counts, the time of the last successful load, whether a load runs or the refresh is paused, the
/// visibility note, and the notice and error texts.
/// </summary>
/// <param name="Shown">The sessions shown (after the database and search filters).</param>
/// <param name="Total">The sessions the last successful load gave.</param>
/// <param name="Updated">When the last successful load ended, in local time; null before the first.</param>
/// <param name="Loading">A load runs.</param>
/// <param name="Paused">The automatic refresh is paused.</param>
/// <param name="Visibility">How much the login may see; null before the first successful load.</param>
/// <param name="Notice">The notice of the last stop or refusal, or null; cleared by the next key.</param>
/// <param name="Error">The error of the last load, or null; cleared by the next successful load.</param>
internal sealed record ActivityStatus(
    int Shown,
    int Total,
    DateTimeOffset? Updated,
    bool Loading,
    bool Paused,
    ActivityVisibility? Visibility,
    string? Notice,
    string? Error);

/// <summary>
/// The Sessions tab's table and texts: the columns, the cells of a session, the formats of the durations and times, and the status line. Pure.
/// </summary>
internal static class ActivityRows
{
    /// <summary>
    /// The column headers, in order: every column the tab has. The grid shows the columns of <see cref="Columns"/>, which leave the database out
    /// while a database is chosen; the indexes here are the logical columns, which the constants name.
    /// </summary>
    public static readonly IReadOnlyList<string> Headers =
    [
        "Session", "Database", "User", "Host", "Program", "State", "Wait", "Blocked by", "Running for", "Started", "Connected", "Query",
    ];

    /// <summary>The column of the session id, which carries the note of the owner tab (see <see cref="ActivityRow.Tab"/>).</summary>
    public const int SessionColumn = 0;

    /// <summary>The column of the database.</summary>
    public const int DatabaseColumn = 1;

    /// <summary>The column of the query text (the last one), which the full-text copies and the value viewer read.</summary>
    public const int QueryColumn = 11;

    /// <summary>The first entry of the database box: every database.</summary>
    public const string AllDatabases = "All databases";

    /// <summary>
    /// The logical columns the grid shows, in order: every column, or every column but the database when a database is chosen (the sessions are then
    /// all in that database, so the column says nothing).
    /// </summary>
    /// <param name="showDatabase">True to show the database column: when every database is listed.</param>
    public static IReadOnlyList<int> Columns(bool showDatabase) =>
        Enumerable.Range(0, Headers.Count).Where(column => showDatabase || column != DatabaseColumn).ToList();

    /// <summary>The cells of a row, one for each header (logical columns).</summary>
    /// <param name="row">The row.</param>
    /// <remarks>The session id's cell carries the owner's note after a space, when the row has one.</remarks>
    public static IReadOnlyList<ActivityCell> Cells(ActivityRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        SessionActivity session = row.Session;
        string id = session.SessionId.ToString(CultureInfo.InvariantCulture);
        return
        [
            new ActivityCell(row.Tab.Length == 0 ? id : id + " " + row.Tab, false),
            Optional(session.Database),
            Optional(session.User),
            Optional(session.Host),
            Optional(session.Program),
            Optional(session.StateText),
            Optional(session.Wait),
            Optional(BlockedBy(session.BlockedBy)),
            Optional(session.Elapsed is { } elapsed ? RunningFor(elapsed) : null),
            Optional(session.Started is { } started ? Started(started) : null),
            Optional(session.Connected is { } connected ? Started(connected) : null),
            Optional(ActivityText.OneLine(session.Query)),
        ];
    }

    /// <summary>The cell's full text: the query text whole for the query column, the cell's text otherwise.</summary>
    /// <param name="row">The row.</param>
    /// <param name="column">The column.</param>
    public static string FullText(ActivityRow row, int column) =>
        column == QueryColumn ? row.Session.Query ?? string.Empty : Cells(row)[column].Text;

    /// <summary>
    /// The running time of a session, compact: <c>d.hh:mm:ss</c> from a day, <c>hh:mm:ss</c> from an hour, else <c>mm:ss</c>. Whole seconds; a
    /// negative time reads as none.
    /// </summary>
    /// <param name="elapsed">The time.</param>
    public static string RunningFor(TimeSpan elapsed)
    {
        long seconds = Math.Max(0, (long)Math.Floor(elapsed.TotalSeconds));
        long days = seconds / 86_400;
        long hours = seconds % 86_400 / 3_600;
        long minutes = seconds % 3_600 / 60;
        long rest = seconds % 60;
        if (days > 0)
        {
            return $"{days}.{hours:00}:{minutes:00}:{rest:00}";
        }

        return hours > 0
            ? $"{hours:00}:{minutes:00}:{rest:00}"
            : $"{minutes:00}:{rest:00}";
    }

    /// <summary>A start or connect time in local time, as <c>yyyy-MM-dd HH:mm:ss</c>; the Started and Connected columns share the format.</summary>
    /// <param name="started">The time.</param>
    public static string Started(DateTimeOffset started) =>
        started.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>The sessions that block a session, as a comma list; empty when none.</summary>
    /// <param name="blockers">The blocking session ids.</param>
    public static string BlockedBy(IReadOnlyList<int> blockers) =>
        string.Join(", ", blockers.Select(id => id.ToString(CultureInfo.InvariantCulture)));

    /// <summary>The note of a visibility that is not full, for the status row; null when the login sees every session.</summary>
    /// <param name="visibility">The visibility.</param>
    public static string? VisibilityNote(ActivityVisibility? visibility) => visibility switch
    {
        ActivityVisibility.OwnSessionsOnly => "VIEW SERVER STATE is needed to list the sessions: without it SQL Server shows none but dbx's own.",
        ActivityVisibility.OthersQueriesHidden => "Other users' queries are hidden: pg_read_all_stats is needed.",
        _ => null,
    };

    /// <summary>The status row's text, before it is cut to the width.</summary>
    /// <param name="status">The status.</param>
    public static string StatusText(ActivityStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        var parts = new List<string>();
        if (status.Updated is { } updated)
        {
            parts.Add($"{status.Shown} of {status.Total} sessions");
            parts.Add("updated " + updated.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture));
        }
        else
        {
            parts.Add(status.Loading ? "Loading sessions" : "Sessions not loaded");
        }

        if (status.Paused)
        {
            parts.Add("paused");
        }

        if (status.Loading && status.Updated is not null)
        {
            parts.Add("refreshing…");
        }

        if (VisibilityNote(status.Visibility) is { } note)
        {
            parts.Add(note);
        }

        if (status.Notice is { Length: > 0 } notice)
        {
            parts.Add(notice);
        }

        if (status.Error is { Length: > 0 } error)
        {
            parts.Add(error);
        }

        return string.Join(" · ", parts);
    }

    /// <summary>The query text shortened for a question: its first characters of the one-line text, and an ellipsis when it is cut.</summary>
    /// <param name="query">The query text, or null.</param>
    /// <param name="max">The most characters kept.</param>
    public static string Snippet(string? query, int max)
    {
        string line = ActivityText.OneLine(query);
        return line.Length <= max ? line : string.Concat(line.AsSpan(0, max), "…");
    }

    private static ActivityCell Optional(string? text) => text is { Length: > 0 } value ? new ActivityCell(value, false) : new ActivityCell(string.Empty, true);
}
