using Dbx.Core.Config;

namespace Dbx.Tui;

/// <summary>
/// Where the text of a query tab came from: a query saved in its connection, a built-in query of the connection's provider, or, for a tab
/// with no source (an ad hoc query), nothing (null wherever a source is held).
/// </summary>
public abstract record QuerySource
{
    /// <summary>A query saved in the connection, by its name.</summary>
    /// <param name="Name">The saved query's name.</param>
    public sealed record Saved(string Name) : QuerySource;

    /// <summary>A built-in query of the connection's provider, by its name.</summary>
    /// <param name="Name">The built-in query's name.</param>
    public sealed record BuiltIn(string Name) : QuerySource;
}

/// <summary>
/// A query tab: a title, the text, the source the text came from and the text that source holds. An ad hoc tab (no source) has no saved
/// text, and it is modified once its text is not empty; a tab with a source is modified when its text differs from its saved text. Pure.
/// </summary>
public sealed class QueryTab
{
    /// <summary>Creates a query tab.</summary>
    /// <param name="title">The title, such as <c>Query 1</c> or the name of the query it came from.</param>
    /// <param name="text">The text of the query.</param>
    /// <param name="source">Where the text came from, or null for an ad hoc tab.</param>
    /// <param name="savedText">The text the source holds, or null for an ad hoc tab. Set exactly when <paramref name="source"/> is.</param>
    /// <exception cref="ArgumentException">A source is given without its saved text, or the saved text without a source.</exception>
    internal QueryTab(string title, string text, QuerySource? source, string? savedText)
    {
        Title = title;
        Text = text;
        Source = source;
        SavedText = savedText;
        CheckSource(source, savedText);
    }

    /// <summary>The title of the tab, as shown in the query tab row.</summary>
    public string Title { get; private set; }

    /// <summary>The text of the query as the tab holds it, including the changes not yet saved.</summary>
    public string Text { get; internal set; }

    /// <summary>Where the text came from: a saved or a built-in query. Null for an ad hoc tab.</summary>
    public QuerySource? Source { get; private set; }

    /// <summary>The text the source holds (the saved SQL, or the built-in SQL), or null for an ad hoc tab.</summary>
    public string? SavedText { get; private set; }

    /// <summary>
    /// Whether the tab has changes that are not saved: for a tab with a source, its text differs from the saved text; for an ad hoc tab,
    /// its text is not empty.
    /// </summary>
    public bool IsModified => Source is null ? Text.Length > 0 : Text != SavedText;

    /// <summary>
    /// Makes the tab hold another source: its title, the source and the text it holds. The text of the tab does not change.
    /// </summary>
    /// <param name="source">The new source, or null to make the tab ad hoc.</param>
    /// <param name="title">The new title.</param>
    /// <param name="savedText">The text the new source holds, or null with no source.</param>
    /// <exception cref="ArgumentException">A source is given without its saved text, or the saved text without a source.</exception>
    internal void ChangeSource(QuerySource? source, string title, string? savedText)
    {
        CheckSource(source, savedText);
        Source = source;
        Title = title;
        SavedText = savedText;
    }

    // A tab has a source exactly when it has the saved text of that source.
    private static void CheckSource(QuerySource? source, string? savedText)
    {
        if ((source is null) != (savedText is null))
        {
            throw new ArgumentException("A query tab has a source exactly when it has the text of that source.");
        }
    }
}

/// <summary>
/// A connection tab: an open connection, with the title it is shown under, and its query tabs. The selected query is an index into
/// <see cref="QueryTabs"/>, or -1 when the connection has no query tab.
/// </summary>
public sealed class ConnectionTab
{
    private readonly List<QueryTab> _queries = [];

    /// <summary>Creates a connection tab with no query tabs.</summary>
    /// <param name="title">The title: the connection's name, or the name with a number when it is open more than once.</param>
    /// <param name="spec">The connection, as the configuration file gave it when it was opened.</param>
    internal ConnectionTab(string title, ConnectionSpec spec)
    {
        Title = title;
        Spec = spec;
    }

    /// <summary>The title of the tab, as shown in the connection tab row.</summary>
    public string Title { get; }

    /// <summary>The connection, as the configuration file gave it when it was opened.</summary>
    public ConnectionSpec Spec { get; }

