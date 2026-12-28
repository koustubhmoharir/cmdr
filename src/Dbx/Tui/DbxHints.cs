using System.Globalization;
using Shared.Tui;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;

namespace Dbx.Tui;

/// <summary>The window's commands. Each one is run by its key in the window, and by the command palette.</summary>
internal enum DbxAction
{
    Connections,
    ConnectionMenu,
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
    Find,
    FindNext,
    FindPrevious,
    Complete,
    ToggleComment,
    Definition,
    SelectColumn,
    SelectAllColumns,
    FreezeColumns,
    RefreshSchema,
    GoToTab1,
    GoToTab2,
    GoToTab3,
    GoToTab4,
    GoToTab5,
    GoToTab6,
    GoToTab7,
    GoToTab8,
    GoToTab9,
}

/// <summary>
/// What the commands depend on: whether a connection is selected, whether a tab of it is selected (a query tab, or a built-in tab), whether a
/// query tab is selected, whether a built-in tab is, whether there is more than one connection and more than one tab to move between, whether
/// the selected query tab's query runs, whether the results pane has the focus, whether the selected query tab is modified, and whether it has
/// text.
/// </summary>
/// <param name="Connection">A connection is selected.</param>
/// <param name="Query">A query tab of the selected connection is selected.</param>
/// <param name="Tab">A tab of the selected connection is selected: a query tab or a built-in tab.</param>
/// <param name="BuiltIn">A built-in tab of the selected connection is selected.</param>
/// <param name="MoreConnections">More than one connection is open.</param>
/// <param name="MoreTabs">The selected connection has more than one tab.</param>
/// <param name="Running">The selected query tab has a query running.</param>
/// <param name="Results">The results pane has the focus.</param>
/// <param name="Savable">The selected query tab can be saved: it has changes that are not saved, or it is a built-in query (saved as a copy).</param>
/// <param name="HasText">The selected query tab's text is not empty.</param>
/// <param name="Grid">The results pane has the focus and shows a result set (not Messages, not the placeholder): the grid's commands are available.</param>
/// <param name="TabCount">The number of tabs of the selected connection, query and built-in tabs alike; 0 with no connection selected.</param>
internal readonly record struct CommandState(
    bool Connection,
    bool Query,
    bool Tab,
    bool BuiltIn,
    bool MoreConnections,
    bool MoreTabs,
    bool Running = false,
    bool Results = false,
    bool Savable = false,
    bool HasText = false,
    bool Grid = false,
    int TabCount = 0)
{
    /// <summary>The state of a workspace, with no query running and the results pane not focused.</summary>
    /// <param name="workspace">The workspace.</param>
    public static CommandState Of(Workspace workspace) => Of(workspace, running: false, results: false);

    /// <summary>The state of a workspace.</summary>
    /// <param name="workspace">The workspace.</param>
    /// <param name="running">Whether the selected query tab has a query running.</param>
    /// <param name="results">Whether the results pane has the focus.</param>
    /// <param name="grid">Whether the results pane shows a result set. It counts only with the focus on the pane.</param>
    public static CommandState Of(Workspace workspace, bool running, bool results, bool grid = false) => new(
        workspace.SelectedConnectionTab is not null,
        workspace.SelectedQueryTab is not null,
        workspace.SelectedTab is not null,
        workspace.SelectedBuiltInTab is not null,
        workspace.ConnectionTabs.Count > 1,
        workspace.SelectedConnectionTab is { } connection && connection.Tabs.Count > 1,
        running,
        results,
        workspace.SelectedQueryTab is { } query && (query.IsModified || query.Source is QuerySource.BuiltIn),
        workspace.SelectedQueryTab is { } text && text.Text.Length > 0,
        results && grid,
        workspace.SelectedConnectionTab?.Tabs.Count ?? 0);
}

