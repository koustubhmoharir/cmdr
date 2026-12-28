using Dbx.Tui;
using Shared.Tui;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;

namespace Dbx.Tests;

/// <summary>
/// The hints row and the command palette, built from the same table: the texts for each state, the palette's exact lists, and the rule that every
/// hinted key is in the palette.
/// </summary>
public sealed class DbxHintsTests
{
    private static readonly CommandState None = new(Connection: false, Query: false, Tab: false, BuiltIn: false, MoreConnections: false, MoreTabs: false);
    private static readonly CommandState ConnectionOnly = new(Connection: true, Query: false, Tab: false, BuiltIn: false, MoreConnections: false, MoreTabs: false);
    private static readonly CommandState WithQuery = new(Connection: true, Query: true, Tab: true, BuiltIn: false, MoreConnections: false, MoreTabs: false);

    [Fact]
    public void With_no_connection_the_hints_are_connections_only()
    {
        Assert.Equal("^O Connect", DbxHints.Left(None).Text);
    }

    [Fact]
    public void With_a_connection_and_a_query_the_hints_are_the_main_keys_and_fit_in_80_columns_with_the_right_part()
    {
        string left = DbxHints.Left(WithQuery).Text;

        Assert.Equal("^O Connect  ^N New  Alt+T Open  F5 Run  ^F Find", left);
        Assert.True(left.Length + 2 + DbxHints.Right.Text.Length <= 80);
    }

    [Fact]
    public void With_a_connection_and_no_query_the_new_and_open_hints_are_the_only_tab_hints()
    {
        Assert.Equal("^O Connect  ^N New  Alt+T Open", DbxHints.Left(ConnectionOnly).Text);
    }

    [Fact]
    public void The_modified_query_shows_the_save_hint_and_the_row_still_fits_in_80_columns()
    {
        var modified = new CommandState(Connection: true, Query: true, Tab: true, BuiltIn: false, MoreConnections: false, MoreTabs: false, Savable: true, HasText: true);

        string left = DbxHints.Left(modified).Text;

        Assert.Equal("^O Connect  ^N New  Alt+T Open  ^S Save  F5 Run  ^F Find", left);
        Assert.True(left.Length + 2 + DbxHints.Right.Text.Length <= 80);
    }

    [Fact]
    public void The_save_as_key_is_not_on_the_hints_row_but_is_in_the_palette_when_the_query_has_text()
    {
        var withText = new CommandState(Connection: true, Query: true, Tab: true, BuiltIn: false, MoreConnections: false, MoreTabs: false, HasText: true);

        Assert.DoesNotContain("Alt+S", DbxHints.Left(withText).Text, StringComparison.Ordinal);
        Assert.Contains(new PaletteCommand("Save as…", Key.S.WithAlt, "Alt+S"), DbxHints.PaletteCommands(withText));
        Assert.DoesNotContain("Save as…", Names(DbxHints.PaletteCommands(WithQuery)));
    }

    [Fact]
    public void The_save_query_key_is_available_only_when_the_query_is_modified()
    {
        var unchanged = new CommandState(Connection: true, Query: true, Tab: true, BuiltIn: false, MoreConnections: false, MoreTabs: false, HasText: true);

        Assert.DoesNotContain("Save query", Names(DbxHints.PaletteCommands(unchanged)));
        Assert.DoesNotContain("^S Save", DbxHints.Left(unchanged).Text, StringComparison.Ordinal);
        Assert.Contains("Save query", Names(DbxHints.PaletteCommands(unchanged with { Savable = true })));
    }