    /// <summary>The query tabs of the connection, in tab order.</summary>
    public IReadOnlyList<QueryTab> QueryTabs => _queries;

    /// <summary>The index of the selected query tab in <see cref="QueryTabs"/>, or -1 when there is none.</summary>
    public int SelectedQuery { get; internal set; } = -1;

    /// <summary>The query tabs, for the workspace to change.</summary>
    internal List<QueryTab> Queries => _queries;
}

/// <summary>
/// The open connections and their query tabs, and which of them is selected. Connections and queries are kept in tab order. The selection
/// of a connection is an index into <see cref="ConnectionTabs"/>, or -1 when none is open. Pure: it has no view and no database.
/// </summary>
public sealed class Workspace
{
    /// <summary>The title of the first query tab of a connection.</summary>
    internal const string FirstQueryTitle = "Query 1";

    private readonly List<ConnectionTab> _connections = [];

    /// <summary>The open connections, in tab order.</summary>
    public IReadOnlyList<ConnectionTab> ConnectionTabs => _connections;

    /// <summary>The index of the selected connection in <see cref="ConnectionTabs"/>, or -1 when none is open.</summary>
    public int SelectedConnection { get; private set; } = -1;

    /// <summary>The selected connection, or null when none is open.</summary>
    public ConnectionTab? SelectedConnectionTab => SelectedConnection >= 0 ? _connections[SelectedConnection] : null;

    /// <summary>The selected query tab of the selected connection, or null when there is none.</summary>
    public QueryTab? SelectedQueryTab => SelectedConnectionTab is { SelectedQuery: >= 0 } connection
        ? connection.QueryTabs[connection.SelectedQuery]
        : null;

    /// <summary>All query tabs with changes that are not saved, across all connections, in tab order.</summary>
    public IReadOnlyList<QueryTab> ModifiedQueries =>
        _connections.SelectMany(connection => connection.QueryTabs).Where(query => query.IsModified).ToList();

    /// <summary>
    /// Opens a connection after the last one, with one query tab, <c>Query 1</c>, and selects it. A connection name that is already open
    /// is titled with a number: <c>name (2)</c>, <c>name (3)</c>, and so on, the smallest number not in use. The name itself is used when no
    /// open tab has it.
    /// </summary>
    /// <param name="spec">The connection to open.</param>
    /// <returns>The new connection tab.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spec"/> is <c>null</c>.</exception>
    public ConnectionTab OpenConnection(ConnectionSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        var connection = new ConnectionTab(ConnectionTitle(spec.Name), spec);
        connection.Queries.Add(new QueryTab(FirstQueryTitle, string.Empty, null, null));
        connection.SelectedQuery = 0;
        _connections.Add(connection);
        SelectedConnection = _connections.Count - 1;
        return connection;
    }

    /// <summary>
    /// Adds a query tab to the selected connection, after the selected query tab, and selects it. Its title is <c>Query N</c>, where N is the
    /// smallest number of at least 1 that no <c>Query N</c> tab of the connection uses. Does nothing when no connection is selected.
    /// </summary>
    /// <returns>The new query tab, or null when no connection is selected.</returns>
    public QueryTab? NewQuery()
    {
        if (SelectedConnectionTab is not { } connection)
        {
            return null;
        }

        int number = 1;
        while (connection.QueryTabs.Any(query => query.Title == "Query " + number))
        {
            number++;
        }

        var query = new QueryTab("Query " + number, string.Empty, null, null);
        int position = connection.SelectedQuery + 1;
        connection.Queries.Insert(position, query);
        connection.SelectedQuery = position;
        return query;
    }

    /// <summary>
    /// Opens a query tab for a saved or built-in query after the selected query tab of the selected connection, and selects it. Its text is
    /// the query's SQL, and the saved text is the same SQL. Does nothing when no connection is selected.
    /// </summary>
    /// <param name="source">The query's source.</param>
    /// <param name="title">The title of the tab: the query's name.</param>
    /// <param name="sql">The query's SQL.</param>
    /// <returns>The new query tab, or null when no connection is selected.</returns>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public QueryTab? OpenQuery(QuerySource source, string title, string sql)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(sql);
        if (SelectedConnectionTab is not { } connection)
        {
            return null;
        }

