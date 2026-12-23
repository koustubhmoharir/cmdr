using Dbx.Core.Config;
using Dbx.Core.Catalog;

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
/// A tab of a connection: a query tab or a built-in tab. It has the title the tab row shows, and whether it has changes that are not saved.
/// </summary>
public abstract class WorkspaceTab
{
    /// <summary>Creates a tab with its title.</summary>
    /// <param name="title">The title, as the tab row shows it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="title"/> is <c>null</c>.</exception>
    protected WorkspaceTab(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        Title = title;
    }

    /// <summary>The title of the tab, as shown in the tab row.</summary>
    public string Title { get; protected set; }

    /// <summary>Whether the tab has changes that are not saved.</summary>
    public abstract bool IsModified { get; }
}

/// <summary>
/// A query tab: a title, the text, the source the text came from and the text that source holds. An ad hoc tab (no source) has no saved
/// text, unless it was made with a baseline text (a generated statement), and it is modified when its text differs from that baseline, or,
/// with no baseline, once its text is not empty. A tab with a source is modified when its text differs from its saved text. Pure.
/// </summary>
public sealed class QueryTab : WorkspaceTab
{
    /// <summary>Creates a query tab.</summary>
    /// <param name="title">The title, such as <c>Query 1</c> or the name of the query it came from.</param>
    /// <param name="text">The text of the query.</param>
    /// <param name="source">Where the text came from, or null for an ad hoc tab.</param>
    /// <param name="savedText">
    /// The text the source holds, or null. A tab with a source has it. An ad hoc tab has none, or a baseline text it is unmodified against (a
    /// generated statement).
    /// </param>
    /// <exception cref="ArgumentException">A source is given without its saved text.</exception>
    internal QueryTab(string title, string text, QuerySource? source, string? savedText)
        : base(title)
    {
        Text = text;
        Source = source;
        SavedText = savedText;
        CheckSource(source, savedText);
    }

    /// <summary>The text of the query as the tab holds it, including the changes not yet saved.</summary>
    public string Text { get; internal set; }

    /// <summary>Where the text came from: a saved or a built-in query. Null for an ad hoc tab.</summary>
    public QuerySource? Source { get; private set; }

    /// <summary>
    /// The text the source holds (the saved SQL, or the built-in SQL), or the baseline text of an ad hoc tab that was made with one; null for
    /// an ad hoc tab with none.
    /// </summary>
    public string? SavedText { get; private set; }

    /// <summary>
    /// Whether the tab has changes that are not saved: for a tab with a source, its text differs from the saved text; for an ad hoc tab with a
    /// baseline text, its text differs from it; for an ad hoc tab with none, its text is not empty.
    /// </summary>
    public override bool IsModified => Source is null && SavedText is null ? Text.Length > 0 : Text != SavedText;

    /// <summary>
    /// Makes the tab hold another source: its title, the source and the text it holds. The text of the tab does not change.
    /// </summary>
    /// <param name="source">The new source, or null to make the tab ad hoc.</param>
    /// <param name="title">The new title.</param>
    /// <param name="savedText">The text the new source holds; null with no source, or the baseline text of an ad hoc tab.</param>
    /// <exception cref="ArgumentException">A source is given without its saved text.</exception>
    internal void ChangeSource(QuerySource? source, string title, string? savedText)
    {
        CheckSource(source, savedText);
        Source = source;
        Title = title;
        SavedText = savedText;
    }

    // A tab with a source has the saved text of that source. An ad hoc tab may have a baseline text, so it needs no saved text.
    private static void CheckSource(QuerySource? source, string? savedText)
    {
        if (source is not null && savedText is null)
        {
            throw new ArgumentException("A query tab with a source has the text of that source.");
        }
    }
}

