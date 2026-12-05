using Shared.Tui;
using Terminal.Gui.Input;

namespace Dbx.Tui;

/// <summary>The window's commands. Each one is run by its key in the window, and by the command palette.</summary>
internal enum DbxAction
{
    Connections,
    NewQuery,
    CloseQuery,
    CloseConnection,
    PreviousQuery,
    NextQuery,
    PreviousConnection,
    NextConnection,
    SwitchPane,
    EditConfig,
    Quit,
}

/// <summary>What the commands depend on: whether a connection and a query tab are selected, and whether there is more than one of each to move between.</summary>
/// <param name="Connection">A connection is selected.</param>
/// <param name="Query">A query tab of the selected connection is selected.</param>
/// <param name="MoreConnections">More than one connection is open.</param>
/// <param name="MoreQueries">The selected connection has more than one query tab.</param>
internal readonly record struct CommandState(bool Connection, bool Query, bool MoreConnections, bool MoreQueries)
{
    /// <summary>The state of a workspace.</summary>
    /// <param name="workspace">The workspace.</param>
    public static CommandState Of(Workspace workspace) => new(
        workspace.SelectedConnectionTab is not null,
        workspace.SelectedQueryTab is not null,
        workspace.ConnectionTabs.Count > 1,
        workspace.SelectedConnectionTab is { } connection && connection.QueryTabs.Count > 1);
}

/// <summary>
/// One command of the window: its action, its name in the command palette, its key and the key's text, the text of its key hint (null when it is
/// not on the hints row), and when it is available.
/// </summary>
/// <param name="Action">The action.</param>
/// <param name="Name">The name in the command palette.</param>
/// <param name="Key">The key that runs the command.</param>
/// <param name="KeyText">The key's text, as the palette shows it.</param>
/// <param name="Hint">The hint's text on the hints row, or null.</param>
/// <param name="Available">Whether the command is available in a state.</param>
internal sealed record DbxCommand(
    DbxAction Action,
    string Name,
    Key Key,
    string KeyText,
    string? Hint,
    Func<CommandState, bool> Available);

/// <summary>
/// The key hints and the command palette of the window, as data from one table: a command's hint is on the hints row exactly when the
/// command is available, and the palette lists exactly the commands that are available. Pure.
/// </summary>
internal static class DbxHints
{
    /// <summary>The window's commands, in the order the hints row and the palette show them.</summary>
    public static IReadOnlyList<DbxCommand> Commands { get; } =
    [
        new(DbxAction.Connections, "Connections", Key.O.WithCtrl, "^O", "^O Connections", _ => true),
        new(DbxAction.NewQuery, "New query", Key.N.WithCtrl, "^N", "^N New", state => state.Connection),
        new(DbxAction.CloseQuery, "Close query", Key.W.WithCtrl, "^W", "^W Close", state => state.Query),
        new(DbxAction.CloseConnection, "Close connection", Key.W.WithAlt, "Alt+W", null, state => state.Connection),
        new(DbxAction.PreviousQuery, "Previous query", Key.PageUp.WithCtrl, "^PgUp", null, state => state.MoreQueries),
        new(DbxAction.NextQuery, "Next query", Key.PageDown.WithCtrl, "^PgDn", null, state => state.MoreQueries),
        new(DbxAction.PreviousConnection, "Previous connection", Key.PageUp.WithAlt, "Alt+PgUp", null, state => state.MoreConnections),
        new(DbxAction.NextConnection, "Next connection", Key.PageDown.WithAlt, "Alt+PgDn", null, state => state.MoreConnections),
        new(DbxAction.SwitchPane, "Switch pane", Key.F6, "F6", "F6 Pane", state => state.Connection),
        new(DbxAction.EditConfig, "Edit config", Key.F4, "F4", "F4 Config", _ => true),
        new(DbxAction.Quit, "Quit", Key.Q.WithCtrl, "^Q", null, _ => true),
    ];

    /// <summary>The right part of the hints row, which stays at the right edge: the palette's key, then the quit key.</summary>
    public static Hint Right { get; } = KeyHints.Join(CommandPalette.Hint, KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit"));

    /// <summary>The left part of the hints row in a state: the hints of the available commands, in order.</summary>
    /// <param name="state">The state.</param>
    public static Hint Left(CommandState state) => KeyHints.Join(
        Commands
            .Where(command => command.Hint is not null && command.Available(state))
            .Select(command => KeyHints.Bound(command.Key, command.Hint!))
            .ToArray());

    /// <summary>The commands for the command palette in a state: exactly the available commands, in order.</summary>
    /// <param name="state">The state.</param>
    public static IReadOnlyList<PaletteCommand> PaletteCommands(CommandState state) => Commands
        .Where(command => command.Available(state))
        .Select(command => new PaletteCommand(command.Name, command.Key, command.KeyText))
        .ToList();

    /// <summary>The command that a key runs, or null when no command has the key.</summary>
    /// <param name="key">The key.</param>
    public static DbxCommand? Find(Key key) => Commands.FirstOrDefault(command => command.Key == key);
}
