using Dbx.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Dbx.Tests;

/// <summary>
/// The hints row and the command palette, built from the same table: the texts for each state, the palette's exact lists, and the rule that every
/// hinted key is in the palette.
/// </summary>
public sealed class DbxHintsTests
{
    private static readonly CommandState None = new(Connection: false, Query: false, MoreConnections: false, MoreQueries: false);
    private static readonly CommandState ConnectionOnly = new(Connection: true, Query: false, MoreConnections: false, MoreQueries: false);
    private static readonly CommandState WithQuery = new(Connection: true, Query: true, MoreConnections: false, MoreQueries: false);

    [Fact]
    public void With_no_connection_the_hints_are_connections_and_config()
    {
        Assert.Equal("^O Connections  F4 Config", DbxHints.Left(None).Text);
    }

    [Fact]
    public void With_a_connection_and_a_query_the_hints_are_the_main_keys()
    {
        Assert.Equal("^O Connections  ^N New  ^W Close  F6 Pane  F4 Config  F5 Run", DbxHints.Left(WithQuery).Text);
    }

    [Fact]
    public void With_a_connection_and_no_query_the_close_hint_is_not_shown()
    {
        Assert.Equal("^O Connections  ^N New  F6 Pane  F4 Config", DbxHints.Left(ConnectionOnly).Text);
    }

    [Fact]
    public void The_right_part_is_the_palette_key_then_the_quit_key()
    {
        Assert.Equal("^F1 Commands  ^Q Quit", DbxHints.Right.Text);
    }

    [Fact]
    public void Every_hint_is_a_click_target_for_its_key()
    {
        Hint left = DbxHints.Left(WithQuery);

        // The separators are plain text, so the targets are the keys in order.
        Assert.Equal([Key.O.WithCtrl, Key.N.WithCtrl, Key.W.WithCtrl, Key.F6, Key.F4, Key.F5], left.Targets.Select(target => target.Key));
    }

    [Fact]
    public void The_palette_with_no_connection_lists_connections_edit_config_and_quit()
    {
        Assert.Equal(["Connections", "Edit config", "Quit"], Names(DbxHints.PaletteCommands(None)));
    }

    [Fact]
    public void The_palette_with_a_connection_and_a_query_lists_the_commands_of_the_state()
    {
        Assert.Equal(
            ["Connections", "New query", "Close query", "Close connection", "Switch pane", "Edit config", "Run", "Quit"],
            Names(DbxHints.PaletteCommands(WithQuery)));
    }

    [Fact]
    public void The_palette_lists_the_movement_commands_only_when_there_is_something_to_move_between()
    {
        var more = new CommandState(Connection: true, Query: true, MoreConnections: true, MoreQueries: true);

        IReadOnlyList<PaletteCommand> commands = DbxHints.PaletteCommands(more);

        Assert.Equal(
            ["Connections", "New query", "Close query", "Close connection", "Previous query", "Next query", "Previous connection", "Next connection", "Switch pane", "Edit config", "Run", "Quit"],
            Names(commands));
        Assert.Equal(new PaletteCommand("Previous query", Key.PageUp.WithCtrl, "^PgUp"), commands[4]);
        Assert.Equal(new PaletteCommand("Next connection", Key.PageDown.WithAlt, "Alt+PgDn"), commands[7]);
    }

    [Fact]
    public void Every_hinted_key_is_a_palette_command_in_every_state()
    {
        for (int bits = 0; bits < 64; bits++)
        {
            var state = new CommandState(
                Connection: (bits & 1) != 0,
                Query: (bits & 2) != 0,
                MoreConnections: (bits & 4) != 0,
                MoreQueries: (bits & 8) != 0,
                Running: (bits & 16) != 0,
                Results: (bits & 32) != 0);
            IReadOnlyList<PaletteCommand> palette = DbxHints.PaletteCommands(state);

            foreach (HintTarget target in DbxHints.Left(state).Targets)
            {
                Assert.Contains(palette, command => command.Key == target.Key);
            }
        }
    }

    [Fact]
    public void A_hinted_command_is_available_exactly_when_its_hint_is_shown()
    {
        for (int bits = 0; bits < 64; bits++)
        {
            var state = new CommandState(
                Connection: (bits & 1) != 0,
                Query: (bits & 2) != 0,
                MoreConnections: (bits & 4) != 0,
                MoreQueries: (bits & 8) != 0,
                Running: (bits & 16) != 0,
                Results: (bits & 32) != 0);
            string hints = DbxHints.Left(state).Text;

            foreach (DbxCommand command in DbxHints.Commands.Where(command => command.Hint is not null))
            {
                Assert.Equal(command.Available(state), hints.Contains(command.Hint!, StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public void While_a_query_runs_the_hint_is_Cancel_and_otherwise_it_is_Run()
    {
        var running = new CommandState(Connection: true, Query: true, MoreConnections: false, MoreQueries: false, Running: true);
        var idle = new CommandState(Connection: true, Query: true, MoreConnections: false, MoreQueries: false);

        Assert.Contains("⇧F5 Cancel", DbxHints.Left(running).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("F5 Run", DbxHints.Left(running).Text, StringComparison.Ordinal);
        Assert.Contains("F5 Run", DbxHints.Left(idle).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Cancel", DbxHints.Left(idle).Text, StringComparison.Ordinal);
        Assert.Equal(["Connections", "New query", "Close query", "Close connection", "Switch pane", "Edit config", "Cancel", "Quit"], Names(DbxHints.PaletteCommands(running)));
    }

    [Fact]
    public void With_the_results_pane_focused_its_hints_come_first_and_its_commands_are_in_the_palette()
    {
        var state = new CommandState(Connection: true, Query: true, MoreConnections: false, MoreQueries: false, Results: true);

        Assert.StartsWith("Enter Value  ^C Copy  ^O Connections", DbxHints.Left(state).Text, StringComparison.Ordinal);
        Assert.Contains("Value", Names(DbxHints.PaletteCommands(state)));
        Assert.Contains("Copy", Names(DbxHints.PaletteCommands(state)));
        Assert.Contains("Previous result", Names(DbxHints.PaletteCommands(state)));
        Assert.DoesNotContain("Value", Names(DbxHints.PaletteCommands(new CommandState(true, true, false, false))));
    }

    [Fact]
    public void Every_command_key_is_different_so_one_key_runs_one_command()
    {
        IEnumerable<Key> keys = DbxHints.Commands.Select(command => command.Key);

        Assert.Equal(DbxHints.Commands.Count, keys.Distinct().Count());
    }

    [Fact]
    public void A_key_finds_its_command_and_an_unknown_key_finds_none()
    {
        Assert.Equal(DbxAction.CloseConnection, DbxHints.Find(Key.W.WithAlt)?.Action);
        Assert.Null(DbxHints.Find(Key.Z.WithCtrl));
    }

    [Fact]
    public void The_state_of_a_workspace_follows_its_selection()
    {
        var workspace = new Dbx.Tui.Workspace();
        Assert.Equal(None, CommandState.Of(workspace));

        workspace.OpenConnection(WorkspaceTests.Spec("alpha"));
        Assert.Equal(WithQuery, CommandState.Of(workspace));

        workspace.OpenConnection(WorkspaceTests.Spec("beta"));
        workspace.NewQuery();
        Assert.Equal(new CommandState(true, true, true, true), CommandState.Of(workspace));
    }

    private static List<string> Names(IReadOnlyList<PaletteCommand> commands) => commands.Select(command => command.Name).ToList();
}