/// <summary>
/// The kind of a built-in tab. The id is the kind's identity: a connection has at most one tab of a kind. The name is the title of the tab and
/// the name of the kind in the Open list.
/// </summary>
/// <param name="Id">The stable identity of the kind, such as <c>tables-and-views</c>.</param>
/// <param name="Name">The name of the kind, such as <c>Tables and views</c>.</param>
public sealed record BuiltInTabKind(string Id, string Name);

/// <summary>
/// A tab with its own view in place of the editor and results. Registered views are read-only.
/// Table drafts use the same hosting and track their own edits.
/// </summary>
public class BuiltInTab : WorkspaceTab
{
    /// <summary>Creates a built-in tab of a kind.</summary>
    /// <param name="kind">The kind of the tab.</param>
    /// <exception cref="ArgumentNullException"><paramref name="kind"/> is <c>null</c>.</exception>
    internal BuiltInTab(BuiltInTabKind kind)
        : base((kind ?? throw new ArgumentNullException(nameof(kind))).Name)
    {
        Kind = kind;
    }

    /// <summary>The kind of the tab.</summary>
    public BuiltInTabKind Kind { get; }

    /// <summary>Read-only views have no unsaved edits.</summary>
    public override bool IsModified => false;
}

internal sealed class TableDraftTab : BuiltInTab
{
    internal static readonly BuiltInTabKind DraftKind = new("table-draft", "New table");

    internal TableDraftTab(TableDraft draft) : base(DraftKind)
    {
        Update(draft, !string.IsNullOrWhiteSpace(draft.Name) || draft.Columns.Count > 0);
    }

    internal TableDraft Draft { get; private set; } = null!;
    private bool _modified;
    internal bool HasPendingCellChange { get; set; }
    public override bool IsModified => _modified || HasPendingCellChange;
    internal bool Busy { get; set; }

    internal void Update(TableDraft draft, bool modified)
    {
        Draft = draft;
        Title = string.IsNullOrWhiteSpace(draft.Name) ? DraftKind.Name : draft.Name;
        _modified = modified;
    }
}

/// <summary>
/// A connection tab: an open connection, with the title it is shown under, and its tabs, the query tabs and the built-in tabs in tab order.
/// The selected tab is an index into <see cref="Tabs"/>, or -1 when the connection has no tab.
/// </summary>
public sealed class ConnectionTab
{
    private readonly List<WorkspaceTab> _tabs = [];

    /// <summary>Creates a connection tab with no tabs.</summary>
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

    /// <summary>The tabs of the connection, query tabs and built-in tabs, in tab order.</summary>
    public IReadOnlyList<WorkspaceTab> Tabs => _tabs;

    /// <summary>The query tabs of the connection, in tab order: the tabs of <see cref="Tabs"/> that are query tabs.</summary>
    public IReadOnlyList<QueryTab> QueryTabs => _tabs.OfType<QueryTab>().ToList();

    /// <summary>The index of the selected tab in <see cref="Tabs"/>, or -1 when there is none.</summary>
    public int SelectedIndex { get; internal set; } = -1;

    /// <summary>The tabs, for the workspace to change.</summary>
    internal List<WorkspaceTab> TabList => _tabs;
}

