using Dbx.Core.Activity;
using Dbx.Core.Catalog;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;

namespace Dbx.Tui;

/// <summary>
/// The view of a built-in tab: its own layout, shown in place of the editor and the results while its tab is selected. The window keeps one
/// view per open built-in tab, shows the selected one and gives it the focus. The view handles its own keys in its own key handling; a key it
/// declines goes to the window, as it does from the editor.
/// </summary>
internal abstract class BuiltInTabView : View
{
    /// <summary>Creates the view. It takes the focus, as the editors do.</summary>
    protected BuiltInTabView()
    {
        CanFocus = true;
    }

    /// <summary>The key hints of the view, which come before the window's hints on the hints row while the tab is selected; null for none.</summary>
    public virtual Hint? Hints => null;

    /// <summary>The commands of the view, which come before the window's in the command palette while the tab is selected.</summary>
    public virtual IReadOnlyList<PaletteCommand> PaletteCommands => [];

    /// <summary>
    /// The find bar of the view, which the window's hints row follows while the bar's field has the focus (see <see cref="HintsLine.Follow"/>);
    /// null for a view with no find bar.
    /// </summary>
    public virtual SearchBar? FindBar => null;

    /// <summary>Loads the view's data again. The window calls it for Alt+R while the tab is selected; the view does nothing by default.</summary>
    public virtual void RefreshData()
    {
    }

    /// <summary>
    /// A sentence that says what work of the view is running, which closing would stop; null for none. The window asks before it closes a
    /// tab with work running.
    /// </summary>
    public virtual string? RunningWork => null;

    /// <summary>What the window shows while <see cref="StopWork"/> runs, with what leaving without waiting means; null for no work.</summary>
    public virtual string? StoppingText => null;

    /// <summary>Stops the running work: no further step starts. The task ends when the work has ended, and never faults.</summary>
    public virtual Task StopWork() => Task.CompletedTask;

    /// <summary>Called after <see cref="StopWork"/>, before the tab goes: the view shows what the user must know of the work.</summary>
    public virtual void ReportStoppedWork()
    {
    }

    /// <summary>
    /// Called once when the tab closes, or the window closes. The view cancels its loads here, so that a late result finds nothing to change.
    /// It does nothing by default.
    /// </summary>
    public virtual void Shutdown()
    {
    }
}

/// <summary>What the view of a built-in tab is made with.</summary>
/// <param name="App">The running application.</param>
/// <param name="Connection">The connection tab that holds the built-in tab.</param>
/// <param name="Catalog">The catalog loader of the window's configuration, as it is when the view is made.</param>
/// <param name="Copy">Copies text to the clipboard, as the window's copies do (with their message).</param>
/// <param name="ShowMessage">Shows a message on the hints row, until the next key.</param>
/// <param name="OpenQuery">Opens a query tab with generated text (its title, then its text) after the selected tab, and shows it with the focus.</param>
/// <param name="Activity">The activity loader of the window's configuration, as it is when the view is made.</param>
/// <param name="TransactionLogs">The transaction log loader of the window's configuration, as it is when the view is made.</param>
/// <param name="FindSessionTab">Finds the query tab of this window that runs a server session (by its id) on the same server as the connection, or null.</param>
/// <param name="GoToTab">Selects a query tab of this window (its connection and tab) and gives its editor the focus.</param>
/// <param name="Opener">Opens connections using the window configuration.</param>
/// <param name="OpenDraft">Opens an independent table design next to this tab.</param>
/// <param name="LoadedTables">Returns the catalog details already available on this connection.</param>
internal sealed record BuiltInTabContext(
    IApplication App,
    ConnectionTab Connection,
    ICatalogLoader Catalog,
    Action<string> Copy,
    Action<string> ShowMessage,
    Action<string, string> OpenQuery,
    IActivityLoader Activity,
    ITransactionLogLoader TransactionLogs,
    Func<int, TabOwner?> FindSessionTab,
    Action<TabOwner> GoToTab,
    ConnectionOpener Opener,
    Action<TableDraft>? OpenDraft = null,
    Func<IReadOnlyList<CatalogDetails>>? LoadedTables = null);