/// <summary>
/// One command of the window: its action, its name in the command palette, its key and the key's text, the text of its key hint (null when it is
/// not on the hints row), when it is available, whether it belongs to the results pane (the pane takes its key when it has the focus, and the
/// window does not take it), and its alternate keys, which also run it but are not shown in the palette.
/// </summary>
/// <param name="Action">The action.</param>
/// <param name="Name">The name in the command palette.</param>
/// <param name="Key">The key that runs the command, and that the palette raises.</param>
/// <param name="KeyText">The key's text, as the palette shows it.</param>
/// <param name="Hint">The hint's text on the hints row, or null.</param>
/// <param name="Available">Whether the command is available in a state.</param>
/// <param name="ResultsOnly">True for a command of the results pane.</param>
/// <param name="Alternates">Other keys that run the command, or null for none.</param>
internal sealed record DbxCommand(
    DbxAction Action,
    string Name,
    Key Key,
    string KeyText,
    string? Hint,
    Func<CommandState, bool> Available,
    bool ResultsOnly = false,
    IReadOnlyList<Key>? Alternates = null);

/// <summary>
/// The key hints and the command palette of the window, as data from one table: a command's hint is on the hints row exactly when the
/// command is available, and the palette lists exactly the commands that are available. Pure.
/// </summary>
/// <remarks>
/// The hints row is kept whole at 80 columns, with the right part: the commands of the query tab that are used most (new, queries, save, run)
/// are on it; the connections key stays. The pane switch (F6), the config edit (F4) and the close of a tab (^F4) are in the palette only,
/// which lists them with their keys. Their keys work as before. The numbered tabs (Alt+1 to Alt+9) are in the palette only too, and only for the
/// tabs the selected connection has.
/// </remarks>
internal static class DbxHints
{
    // The keys of the tab commands. A terminal may send a chord in more than one form (see Canonical), so these are the canonical keys the
    // commands are found by. They are declared before Commands, which is built from them.
    private static readonly Key PreviousQueryKey = new Key('[').WithCtrl;
    private static readonly Key NextQueryKey = new Key(']').WithCtrl;
    private static readonly Key PreviousConnectionKey = new Key('[').WithCtrl.WithShift;
    private static readonly Key NextConnectionKey = new Key(']').WithCtrl.WithShift;

    // The keys of the numbered tabs, Alt+1 to Alt+9: the tab of that number in the selected connection (see NumberedTabs).
    private static readonly Key[] TabNumberKeys =
    [
        Key.D1.WithAlt, Key.D2.WithAlt, Key.D3.WithAlt, Key.D4.WithAlt, Key.D5.WithAlt, Key.D6.WithAlt, Key.D7.WithAlt, Key.D8.WithAlt, Key.D9.WithAlt,
    ];