        var query = new QueryTab(title, sql, source, sql);
        int position = connection.SelectedQuery + 1;
        connection.Queries.Insert(position, query);
        connection.SelectedQuery = position;
        return query;
    }

    /// <summary>
    /// The index in the selected connection's query tabs of the tab with the source, or -1 when no tab of it is open (or no connection is
    /// selected).
    /// </summary>
    /// <param name="source">The source to find.</param>
    public int FindQuery(QuerySource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return SelectedConnectionTab is { } connection ? connection.QueryTabs.ToList().FindIndex(query => source.Equals(query.Source)) : -1;
    }

    /// <summary>
    /// Closes the selected query tab of the selected connection. The tab to its right is selected, or the one to its left when it was the last;
    /// with no query tab left, none is selected. Does nothing when there is no selected query tab.
    /// </summary>
    public void CloseQuery()
    {
        if (SelectedConnectionTab is not { SelectedQuery: >= 0 } connection)
        {
            return;
        }

        int index = connection.SelectedQuery;
        connection.Queries.RemoveAt(index);
        connection.SelectedQuery = connection.Queries.Count == 0 ? -1 : Math.Min(index, connection.Queries.Count - 1);
    }

    /// <summary>
    /// Closes the selected connection with its query tabs. The connection to its right is selected, or the one to its left when it was the
    /// last; with no connection left, none is selected. Does nothing when no connection is selected.
    /// </summary>
    public void CloseConnection()
    {
        if (SelectedConnection < 0)
        {
            return;
        }

        _connections.RemoveAt(SelectedConnection);
        SelectedConnection = _connections.Count == 0 ? -1 : Math.Min(SelectedConnection, _connections.Count - 1);
    }

    /// <summary>Selects the connection at the index.</summary>
    /// <param name="index">The index in <see cref="ConnectionTabs"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not the index of a connection.</exception>
    public void SelectConnection(int index)
    {
        if (index < 0 || index >= _connections.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "There is no connection tab at this index.");
        }

        SelectedConnection = index;
    }

    /// <summary>Selects the query tab at the index in the selected connection. Does nothing when no connection is selected.</summary>
    /// <param name="index">The index in the connection's <see cref="ConnectionTab.QueryTabs"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not the index of a query tab of the selected connection.</exception>
    public void SelectQuery(int index)
    {
        if (SelectedConnectionTab is not { } connection)
        {
            return;
        }

        if (index < 0 || index >= connection.QueryTabs.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "There is no query tab at this index.");
        }

        connection.SelectedQuery = index;
    }

    /// <summary>Selects the next connection tab, wrapping around from the last to the first. Does nothing when none is open.</summary>
    public void NextConnection()
    {
        if (_connections.Count > 0)
        {
            SelectedConnection = (SelectedConnection + 1) % _connections.Count;
        }
    }

    /// <summary>Selects the previous connection tab, wrapping around from the first to the last. Does nothing when none is open.</summary>
    public void PreviousConnection()
    {
        if (_connections.Count > 0)
        {
            SelectedConnection = (SelectedConnection - 1 + _connections.Count) % _connections.Count;
        }
    }

    /// <summary>Selects the next query tab of the selected connection, wrapping around. Does nothing when there is none.</summary>
    public void NextQuery()
    {
        if (SelectedConnectionTab is { QueryTabs.Count: > 0 } connection)
        {
            connection.SelectedQuery = (connection.SelectedQuery + 1) % connection.QueryTabs.Count;
        }
    }

    /// <summary>Selects the previous query tab of the selected connection, wrapping around. Does nothing when there is none.</summary>
    public void PreviousQuery()
    {
        if (SelectedConnectionTab is { QueryTabs.Count: > 0 } connection)
        {
            connection.SelectedQuery = (connection.SelectedQuery - 1 + connection.QueryTabs.Count) % connection.QueryTabs.Count;
        }
    }

    // The name itself when no open connection has it, else the smallest "name (k)" with k of at least 2 that no open connection has.
    private string ConnectionTitle(string name)
    {
        if (!_connections.Any(connection => connection.Title == name))
        {
            return name;
        }

        int number = 2;
        while (_connections.Any(connection => connection.Title == name + " (" + number + ")"))
        {
            number++;
        }

        return name + " (" + number + ")";
    }
}
