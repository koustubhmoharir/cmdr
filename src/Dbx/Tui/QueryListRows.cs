using Dbx.Core.Config;
using Dbx.Core.Queries;
using Shared.Tui;

namespace Dbx.Tui;

/// <summary>One query the Open query list offers: a saved query of the connection or a built-in query of its provider.</summary>
/// <param name="Name">The query's name.</param>
/// <param name="Source">The source a tab opened with it gets: <see cref="QuerySource.Saved"/> or <see cref="QuerySource.BuiltIn"/>.</param>
/// <param name="Sql">The query's SQL template.</param>
/// <param name="Parameters">The parameters the query declares.</param>
internal sealed record QueryListEntry(string Name, QuerySource Source, string Sql, IReadOnlyList<ParameterSpec> Parameters)
{
    /// <summary>Whether the query is built in, which keeps it from being renamed or removed.</summary>
    public bool IsBuiltIn => Source is QuerySource.BuiltIn;
}

/// <summary>A row of the Open query list: the index of its entry, and the label the list shows.</summary>
/// <param name="Entry">The index of the entry in the list's entries.</param>
/// <param name="Label">The row's text: the name, and for a built-in query the marker <c>built-in</c> at the right.</param>
internal sealed record QueryListRow(int Entry, string Label);

/// <summary>
/// The entries and rows of the Open query list. The entries are the connection's saved queries, in file order, then the provider's built-in
/// queries, in the order the provider gives them. The rows are the entries whose names contain the filter text, ignoring case. Pure.
/// </summary>
internal static class QueryListRows
{
    // The marker of a built-in query's row, and the space it takes at the right of the row.
    private const string BuiltInMarker = "built-in";

    /// <summary>The entries of a connection in the configuration: its saved queries (from the configuration, by the connection's name) and the built-in queries of its provider.</summary>
    /// <param name="config">The configuration as it is now.</param>
    /// <param name="connection">The connection of the selected query tab.</param>
    public static IReadOnlyList<QueryListEntry> Entries(DbxConfig config, ConnectionSpec connection)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(connection);
        var entries = new List<QueryListEntry>();
        foreach (QuerySpec saved in config.Find(connection.Name)?.Queries ?? [])
        {
            entries.Add(new QueryListEntry(saved.Name, new QuerySource.Saved(saved.Name), saved.Sql, saved.Parameters));
        }

        foreach (BuiltInQuery builtIn in BuiltInQueries.For(connection.ProviderInfo))
        {
            entries.Add(new QueryListEntry(builtIn.Name, new QuerySource.BuiltIn(builtIn.Name), builtIn.Sql, builtIn.Parameters));
        }

        return entries;
    }

    /// <summary>
    /// The rows that the filter leaves, in the order of the entries. A filter matches an entry whose name contains it, ignoring case; an empty
    /// filter matches all of them.
    /// </summary>
    /// <param name="entries">The entries.</param>
    /// <param name="filter">The filter text.</param>
    /// <param name="width">The width of the list in columns; a built-in query's marker is set at its right.</param>
    public static IReadOnlyList<QueryListRow> Rows(IReadOnlyList<QueryListEntry> entries, string filter, int width)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(filter);
        var rows = new List<QueryListRow>();
        for (int index = 0; index < entries.Count; index++)
        {
            QueryListEntry entry = entries[index];
            if (filter.Length > 0 && !entry.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            rows.Add(new QueryListRow(index, Label(entry, width)));
        }

        return rows;
    }

    // A saved query's row is its name; a built-in query's row has the marker at the right, after the name.
    private static string Label(QueryListEntry entry, int width)
    {
        if (!entry.IsBuiltIn)
        {
            return entry.Name;
        }

        return TextWidth.Fit(entry.Name, Math.Max(1, width - BuiltInMarker.Length - 1)) + " " + BuiltInMarker;
    }
}