    [Fact]
    public void The_pane_and_config_commands_are_in_the_palette_and_not_on_the_hints_row()
    {
        Assert.DoesNotContain("F6 Pane", DbxHints.Left(ConnectionOnly).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("F4 Config", DbxHints.Left(None).Text, StringComparison.Ordinal);
        Assert.Contains("Switch pane", Names(DbxHints.PaletteCommands(ConnectionOnly)));
        Assert.Contains("Edit config", Names(DbxHints.PaletteCommands(None)));
    }

    [Fact]
    public void The_right_part_is_the_palette_key_then_the_quit_key()
    {
        Assert.Equal("^P Commands  ^Q Quit", DbxHints.Right.Text);
    }

    [Fact]
    public void Every_hint_is_a_click_target_for_its_key()
    {
        Hint left = DbxHints.Left(WithQuery);

        // The separators are plain text, so the targets are the keys in order.
        Assert.Equal([Key.O.WithCtrl, Key.N.WithCtrl, Key.T.WithAlt, Key.F5, Key.F.WithCtrl], left.Targets.Select(target => target.Key));
    }

    [Fact]
    public void The_palette_with_no_connection_lists_connections_edit_config_and_quit()
    {
        Assert.Equal(["Connection menu", "Connections", "Edit config", "Quit"], Names(DbxHints.PaletteCommands(None)));
    }

    [Fact]
    public void The_palette_with_a_connection_and_a_query_lists_the_commands_of_the_state()
    {
        Assert.Equal(
            ["Connection menu", "Connections", "New query", "Close tab", "Close connection", "Open…", "Switch pane", "Edit config", "Run", "Find", "Find next", "Find previous", "Complete", "Show definition", "Toggle comment", "Refresh schema", "Quit"],
            Names(DbxHints.PaletteCommands(WithQuery)));
    }

    [Fact]
    public void Ctrl_K_is_Toggle_comment_with_no_hint_and_it_is_listed_only_where_Complete_is()
    {
        Assert.Equal(DbxAction.ToggleComment, DbxHints.Find(Key.K.WithCtrl)?.Action);
        Assert.Null(DbxHints.Commands.Single(command => command.Action == DbxAction.ToggleComment).Hint);
        Assert.Contains(new PaletteCommand("Toggle comment", Key.K.WithCtrl, "^K"), DbxHints.PaletteCommands(WithQuery));
        Assert.DoesNotContain("Toggle comment", Names(DbxHints.PaletteCommands(None)));
        Assert.DoesNotContain("Toggle comment", Names(DbxHints.PaletteCommands(ConnectionOnly)));
    }

    [Fact]
    public void The_palette_lists_Refresh_schema_with_Alt_R_when_a_connection_is_selected_and_the_hints_row_does_not_show_it()
    {
        Assert.Contains(new PaletteCommand("Refresh schema", Key.R.WithAlt, "Alt+R"), DbxHints.PaletteCommands(ConnectionOnly));
        Assert.DoesNotContain("Refresh schema", Names(DbxHints.PaletteCommands(None)));
        Assert.DoesNotContain("Alt+R", DbxHints.Left(WithQuery).Text, StringComparison.Ordinal);
        Assert.Equal(DbxAction.RefreshSchema, DbxHints.Find(Key.R.WithAlt)?.Action);
    }

    [Fact]
    public void Alt_digits_find_the_numbered_tab_commands_and_the_palette_lists_only_the_tabs_there_are()
    {
        Assert.Equal(DbxAction.GoToTab1, DbxHints.Find(Key.D1.WithAlt)?.Action);
        Assert.Equal(DbxAction.GoToTab9, DbxHints.Find(Key.D9.WithAlt)?.Action);
        Assert.Null(DbxHints.Find(Key.D0.WithAlt));

        var two = new CommandState(Connection: true, Query: true, Tab: true, BuiltIn: false, MoreConnections: false, MoreTabs: true, TabCount: 2);
        IReadOnlyList<PaletteCommand> palette = DbxHints.PaletteCommands(two);
        Assert.Contains(new PaletteCommand("Tab 2", Key.D2.WithAlt, "Alt+2"), palette);
        Assert.Contains("Tab 1", Names(palette));
        Assert.DoesNotContain("Tab 3", Names(palette));
        Assert.DoesNotMatch(@"Alt\+[0-9]", DbxHints.Left(two).Text);
        Assert.Null(DbxHints.Commands.Single(command => command.Action == DbxAction.GoToTab1).Hint);
        Assert.DoesNotContain("Tab 1", Names(DbxHints.PaletteCommands(None)));
    }

    [Fact]
    public void The_palette_lists_the_movement_commands_only_when_there_is_something_to_move_between()
    {
        var more = new CommandState(Connection: true, Query: true, Tab: true, BuiltIn: false, MoreConnections: true, MoreTabs: true);

        IReadOnlyList<PaletteCommand> commands = DbxHints.PaletteCommands(more);

        Assert.Equal(
            ["Connection menu", "Connections", "New query", "Close tab", "Close connection", "Open…", "Previous tab", "Next tab", "Previous connection", "Next connection", "Switch pane", "Edit config", "Run", "Find", "Find next", "Find previous", "Complete", "Show definition", "Toggle comment", "Refresh schema", "Quit"],
            Names(commands));
        Assert.Equal(new PaletteCommand("Previous tab", Key.PageUp.WithCtrl, "^PgUp"), commands[6]);
        Assert.Equal(new PaletteCommand("Next connection", Key.PageDown.WithAlt, "Alt+PgDn"), commands[9]);
    }

    [Fact]
    public void Every_hinted_key_is_a_palette_command_in_every_state()
    {
        for (int bits = 0; bits < 512; bits++)
        {
            CommandState state = StateOf(bits);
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
        for (int bits = 0; bits < 512; bits++)
        {
            CommandState state = StateOf(bits);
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
        var running = new CommandState(Connection: true, Query: true, Tab: true, BuiltIn: false, MoreConnections: false, MoreTabs: false, Running: true);
        var idle = new CommandState(Connection: true, Query: true, Tab: true, BuiltIn: false, MoreConnections: false, MoreTabs: false);

        Assert.Contains("⇧F5 Cancel", DbxHints.Left(running).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("F5 Run", DbxHints.Left(running).Text, StringComparison.Ordinal);
        Assert.Contains("F5 Run", DbxHints.Left(idle).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Cancel", DbxHints.Left(idle).Text, StringComparison.Ordinal);
        Assert.Equal(["Connection menu", "Connections", "New query", "Close tab", "Close connection", "Open…", "Switch pane", "Edit config", "Cancel", "Find", "Find next", "Find previous", "Complete", "Show definition", "Toggle comment", "Refresh schema", "Quit"], Names(DbxHints.PaletteCommands(running)));
    }

    [Fact]
    public void With_the_results_pane_focused_its_hints_come_first_and_its_commands_are_in_the_palette()
    {
        var state = new CommandState(Connection: true, Query: true, Tab: true, BuiltIn: false, MoreConnections: false, MoreTabs: false, Results: true);

        Assert.StartsWith("Enter Value  ^C Copy  ^O Connect", DbxHints.Left(state).Text, StringComparison.Ordinal);
        Assert.Contains("Value", Names(DbxHints.PaletteCommands(state)));
        Assert.Contains("Copy", Names(DbxHints.PaletteCommands(state)));
        Assert.Contains("Previous result", Names(DbxHints.PaletteCommands(state)));
        Assert.DoesNotContain("Value", Names(DbxHints.PaletteCommands(new CommandState(true, true, true, false, false, false))));
    }

    [Fact]
    public void Every_command_key_and_alternate_is_different_except_Ctrl_Space_which_Complete_and_Select_column_share()
    {
        IEnumerable<Key> keys = DbxHints.Commands
            .Where(command => command.Key != Key.Space.WithCtrl)
            .SelectMany(command => new[] { command.Key }.Concat(command.Alternates ?? []));

        Assert.Equal(keys.Count(), keys.Distinct().Count());
        Assert.Equal(2, DbxHints.Commands.Count(command => command.Key == Key.Space.WithCtrl));
    }

    [Fact]
    public void In_every_state_at_most_one_command_of_a_key_is_available_so_one_key_runs_one_command()
    {
        for (int bits = 0; bits < 512; bits++)
        {
            CommandState state = StateOf(bits);
            IEnumerable<DbxCommand> available = DbxHints.Commands.Where(command => command.Available(state));

            Assert.Equal(available.Count(), available.Select(command => command.Key).Distinct().Count());
        }
    }

    [Fact]
    public void A_key_finds_its_command_and_an_unknown_key_finds_none()
    {
        Assert.Equal(DbxAction.CloseConnection, DbxHints.Find(Key.F4.WithCtrl.WithShift)?.Action);
        Assert.Equal(DbxAction.OpenQuery, DbxHints.Find(Key.T.WithAlt)?.Action);
        Assert.Equal(DbxAction.ConnectionMenu, DbxHints.Find(Key.D.WithAlt)?.Action);
        Assert.Null(DbxHints.Find(Key.F10));
        Assert.Null(DbxHints.Find(Key.P.WithCtrl));
        Assert.Equal(DbxAction.Save, DbxHints.Find(Key.S.WithCtrl)?.Action);
        Assert.Equal(DbxAction.SaveAs, DbxHints.Find(Key.S.WithAlt)?.Action);
        Assert.Null(DbxHints.Find(Key.Z.WithCtrl));
    }

    [Fact]
    public void Paging_and_bracket_keys_find_the_same_commands()
    {
        Assert.Equal(DbxAction.PreviousQuery, DbxHints.Find(new Key('[').WithCtrl)?.Action);
        Assert.Equal(DbxAction.NextQuery, DbxHints.Find(new Key(']').WithCtrl)?.Action);
        Assert.Equal(DbxAction.PreviousConnection, DbxHints.Find(new Key('[').WithCtrl.WithShift)?.Action);
        Assert.Equal(DbxAction.NextConnection, DbxHints.Find(new Key(']').WithCtrl.WithShift)?.Action);

        // Paging keys are the primary shortcuts.
        Assert.Equal(DbxAction.PreviousQuery, DbxHints.Find(Key.PageUp.WithCtrl)?.Action);
        Assert.Equal(DbxAction.NextQuery, DbxHints.Find(Key.PageDown.WithCtrl)?.Action);
        Assert.Equal(DbxAction.PreviousConnection, DbxHints.Find(Key.PageUp.WithAlt)?.Action);
        Assert.Equal(DbxAction.NextConnection, DbxHints.Find(Key.PageDown.WithAlt)?.Action);
    }

    [Fact]
    public void Only_the_canonical_tab_keys_are_in_the_palette()
    {
        IReadOnlyList<PaletteCommand> palette = DbxHints.PaletteCommands(new CommandState(true, true, true, false, true, true));

        Assert.Contains(palette, command => command.Key == Key.PageUp.WithCtrl && command.KeyText == "^PgUp");
        Assert.Contains(palette, command => command.Key == Key.PageDown.WithAlt && command.KeyText == "Alt+PgDn");
    }

    // The key a terminal sends for a kitty keyboard protocol sequence, as the fork's parser reads it (the same parser a terminal's input goes through).
    private static Key? Kitty(string sequence) => new AnsiKeyboardParser().IsKeyboard(sequence)?.GetKey(sequence);

    [Theory]
    [InlineData("\u001b[5;6~", "PreviousConnection")]
    [InlineData("\u001b[6;6~", "NextConnection")]
    [InlineData("\u001b[5;3~", "PreviousConnection")]
    [InlineData("\u001b[6;3~", "NextConnection")]
    [InlineData("\u001b[91;5u", "PreviousQuery")]
    [InlineData("\u001b[93;5u", "NextQuery")]
    [InlineData("\u001b[91;6u", "PreviousConnection")]
    [InlineData("\u001b[93;6u", "NextConnection")]
    [InlineData("\u001b[91:123;6u", "PreviousConnection")]
    [InlineData("\u001b[93:125;6u", "NextConnection")]
    [InlineData("\u001b[91:123;5u", "PreviousQuery")]
    [InlineData("\u001b[93:125;5u", "NextQuery")]
    [InlineData("\u001b[123;6u", "PreviousConnection")]
    [InlineData("\u001b[125;6u", "NextConnection")]
    [InlineData("\u001b[123;5u", "PreviousConnection")]
    [InlineData("\u001b[125;5u", "NextConnection")]
    public void Every_kitty_form_of_a_tab_chord_is_read_as_its_canonical_key(string sequence, string action)
    {
        Key key = Kitty(sequence) ?? throw new InvalidOperationException($"no key for {sequence}");

        Assert.Equal(action, DbxHints.Find(DbxHints.Canonical(key) ?? key)?.Action.ToString());
    }

    [Fact]
    public void Ctrl_plus_left_bracket_with_the_shift_flag_is_the_canonical_previous_connection_key()
    {
        // The probe's values: Ctrl+[ is 91 with the control bit, and Ctrl+Shift+[ adds the shift bit.
        Assert.Equal(new Key('[').WithCtrl, Kitty("\u001b[91;5u"));
        Assert.Equal(new Key('[').WithCtrl.WithShift, Kitty("\u001b[91;6u"));
        Assert.Equal(new Key('{').WithCtrl.WithShift, Kitty("\u001b[123;6u"));
        Assert.Equal(new Key('[').WithCtrl, DbxHints.Canonical(new Key('[').WithCtrl));
        Assert.Equal(new Key('[').WithCtrl.WithShift, DbxHints.Canonical(new Key('{').WithCtrl.WithShift));
    }

    [Fact]
    public void The_legacy_byte_of_ctrl_right_bracket_is_read_as_the_next_query_key()
    {
        // A legacy terminal sends Ctrl+] and Ctrl+Shift+] as the byte 0x1D, which the driver reads as Ctrl+5.
        Assert.Equal(new Key(']').WithCtrl, DbxHints.Canonical(Key.D5.WithCtrl));
        Assert.Equal(DbxAction.NextQuery, DbxHints.Find(DbxHints.Canonical(Key.D5.WithCtrl)!)?.Action);
    }

    [Fact]
    public void Escape_is_not_a_tab_chord_and_maps_to_nothing()
    {
        // Ctrl+[ is the Escape byte on a legacy terminal, so Escape must never switch tabs.
        Assert.Null(DbxHints.Canonical(Key.Esc));
        Assert.Null(DbxHints.Find(Key.Esc));
        Assert.Null(DbxHints.Canonical(Key.Esc.WithCtrl));
        Assert.Null(DbxHints.Canonical(Key.Esc.WithShift));
    }

    [Fact]
    public void Plain_brackets_and_chords_with_alt_or_other_keys_are_not_tab_chords()
    {
        Assert.Null(DbxHints.Canonical(new Key('[')));
        Assert.Null(DbxHints.Canonical(new Key(']')));
        Assert.Null(DbxHints.Canonical(new Key('[').WithAlt));
        Assert.Null(DbxHints.Canonical(new Key('[').WithCtrl.WithAlt));
        Assert.Null(DbxHints.Canonical(Key.D5.WithCtrl.WithShift));
        Assert.Null(DbxHints.Canonical(Key.D5));
        Assert.Null(DbxHints.Canonical(Key.Z.WithCtrl));
    }

    [Fact]
    public void The_state_of_a_workspace_follows_its_selection()
    {
        var workspace = new Dbx.Tui.Workspace();
        Assert.Equal(None, CommandState.Of(workspace));

        workspace.OpenConnection(WorkspaceTests.Spec("alpha"));
        Assert.Equal(WithQuery with { TabCount = 1 }, CommandState.Of(workspace));

        workspace.OpenConnection(WorkspaceTests.Spec("beta"));
        workspace.NewQuery();
        Assert.Equal(new CommandState(true, true, true, false, true, true, TabCount: 2), CommandState.Of(workspace));
    }

    [Fact]
    public void The_state_of_a_workspace_knows_whether_the_selected_query_is_modified_and_has_text()
    {
        var workspace = new Dbx.Tui.Workspace();
        workspace.OpenConnection(WorkspaceTests.Spec("alpha"));
        Assert.False(CommandState.Of(workspace).Savable);
        Assert.False(CommandState.Of(workspace).HasText);

        workspace.SelectedQueryTab!.Text = "select 1";

        Assert.True(CommandState.Of(workspace).Savable);
        Assert.True(CommandState.Of(workspace).HasText);
    }

    [Fact]
    public void With_a_result_set_shown_in_the_focused_pane_the_find_hint_is_on_the_row_and_the_other_grid_commands_are_not()
    {
        var grid = new CommandState(Connection: true, Query: true, Tab: true, BuiltIn: false, MoreConnections: false, MoreTabs: false, Results: true, Grid: true);

        Assert.Contains("^F Find", DbxHints.Left(grid).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("F3", DbxHints.Left(grid).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("^Space", DbxHints.Left(grid).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("^F Find", DbxHints.Left(new CommandState(true, true, true, false, false, false, Results: true)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_workspace_shows_a_grid_only_with_the_results_pane_focused_and_a_result_set_shown()
    {
        var workspace = new Dbx.Tui.Workspace();
        workspace.OpenConnection(WorkspaceTests.Spec("alpha"));
        workspace.NewQuery();

        Assert.False(CommandState.Of(workspace, running: false, results: true, grid: false).Grid);
        Assert.False(CommandState.Of(workspace, running: false, results: false, grid: true).Grid);
        Assert.True(CommandState.Of(workspace, running: false, results: true, grid: true).Grid);
    }

    [Fact]
    public void The_grid_commands_are_in_the_palette_with_their_keys_only_when_a_result_set_is_shown_in_the_focused_pane()
    {
        var grid = new CommandState(Connection: true, Query: true, Tab: true, BuiltIn: false, MoreConnections: false, MoreTabs: false, Results: true, Grid: true);
        var messages = new CommandState(Connection: true, Query: true, Tab: true, BuiltIn: false, MoreConnections: false, MoreTabs: false, Results: true);

        Assert.Contains(new PaletteCommand("Find", Key.F.WithCtrl, "^F"), DbxHints.PaletteCommands(grid));
        Assert.Contains(new PaletteCommand("Find next", Key.F3, "F3"), DbxHints.PaletteCommands(grid));
        Assert.Contains(new PaletteCommand("Find previous", Key.F3.WithShift, "Shift+F3"), DbxHints.PaletteCommands(grid));
        Assert.Contains(new PaletteCommand("Select column", Key.Space.WithCtrl, "^Space"), DbxHints.PaletteCommands(grid));
        Assert.Contains(new PaletteCommand("Select all columns", Key.A.WithCtrl, "^A"), DbxHints.PaletteCommands(grid));
        Assert.Contains(new PaletteCommand("Freeze columns", Key.F.WithAlt, "Alt+F"), DbxHints.PaletteCommands(grid));
        Assert.DoesNotContain("Find", Names(DbxHints.PaletteCommands(messages)));
        Assert.DoesNotContain("Select column", Names(DbxHints.PaletteCommands(messages)));
        Assert.DoesNotContain("Freeze columns", Names(DbxHints.PaletteCommands(messages)));
    }

    [Fact]
    public void The_grid_commands_have_keys_no_other_command_has_and_only_the_find_key_is_hinted()
    {
        IReadOnlyList<DbxCommand> grid = DbxHints.Commands.Where(command => command.Action is DbxAction.Find or DbxAction.FindNext
            or DbxAction.FindPrevious or DbxAction.SelectColumn or DbxAction.SelectAllColumns or DbxAction.FreezeColumns).ToList();

        Assert.Equal(6, grid.Count);
        // The find commands are also in the query editor, so only the column commands are results-only.
        Assert.All(grid.Where(command => command.Action is not (DbxAction.Find or DbxAction.FindNext or DbxAction.FindPrevious)), command => Assert.True(command.ResultsOnly));
        Assert.Equal(["^F Find"], grid.Where(command => command.Hint is not null).Select(command => command.Hint!));
        Assert.Equal(6, grid.Select(command => command.Key).Distinct().Count());
        // Select column shares Ctrl+Space with Complete, the one command of another key that is listed with it.
        Assert.All(grid, command => Assert.Equal(
            command.Key == Key.Space.WithCtrl ? 2 : 1,
            DbxHints.Commands.Count(other => other.Key == command.Key)));
    }

    [Fact]
    public void Ctrl_Space_is_Complete_for_the_window_and_Select_column_only_with_a_grid_shown_in_the_focused_pane()
    {
        var grid = new CommandState(Connection: true, Query: true, Tab: true, BuiltIn: false, MoreConnections: false, MoreTabs: false, Results: true, Grid: true);
        DbxCommand? found = DbxHints.Find(Key.Space.WithCtrl);

        Assert.Equal(DbxAction.Complete, found!.Action);
        Assert.True(found.Available(WithQuery));
        Assert.False(found.Available(grid));
        Assert.True(DbxHints.Commands.Single(command => command.Action == DbxAction.SelectColumn).Available(grid));
        Assert.False(DbxHints.Commands.Single(command => command.Action == DbxAction.SelectColumn).Available(WithQuery));
    }

    [Fact]
    public void With_a_built_in_tab_selected_Run_Save_Save_as_Complete_and_Switch_pane_are_unavailable()
    {
        var workspace = new Dbx.Tui.Workspace();
        workspace.OpenConnection(WorkspaceTests.Spec("alpha"));
        workspace.OpenBuiltInTab(BuiltInTabs.TablesAndViews);
        CommandState state = CommandState.Of(workspace);

        Assert.True(state.BuiltIn);
        Assert.False(state.Query);
        foreach (DbxAction action in new[] { DbxAction.Run, DbxAction.Save, DbxAction.SaveAs, DbxAction.Complete, DbxAction.ToggleComment, DbxAction.SwitchPane })
        {
            Assert.False(DbxHints.Commands.Single(command => command.Action == action).Available(state), action.ToString());
        }

        Assert.DoesNotContain("F5 Run", DbxHints.Left(state).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Run", Names(DbxHints.PaletteCommands(state)));
        Assert.DoesNotContain("Switch pane", Names(DbxHints.PaletteCommands(state)));
    }

    [Fact]
    public void Open_is_available_with_a_connection_and_no_tab_and_its_hint_is_Open()
    {
        Assert.Contains("Alt+T Open", DbxHints.Left(ConnectionOnly).Text, StringComparison.Ordinal);
        Assert.Contains("Open…", Names(DbxHints.PaletteCommands(ConnectionOnly)));
        Assert.DoesNotContain("Open…", Names(DbxHints.PaletteCommands(None)));
    }

    [Fact]
    public void Close_tab_is_available_with_a_built_in_tab_and_is_named_and_keyed_as_a_tab_close()
    {
        var builtIn = new CommandState(Connection: true, Query: false, Tab: true, BuiltIn: true, MoreConnections: false, MoreTabs: false);

        Assert.True(DbxHints.Commands.Single(command => command.Action == DbxAction.CloseQuery).Available(builtIn));
        Assert.Contains(new PaletteCommand("Close tab", Key.F4.WithCtrl, "^F4"), DbxHints.PaletteCommands(builtIn));
        Assert.DoesNotContain("Close query", Names(DbxHints.PaletteCommands(builtIn)));
    }

    // The state of the bits of a number: the six flags of the first version of the states, the two of the saved queries, and the built-in tab
    // (bit 256), which is selected in place of a query tab, so the query flag is off with it.
    private static CommandState StateOf(int bits)
    {
        bool builtIn = (bits & 256) != 0;
        bool query = (bits & 2) != 0 && !builtIn;
        return new(
            Connection: (bits & 1) != 0,
            Query: query,
            Tab: query || builtIn,
            BuiltIn: builtIn,
            MoreConnections: (bits & 4) != 0,
            MoreTabs: (bits & 8) != 0,
            Running: (bits & 16) != 0,
            Results: (bits & 32) != 0,
            Savable: (bits & 64) != 0,
            HasText: (bits & 128) != 0);
    }

    private static List<string> Names(IReadOnlyList<PaletteCommand> commands) => commands.Select(command => command.Name).ToList();
}
