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

    /// <summary>Loads the view's data again. The window calls it for Alt+R while the tab is selected; the view does nothing by default.</summary>
    public virtual void RefreshData()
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
internal sealed record BuiltInTabContext(
    IApplication App,
    ConnectionTab Connection,
    ICatalogLoader Catalog,
    Action<string> Copy,
    Action<string> ShowMessage,
    Action<string, string> OpenQuery);

/// <summary>
/// A built-in tab that a provider offers: its kind, its description, and the factory of its view, which is made for each tab that is opened.
/// </summary>
/// <param name="Kind">The kind of the tab.</param>
/// <param name="Description">What the tab shows, in a few words.</param>
/// <param name="Create">Makes the view of a tab of the kind in its connection.</param>
internal sealed record BuiltInTabDefinition(BuiltInTabKind Kind, string Description, Func<BuiltInTabContext, BuiltInTabView> Create);

/// <summary>
/// The built-in tabs of the application: the kinds, and the definitions a provider offers. Tables and views is offered for every provider, through
/// the provider's catalog (<see cref="ICatalogLoader"/>).
/// </summary>
internal static class BuiltInTabs
{
    /// <summary>The Tables and views tab: the tables and views of a connection.</summary>
    public static BuiltInTabKind TablesAndViews { get; } = new("tables-and-views", "Tables and views");

    /// <summary>The built-in tabs a provider offers, in the order the Open list shows them.</summary>
    /// <param name="provider">The provider of the connection.</param>
    /// <exception cref="ArgumentNullException"><paramref name="provider"/> is <c>null</c>.</exception>
    public static IReadOnlyList<BuiltInTabDefinition> For(ProviderInfo provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return
        [
            new BuiltInTabDefinition(
                TablesAndViews,
                "The tables and views of the connection.",
                context => new TablesAndViewsView(context)),
        ];
    }
}
