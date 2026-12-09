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

/// <summary>What the view of a built-in tab is made with: the running application, and the connection tab the view is for.</summary>
/// <param name="App">The running application.</param>
/// <param name="Connection">The connection tab that holds the built-in tab.</param>
internal sealed record BuiltInTabContext(IApplication App, ConnectionTab Connection);

/// <summary>
/// A built-in tab that a provider offers: its kind, its description, and the factory of its view, which is made for each tab that is opened.
/// </summary>
/// <param name="Kind">The kind of the tab.</param>
/// <param name="Description">What the tab shows, in a few words.</param>
/// <param name="Create">Makes the view of a tab of the kind in its connection.</param>
internal sealed record BuiltInTabDefinition(BuiltInTabKind Kind, string Description, Func<BuiltInTabContext, BuiltInTabView> Create);

/// <summary>
/// The built-in tabs of the application: the kinds, and the definitions a provider offers. Tables and views is offered for every provider. Its
/// view is a placeholder until the provider's catalog of objects is there to read.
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
                _ => new PlaceholderTabView("Tables and views is not implemented yet.")),
        ];
    }
}

/// <summary>The view of a built-in tab that is not implemented yet: its text, centred in the tab.</summary>
internal sealed class PlaceholderTabView : BuiltInTabView
{
    /// <summary>Creates the view with its text.</summary>
    /// <param name="text">The text to centre.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <c>null</c>.</exception>
    public PlaceholderTabView(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Add(new CenteredText(text) { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() });
    }
}