    /// <summary>The window's commands, in the order the hints row and the palette show them.</summary>
    public static IReadOnlyList<DbxCommand> Commands { get; } =
    [
        new(DbxAction.ConnectionMenu, "Connection menu", Key.D.WithAlt, "Alt+D", null, _ => true),
        new(DbxAction.Connections, "Connections", Key.O.WithCtrl, "^O", "^O Connect", _ => true),
        new(DbxAction.NewQuery, "New query", Key.N.WithCtrl, "^N", "^N New", state => state.Connection),
        new(DbxAction.CloseQuery, "Close tab", Key.F4.WithCtrl, "^F4", null, state => state.Tab),
        new(DbxAction.CloseConnection, "Close connection", Key.F4.WithCtrl.WithShift, "^Shift+F4", null, state => state.Connection),
        new(DbxAction.OpenQuery, "Open…", Key.T.WithAlt, "Alt+T", "Alt+T Open", state => state.Connection),
        new(DbxAction.Save, "Save query", Key.S.WithCtrl, "^S", "^S Save", state => state.Query && state.Savable),
        new(DbxAction.SaveAs, "Save as…", Key.S.WithAlt, "Alt+S", null, state => state.Query && state.HasText),
        new(DbxAction.PreviousQuery, "Previous tab", Key.PageUp.WithCtrl, "^PgUp", null, state => state.MoreTabs, Alternates: [PreviousQueryKey]),
        new(DbxAction.NextQuery, "Next tab", Key.PageDown.WithCtrl, "^PgDn", null, state => state.MoreTabs, Alternates: [NextQueryKey]),
        new(DbxAction.PreviousConnection, "Previous connection", Key.PageUp.WithAlt, "Alt+PgUp", null, state => state.MoreConnections, Alternates: [PreviousConnectionKey, Key.PageUp.WithCtrl.WithShift]),
        new(DbxAction.NextConnection, "Next connection", Key.PageDown.WithAlt, "Alt+PgDn", null, state => state.MoreConnections, Alternates: [NextConnectionKey, Key.PageDown.WithCtrl.WithShift]),
        .. NumberedTabs(),
        new(DbxAction.SwitchPane, "Switch pane", Key.F6, "F6", null, state => state.Connection && !state.BuiltIn),
        new(DbxAction.EditConfig, "Edit config", Key.F4, "F4", null, _ => true),
        new(DbxAction.Run, "Run", Key.F5, "F5", "F5 Run", state => state.Query && !state.Running),
        new(DbxAction.Cancel, "Cancel", Key.F5.WithShift, "Shift+F5", "⇧F5 Cancel", state => state.Query && state.Running),
        new(DbxAction.Value, "Value", Key.Enter, "Enter", "Enter Value", state => state.Results, ResultsOnly: true),
        new(DbxAction.Copy, "Copy", Key.C.WithCtrl, "^C", "^C Copy", state => state.Results, ResultsOnly: true),
        new(DbxAction.Find, "Find", Key.F.WithCtrl, "^F", "^F Find", Searchable),
        new(DbxAction.FindNext, "Find next", Key.F3, "F3", null, Searchable),
        new(DbxAction.FindPrevious, "Find previous", Key.F3.WithShift, "Shift+F3", null, Searchable),
        // Ctrl+Space is also Select column, of the results pane. The two are never available together: Complete is available when the results pane
        // has no focus, and Select column only with it focused. Complete comes first, so the window, which finds a key's command with Find, gets it.
        new(DbxAction.Complete, "Complete", Key.Space.WithCtrl, "^Space", null, state => state.Query && !state.Results),
        new(DbxAction.Definition, "Show definition", Key.F12, "F12", null, state => state.Query && !state.Results),
        new(DbxAction.ToggleComment, "Toggle comment", Key.K.WithCtrl, "^K", null, state => state.Query && !state.Results),
        new(DbxAction.SelectColumn, "Select column", Key.Space.WithCtrl, "^Space", null, state => state.Grid, ResultsOnly: true),
        new(DbxAction.SelectAllColumns, "Select all columns", Key.A.WithCtrl, "^A", null, state => state.Grid, ResultsOnly: true),
        new(DbxAction.FreezeColumns, "Freeze columns", Key.F.WithAlt, "Alt+F", null, state => state.Grid, ResultsOnly: true),
        new(DbxAction.PreviousResult, "Previous result", Key.CursorLeft.WithAlt, "Alt+Left", null, state => state.Results, ResultsOnly: true),
        new(DbxAction.NextResult, "Next result", Key.CursorRight.WithAlt, "Alt+Right", null, state => state.Results, ResultsOnly: true),
        new(DbxAction.RefreshSchema, "Refresh schema", Key.R.WithAlt, "Alt+R", null, state => state.Connection),
        new(DbxAction.Quit, "Quit", Key.Q.WithCtrl, "^Q", null, _ => true),
    ];

    // Alt+1 to Alt+9: the tab of that number in the selected connection's tab bar, when the connection has that many tabs. They are in the
    // palette only, not on the hints row.
    private static IEnumerable<DbxCommand> NumberedTabs() => Enumerable.Range(0, TabNumberKeys.Length).Select(index => new DbxCommand(
        DbxAction.GoToTab1 + index,
        "Tab " + (index + 1).ToString(CultureInfo.InvariantCulture),
        TabNumberKeys[index],
        "Alt+" + (index + 1).ToString(CultureInfo.InvariantCulture),
        null,
        state => state.TabCount > index));