/// <summary>
/// The open connections and their tabs, and which of them is selected. Connections and tabs are kept in tab order. The selection of a
/// connection is an index into <see cref="ConnectionTabs"/>, or -1 when none is open. Pure: it has no view and no database.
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

    /// <summary>The selected tab of the selected connection, a query tab or a built-in tab, or null when there is none.</summary>
    public WorkspaceTab? SelectedTab => SelectedConnectionTab is { SelectedIndex: >= 0 } connection ? connection.Tabs[connection.SelectedIndex] : null;

    /// <summary>The selected query tab of the selected connection, or null when there is none or a built-in tab is selected.</summary>
    public QueryTab? SelectedQueryTab => SelectedTab as QueryTab;

    /// <summary>The selected built-in tab of the selected connection, or null when there is none or a query tab is selected.</summary>
    public BuiltInTab? SelectedBuiltInTab => SelectedTab as BuiltInTab;

    /// <summary>
    /// All query tabs with changes that are not saved, across all connections, in tab order. A built-in tab is never listed: it is never
    /// modified.
    /// </summary>
    public IReadOnlyList<QueryTab> ModifiedQueries =>
        _connections.SelectMany(connection => connection.QueryTabs).Where(query => query.IsModified).ToList();

    /// <summary>
    /// Opens a connection after the last one, and selects it. Its only tab is a built-in tab of <paramref name="firstTab"/> when that kind is
    /// given, else one query tab, <c>Query 1</c>. A connection name that is already open is titled with a number: <c>name (2)</c>,
    /// <c>name (3)</c>, and so on, the smallest number not in use. The name itself is used when no open tab has it.
    /// </summary>
    /// <param name="spec">The connection to open.</param>
    /// <param name="firstTab">The kind of the built-in tab the connection opens with, or null to open with the query tab <c>Query 1</c>.</param>
    /// <returns>The new connection tab.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spec"/> is <c>null</c>.</exception>
    public ConnectionTab OpenConnection(ConnectionSpec spec, BuiltInTabKind? firstTab = null)
    {
        ArgumentNullException.ThrowIfNull(spec);

        var connection = new ConnectionTab(ConnectionTitle(spec.Name), spec);
        connection.TabList.Add(firstTab is null ? new QueryTab(FirstQueryTitle, string.Empty, null, null) : new BuiltInTab(firstTab));
        connection.SelectedIndex = 0;
        _connections.Add(connection);
        SelectedConnection = _connections.Count - 1;
        return connection;
    }

    /// <summary>
    /// Adds a query tab to the selected connection, after the selected tab, and selects it. Its title is <c>Query N</c>, where N is the
    /// smallest number of at least 1 that no <c>Query N</c> query tab of the connection uses. Does nothing when no connection is selected.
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
        InsertAfterSelected(connection, query);
        return query;
    }

    /// <summary>
    /// Opens a query tab for a saved or built-in query after the selected tab of the selected connection, and selects it. Its text is the
    /// query's SQL, and the saved text is the same SQL. Does nothing when no connection is selected.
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
        InsertAfterSelected(connection, query);
        return query;
    }

    /// <summary>
    /// Opens an ad hoc query tab with generated text after the selected tab of the selected connection, and selects it. The text is the
    /// baseline the tab is unmodified against: the tab is modified once its text is edited, and not before. Does nothing when no connection is
    /// selected.
    /// </summary>
    /// <param name="title">The title of the tab, such as <c>select customers</c>.</param>
    /// <param name="text">The generated text.</param>
    /// <returns>The new query tab, or null when no connection is selected.</returns>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public QueryTab? OpenText(string title, string text)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(text);
        if (SelectedConnectionTab is not { } connection)
        {
            return null;
        }

        var query = new QueryTab(title, text, null, text);
        InsertAfterSelected(connection, query);
        return query;
    }

    internal TableDraftTab? OpenDraft(TableDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (SelectedConnectionTab is not { } connection) return null;
        var tab = new TableDraftTab(draft);
        InsertAfterSelected(connection, tab);
        return tab;
    }

    /// <summary>
    /// Opens a built-in tab of a kind after the selected tab of the selected connection, and selects it. A connection has at most one tab of a
    /// kind: when the kind is open, its tab is selected instead, and nothing is added. Does nothing when no connection is selected.
    /// </summary>
    /// <param name="kind">The kind of the tab.</param>
    /// <returns>The tab that is opened or selected, or null when no connection is selected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="kind"/> is <c>null</c>.</exception>
    public BuiltInTab? OpenBuiltInTab(BuiltInTabKind kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        if (SelectedConnectionTab is not { } connection)
        {
            return null;
        }

        int existing = FindBuiltInTab(kind);
        if (existing >= 0)
        {
            connection.SelectedIndex = existing;
            return (BuiltInTab)connection.Tabs[existing];
        }

        var tab = new BuiltInTab(kind);
        InsertAfterSelected(connection, tab);
        return tab;
    }

    /// <summary>
    /// The index in the selected connection's tabs of the query tab with the source, or -1 when no tab of it is open (or no connection is
    /// selected).
    /// </summary>
    /// <param name="source">The source to find.</param>
    public int FindQuery(QuerySource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return SelectedConnectionTab is { } connection ? connection.Tabs.ToList().FindIndex(tab => tab is QueryTab query && source.Equals(query.Source)) : -1;
    }

    /// <summary>
    /// The index in the selected connection's tabs of the built-in tab of the kind, or -1 when it is not open (or no connection is selected).
    /// </summary>
    /// <param name="kind">The kind to find.</param>
    /// <exception cref="ArgumentNullException"><paramref name="kind"/> is <c>null</c>.</exception>
    public int FindBuiltInTab(BuiltInTabKind kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return SelectedConnectionTab is { } connection ? connection.Tabs.ToList().FindIndex(tab => tab is BuiltInTab built && built.Kind == kind) : -1;
    }

    /// <summary>
    /// Closes the selected tab of the selected connection, a query tab or a built-in tab. The tab to its right is selected, or the one to its
    /// left when it was the last; with no tab left, none is selected. Does nothing when there is no selected tab.
    /// </summary>
    public void CloseTab()
    {
        if (SelectedConnectionTab is { SelectedIndex: >= 0 } connection)
        {
            CloseTab(connection.SelectedIndex);
        }
    }

    /// <summary>Closes a tab by index, preserving the selection when another tab is closed.</summary>
    public void CloseTab(int index)
    {
        if (SelectedConnectionTab is not { } connection || index < 0 || index >= connection.Tabs.Count)
        {
            return;
        }

        int selected = connection.SelectedIndex;
        connection.TabList.RemoveAt(index);
        connection.SelectedIndex = connection.TabList.Count == 0 ? -1
            : index < selected ? selected - 1
            : index == selected ? Math.Min(index, connection.TabList.Count - 1)
            : selected;
    }

    /// <summary>
    /// Closes the selected connection with its tabs. The connection to its right is selected, or the one to its left when it was the last;
    /// with no connection left, none is selected. Does nothing when no connection is selected.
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

    /// <summary>Selects the tab at the index in the selected connection. Does nothing when no connection is selected.</summary>
    /// <param name="index">The index in the connection's <see cref="ConnectionTab.Tabs"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not the index of a tab of the selected connection.</exception>
    public void SelectTab(int index)
    {
        if (SelectedConnectionTab is not { } connection)
        {
            return;
        }

        if (index < 0 || index >= connection.Tabs.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "There is no tab at this index.");
        }

        connection.SelectedIndex = index;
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

    /// <summary>Selects the next tab of the selected connection, wrapping around. Does nothing when there is none.</summary>
    public void NextTab()
    {
        if (SelectedConnectionTab is { Tabs.Count: > 0 } connection)
        {
            connection.SelectedIndex = (connection.SelectedIndex + 1) % connection.Tabs.Count;
        }
    }

    /// <summary>Selects the previous tab of the selected connection, wrapping around. Does nothing when there is none.</summary>
    public void PreviousTab()
    {
        if (SelectedConnectionTab is { Tabs.Count: > 0 } connection)
        {
            connection.SelectedIndex = (connection.SelectedIndex - 1 + connection.Tabs.Count) % connection.Tabs.Count;
        }
    }

    // Inserts a tab after the selected tab of the connection (at the start when none is selected), and selects it.
    private static void InsertAfterSelected(ConnectionTab connection, WorkspaceTab tab)
    {
        int position = connection.SelectedIndex + 1;
        connection.TabList.Insert(position, tab);
        connection.SelectedIndex = position;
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
