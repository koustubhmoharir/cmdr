using Dbx.Core.Config;
using Dbx.Core.Queries;
using Shared.Tui;

namespace Dbx.Tui;

/// <summary>One entry the Open list offers: a built-in tab of the connection's provider, a saved query of the connection, or a built-in query.</summary>
/// <param name="Name">The entry's name: the name of the tab's kind, or of the query.</param>
internal abstract record QueryListEntry(string Name)
{
    /// <summary>Whether the entry is built in, which keeps it from being renamed or removed.</summary>
    public abstract bool IsBuiltIn { get; }
}

/// <summary>One query the Open list offers: a saved query of the connection or a built-in query of its provider.</summary>
/// <param name="Name">The query's name.</param>
/// <param name="Source">The source a tab opened with it gets: <see cref="QuerySource.Saved"/> or <see cref="QuerySource.BuiltIn"/>.</param>
/// <param name="Sql">The query's SQL template.</param>
/// <param name="Parameters">The parameters the query declares.</param>
internal sealed record QueryEntry(string Name, QuerySource Source, string Sql, IReadOnlyList<ParameterSpec> Parameters) : QueryListEntry(Name)
{
    /// <summary>A built-in query is built in; a saved query is not.</summary>
    public override bool IsBuiltIn => Source is QuerySource.BuiltIn;
}

/// <summary>One built-in tab the Open list offers: the tab of its kind, which Enter selects when it is open and opens when it is not.</summary>
/// <param name="Name">The name of the kind.</param>
/// <param name="Kind">The kind of the tab.</param>
internal sealed record TabEntry(string Name, BuiltInTabKind Kind) : QueryListEntry(Name)
{
    /// <summary>A built-in tab is always built in.</summary>
    public override bool IsBuiltIn => true;
}

/// <summary>A row of the Open list: the index of its entry, and the label the list shows.</summary>
/// <param name="Entry">The index of the entry in the list's entries.</param>
/// <param name="Label">The row's text: the name, and for a built-in entry the marker at the right: <c>tab</c> for a built-in tab, <c>built-in</c> for a built-in query.</param>
internal sealed record QueryListRow(int Entry, string Label);

/// <summary>
/// The entries and rows of the Open list. The entries are the connection's built-in tabs, in the order given, then its saved queries, in file
/// order, then the provider's built-in queries, in the order the provider gives them. The rows are the entries whose names contain the filter
/// text, ignoring case. Pure.
/// </summary>
internal static class QueryListRows
{
    // The markers of a built-in tab's row and a built-in query's row, and the space they take at the right of the row.
    private const string TabMarker = "tab";
    private const string BuiltInMarker = "built-in";

    /// <summary>
    /// The entries of a connection: the built-in tabs given, then its saved queries (from the configuration, by the connection's name), then the
    /// built-in queries of its provider.
    /// </summary>
    /// <param name="config">The configuration as it is now.</param>
    /// <param name="connection">The connection of the selected tab.</param>
    /// <param name="tabs">The kinds of the built-in tabs the connection's provider offers, in the order the list shows them.</param>
    public static IReadOnlyList<QueryListEntry> Entries(DbxConfig config, ConnectionSpec connection, IReadOnlyList<BuiltInTabKind> tabs)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(tabs);
        var entries = new List<QueryListEntry>();
        foreach (BuiltInTabKind tab in tabs)
        {
            entries.Add(new TabEntry(tab.Name, tab));
        }

        foreach (QuerySpec saved in config.Find(connection.Name)?.Queries ?? [])
        {
            entries.Add(new QueryEntry(saved.Name, new QuerySource.Saved(saved.Name), saved.Sql, saved.Parameters));
        }

        foreach (BuiltInQuery builtIn in BuiltInQueries.For(connection.ProviderInfo))
        {
            entries.Add(new QueryEntry(builtIn.Name, new QuerySource.BuiltIn(builtIn.Name), builtIn.Sql, builtIn.Parameters));
        }

        return entries;
    }

    /// <summary>
    /// The rows that the filter leaves, in the order of the entries. A filter matches an entry whose name contains it, ignoring case; an empty
    /// filter matches all of them.
    /// </summary>
    /// <param name="entries">The entries.</param>
    /// <param name="filter">The filter text.</param>
    /// <param name="width">The width of the list in columns; a built-in entry's marker is set at its right.</param>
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

    // A saved query's row is its name; a built-in tab's row has the tab marker and a built-in query's the built-in marker, each at the right,
    // after the name.
    private static string Label(QueryListEntry entry, int width)
    {
        string? marker = entry switch
        {
            TabEntry => TabMarker,
            QueryEntry { IsBuiltIn: true } => BuiltInMarker,
            _ => null,
        };
        if (marker is null)
        {
            return entry.Name;
        }

        return TextWidth.Fit(entry.Name, Math.Max(1, width - marker.Length - 1)) + " " + marker;
    }
}