/// <summary>A query tab of a connection tab, which owns a server session: the connection the tab is in, and the tab.</summary>
/// <param name="Connection">The connection tab that holds the query tab.</param>
/// <param name="Tab">The query tab whose runner holds the session.</param>
internal sealed record TabOwner(ConnectionTab Connection, QueryTab Tab);

/// <summary>
/// A built-in tab that a provider offers: its kind, its description, and the factory of its view, which is made for each tab that is opened.
/// </summary>
/// <param name="Kind">The kind of the tab.</param>
/// <param name="Description">What the tab shows, in a few words.</param>
/// <param name="Create">Makes the view of a tab of the kind in its connection.</param>
internal sealed record BuiltInTabDefinition(BuiltInTabKind Kind, string Description, Func<BuiltInTabContext, BuiltInTabView> Create);

/// <summary>
/// The built-in tabs of the application: the kinds, and the definitions a provider offers. Tables and views is offered for every provider, through
/// the provider's catalog (<see cref="ICatalogLoader"/>). The Sessions tab (kind <c>activity</c>) is offered for a provider with an activity view
/// (<see cref="ActivityMonitors"/>), through the activity loader (<see cref="IActivityLoader"/>). Transaction logs is offered for SQL Server,
/// through the transaction log loader (<see cref="ITransactionLogLoader"/>).
/// </summary>
internal static class BuiltInTabs
{
    /// <summary>The Tables and views tab: the tables and views of a connection.</summary>
    public static BuiltInTabKind TablesAndViews { get; } = new("tables-and-views", "Tables and views");

    /// <summary>The Sessions tab: the sessions on the server, what each runs and for how long. Offered only for a provider with an activity view.</summary>
    public static BuiltInTabKind Activity { get; } = new("activity", "Sessions");

    /// <summary>The Transaction logs tab: the size of each database's log, and truncating them. Offered for SQL Server only.</summary>
    public static BuiltInTabKind TransactionLogs { get; } = new("transaction-logs", "Transaction logs");

    /// <summary>The built-in tabs a provider offers, in the order the Open list shows them.</summary>
    /// <param name="provider">The provider of the connection.</param>
    /// <exception cref="ArgumentNullException"><paramref name="provider"/> is <c>null</c>.</exception>
    public static IReadOnlyList<BuiltInTabDefinition> For(ProviderInfo provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var tabs = new List<BuiltInTabDefinition>
        {
            new(
                TablesAndViews,
                "The tables and views of the connection.",
                context => new TablesAndViewsView(context)),
        };
        if (ActivityMonitors.Supports(provider))
        {
            tabs.Add(new BuiltInTabDefinition(
                Activity,
                "The sessions on the server: what they run and for how long.",
                context => new ActivityView(context)));
        }

        if (string.Equals(provider.InvariantName, KnownProviders.SqlServer.InvariantName, StringComparison.OrdinalIgnoreCase))
        {
            tabs.Add(new(TransactionLogs, "The size of each database's transaction log, and truncating them.",
                context => new TransactionLogsView(context)));
            tabs.Add(new(new("sql-server-access", "Logins and users"), "Manage server logins, database users, mappings and role memberships.",
                context => new SqlServerAccessView(context)));
        }
        else if (string.Equals(provider.InvariantName, KnownProviders.PostgreSql.InvariantName, StringComparison.OrdinalIgnoreCase))
        {
            tabs.Add(new(new("postgres-access", "Roles and users"), "Manage login and group roles, memberships and database access.",
                context => new PostgresAccessView(context)));
        }
        else if (string.Equals(provider.InvariantName, KnownProviders.Oracle.InvariantName, StringComparison.OrdinalIgnoreCase))
        {
            tabs.Add(new(new("oracle-access", "Users and roles"), "Manage users and role grants in the current container.",
                context => new OracleAccessView(context)));
        }

        return tabs;
    }
}
