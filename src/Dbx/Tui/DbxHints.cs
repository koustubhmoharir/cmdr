using Shared.Tui;
using Terminal.Gui.Input;

namespace Dbx.Tui;

/// <summary>The window's commands. Each one is run by its key in the window, and by the command palette.</summary>
internal enum DbxAction
{
    Connections,
    NewQuery,
    CloseQuery,
    Run,
    Cancel,
    CloseConnection,
    PreviousQuery,
    NextQuery,
    PreviousConnection,
    NextConnection,
    SwitchPane,
    EditConfig,
    Value,
    Copy,
    PreviousResult,
    NextResult,
    Quit,
    OpenQuery,
    Save,
    SaveAs,
}

/// <summary>
/// What the commands depend on: whether a connection and a query tab are selected, whether there is more than one of each to move between,
/// whether the selected query tab's query runs, whether the results pane has the focus, whether the selected query tab is modified, and whether
/// it has text.
/// </summary>
/// <param name="Connection">A connection is selected.</param>
/// <param name="Query">A query tab of the selected connection is selected.</param>
/// <param name="MoreConnections">More than one connection is open.</param>
/// <param name="MoreQueries">The selected connection has more than one query tab.</param>
/// <param name="Running">The selected query tab has a query running.</param>
/// <param name="Results">The results pane has the focus.</param>
/// <param name="Savable">The selected query tab can be saved: it has changes that are not saved, or it is a built-in query (saved as a copy).</param>
/// <param name="HasText">The selected query tab's text is not empty.</param>
internal readonly record struct CommandState(
    bool Connection,
    bool Query,
    bool MoreConnections,
    bool MoreQueries,
    bool Running = false,
    bool Results = false,
    bool Savable = false,
    bool HasText = false)
{
    /// <summary>The state of a workspace, with no query running and the results pane not focused.</summary>
    /// <param name="workspace">The workspace.</param>
    public static CommandState Of(Workspace workspace) => Of(workspace, running: false, results: false);

    /// <summary>The state of a workspace.</summary>
    /// <param name="workspace">The workspace.</param>
    /// <param name="running">Whether the selected query tab has a query running.</param>
    /// <param name="results">Whether the results pane has the focus.</param>
    public static CommandState Of(Workspace workspace, bool running, bool results) => new(
        workspace.SelectedConnectionTab is not null,
        workspace.SelectedQueryTab is not null,
        workspace.ConnectionTabs.Count > 1,
        workspace.SelectedConnectionTab is { } connection && connection.QueryTabs.Count > 1,
        running,
        results,
        workspace.SelectedQueryTab is { } query && (query.IsModified || query.Source is QuerySource.BuiltIn),
        workspace.SelectedQueryTab is { } text && text.Text.Length > 0);
}

/// <summary>
/// One command of the window: its action, its name in the command palette, its key and the key's text, the text of its key hint (null when it is
/// not on the hints row), when it is available, and whether it belongs to the results pane (the pane takes its key when it has the focus, and the
/// window does not take it).
/// </summary>
/// <param name="Action">The action.</param>
/// <param name="Name">The name in the command palette.</param>
/// <param name="Key">The key that runs the command.</param>
/// <param name="KeyText">The key's text, as the palette shows it.</param>
/// <param name="Hint">The hint's text on the hints row, or null.</param>
/// <param name="Available">Whether the command is available in a state.</param>
/// <param name="ResultsOnly">True for a command of the results pane.</param>
internal sealed record DbxCommand(
    DbxAction Action,
    string Name,
    Key Key,
    string KeyText,
    string? Hint,
    Func<CommandState, bool> Available,
    bool ResultsOnly = false);