    // The search commands are available in the results pane with a result set shown (its grid's search), and in the query editor with a query tab
    // selected (the search of its text). The results pane takes its own keys (see ResultsPane), so the window takes them only in the editor.
    private static bool Searchable(CommandState state) => state.Grid || (state.Query && !state.Results);

    /// <summary>The right part of the hints row, which stays at the right edge: the palette's key, then the quit key.</summary>
    public static Hint Right { get; } = KeyHints.Join(CommandPalette.Hint, KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit"));

    /// <summary>
    /// The left part of the hints row in a state: the hints of the available commands, in order. When the results pane has the focus, its
    /// commands, Find among them, come first, so that they stay on the row when the row is too narrow for all of them.
    /// </summary>
    /// <param name="state">The state.</param>
    public static Hint Left(CommandState state) => KeyHints.Join(
        Commands
            .Where(command => command.Hint is not null && command.Available(state))
            .OrderBy(command => command.ResultsOnly || (state.Results && command.Action == DbxAction.Find) ? 0 : 1)
            .Select(command => KeyHints.Bound(command.Key, command.Hint!))
            .ToArray());

    /// <summary>The commands for the command palette in a state: exactly the available commands, in order.</summary>
    /// <param name="state">The state.</param>
    public static IReadOnlyList<PaletteCommand> PaletteCommands(CommandState state) => Commands
        .Where(command => command.Available(state))
        .Select(command => new PaletteCommand(command.Name, command.Key, command.KeyText))
        .ToList();

    /// <summary>The command that a key runs, by its key or one of its alternate keys, or null when no command has the key.</summary>
    /// <param name="key">The key, in its canonical form (see <see cref="Canonical"/>).</param>
    public static DbxCommand? Find(Key key) => Commands.FirstOrDefault(command => command.Key == key || command.Alternates?.Contains(key) == true);

    /// <summary>
    /// The canonical key of a tab chord, in the form a terminal sends it, or null when the key is not one of the four chords: Ctrl+[ and Ctrl+]
    /// (previous and next query tab), and Ctrl+Shift+[ and Ctrl+Shift+] (previous and next connection). Pure.
    /// </summary>
    /// <remarks>
    /// The forms that are read as a chord: Ctrl+[ with the shift flag (Ctrl+Shift+[), and Ctrl+{ or Ctrl+} whether or not the shift flag is
    /// reported, since a terminal that reports the shifted character sends the chord that way. The legacy byte 0x1D is Ctrl+] (and Ctrl+Shift+]),
    /// which the driver reads as Ctrl+5 without the shift flag; it is read as Ctrl+] here, so on a legacy terminal Ctrl+Shift+] moves to the next
    /// query tab. Ctrl+[ is the Escape byte on a legacy terminal, so it cannot be told from Escape there: Escape is not a chord and never switches
    /// tabs. A key with Alt is not a chord.
    /// </remarks>
    /// <param name="key">The key the terminal sent.</param>
    /// <returns>The canonical key, or null when the key is not a chord.</returns>
    public static Key? Canonical(Key key)
    {
        if (!key.IsCtrl || key.IsAlt)
        {
            return null;
        }

        bool shift = key.IsShift;
        return (key.KeyCode & KeyCode.CharMask) switch
        {
            (KeyCode)'[' => shift ? PreviousConnectionKey : PreviousQueryKey,
            (KeyCode)'{' => PreviousConnectionKey,
            (KeyCode)']' => shift ? NextConnectionKey : NextQueryKey,
            (KeyCode)'}' => NextConnectionKey,
            (KeyCode)'5' when !shift => NextQueryKey,
            _ => null,
        };
    }
}