/// <summary>
/// The key hints and the command palette of the window, as data from one table: a command's hint is on the hints row exactly when the
/// command is available, and the palette lists exactly the commands that are available. Pure.
/// </summary>
/// <remarks>
/// The hints row is kept whole at 80 columns, with the right part: the commands of the query tab that are used most (new, queries, save, run)
/// are on it; the connections key stays. The pane switch (F6), the config edit (F4) and the close of a query tab (^W) are in the palette only,
/// which lists them with their keys. Their keys work as before.
/// </remarks>
internal static class DbxHints
{
    /// <summary>The window's commands, in the order the hints row and the palette show them.</summary>
    public static IReadOnlyList<DbxCommand> Commands { get; } =
    [
        new(DbxAction.Connections, "Connections", Key.O.WithCtrl, "^O", "^O Connections", _ => true),
        new(DbxAction.NewQuery, "New query", Key.N.WithCtrl, "^N", "^N New", state => state.Connection),
        new(DbxAction.CloseQuery, "Close query", Key.W.WithCtrl, "^W", null, state => state.Query),
        new(DbxAction.CloseConnection, "Close connection", Key.W.WithAlt, "Alt+W", null, state => state.Connection),
        new(DbxAction.OpenQuery, "Open query", Key.P.WithCtrl, "^P", "^P Queries", state => state.Query),
        new(DbxAction.Save, "Save query", Key.S.WithCtrl, "^S", "^S Save", state => state.Query && state.Savable),
        new(DbxAction.SaveAs, "Save as…", Key.S.WithAlt, "Alt+S", null, state => state.Query && state.HasText),
        new(DbxAction.PreviousQuery, "Previous query", Key.PageUp.WithCtrl, "^PgUp", null, state => state.MoreQueries),
        new(DbxAction.NextQuery, "Next query", Key.PageDown.WithCtrl, "^PgDn", null, state => state.MoreQueries),
        new(DbxAction.PreviousConnection, "Previous connection", Key.PageUp.WithAlt, "Alt+PgUp", null, state => state.MoreConnections),
        new(DbxAction.NextConnection, "Next connection", Key.PageDown.WithAlt, "Alt+PgDn", null, state => state.MoreConnections),
        new(DbxAction.SwitchPane, "Switch pane", Key.F6, "F6", null, state => state.Connection),
        new(DbxAction.EditConfig, "Edit config", Key.F4, "F4", null, _ => true),
        new(DbxAction.Run, "Run", Key.F5, "F5", "F5 Run", state => state.Query && !state.Running),
        new(DbxAction.Cancel, "Cancel", Key.F5.WithShift, "Shift+F5", "⇧F5 Cancel", state => state.Query && state.Running),
        new(DbxAction.Value, "Value", Key.Enter, "Enter", "Enter Value", state => state.Results, ResultsOnly: true),
        new(DbxAction.Copy, "Copy", Key.C.WithCtrl, "^C", "^C Copy", state => state.Results, ResultsOnly: true),
        new(DbxAction.PreviousResult, "Previous result", Key.CursorLeft.WithAlt, "Alt+Left", null, state => state.Results, ResultsOnly: true),
        new(DbxAction.NextResult, "Next result", Key.CursorRight.WithAlt, "Alt+Right", null, state => state.Results, ResultsOnly: true),
        new(DbxAction.Quit, "Quit", Key.Q.WithCtrl, "^Q", null, _ => true),
    ];

    /// <summary>The right part of the hints row, which stays at the right edge: the palette's key, then the quit key.</summary>
    public static Hint Right { get; } = KeyHints.Join(CommandPalette.Hint, KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit"));

    /// <summary>
    /// The left part of the hints row in a state: the hints of the available commands, in order. When the results pane has the focus, its
    /// commands come first, so that they stay on the row when the row is too narrow for all of them.
    /// </summary>
    /// <param name="state">The state.</param>
    public static Hint Left(CommandState state) => KeyHints.Join(
        Commands
            .Where(command => command.Hint is not null && command.Available(state))
            .OrderBy(command => command.ResultsOnly ? 0 : 1)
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
