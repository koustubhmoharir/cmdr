using Cmdr.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Cmdr.Tests;

/// <summary>
/// The command palette's commands and the hint bar, built from one <see cref="ActionState"/>: every key the bar shows is a palette command,
/// and the conditional entries appear only under their condition. Pure.
/// </summary>
public sealed class PaletteCommandsTests
{
    private const string RunCommandRowCopy = "c Copy command";

    /// <summary>The states the bar and the palette are checked in: each pane and row kind, in both modes, with and without the conditions.</summary>
    private static IReadOnlyList<ActionState> States { get; } =
    [
        // Run mode: a command row with environment scripts, Enter starts it, unsaved changes.
        new ActionState(false, CopyPane.List, RowKind.Command, "Start", true, RunCommandRowCopy, true, false),
        // Run mode: a group row whose sequence runs, so Enter kills.
        new ActionState(false, CopyPane.List, RowKind.Group, "Kill", false, null, false, false),
        // Run mode: the info pane with a shown command and a selection.
        new ActionState(false, CopyPane.Details, RowKind.Command, "Start", true, "c Copy selection", false, false),
        // Run mode: the output pane with a shown command, no selection, no line to copy.
        new ActionState(false, CopyPane.Output, RowKind.Command, null, false, null, false, false),
        // Run mode: the info pane with a group header focused, which shows no command.
        new ActionState(false, CopyPane.Details, RowKind.Group, null, false, null, false, false),
        // Run mode: the list on a file row.
        new ActionState(false, CopyPane.List, RowKind.File, null, false, null, false, false),
        // Run mode: nothing focused.
        new ActionState(false, CopyPane.None, RowKind.None, null, false, null, false, false),
        // Edit mode: a group row, with a copy and unsaved changes.
        new ActionState(true, CopyPane.List, RowKind.Group, null, false, RunCommandRowCopy, true, false),
        // Edit mode: a command row in the list.
        new ActionState(true, CopyPane.List, RowKind.Command, null, false, RunCommandRowCopy, false, false),
        // Edit mode: the opened file's row, whose settings Enter edits.
        new ActionState(true, CopyPane.List, RowKind.File, null, false, null, false, true),
        // Edit mode: a base file's row.
        new ActionState(true, CopyPane.List, RowKind.File, null, false, null, false, false),
        // Edit mode: the output pane with a shown command and a line to copy.
        new ActionState(true, CopyPane.Output, RowKind.Command, null, false, "c Copy line", false, false),
        // Edit mode: nothing focused.
        new ActionState(true, CopyPane.None, RowKind.None, null, false, null, false, false),
    ];

    [Fact]
    public void Every_key_the_left_hint_shows_is_a_palette_command_key()
    {
        foreach (ActionState state in States)
        {
            IReadOnlyList<PaletteCommand> commands = PaletteCommands.Build(state);

            foreach (Key key in KeysOf(PaletteCommands.HintLeft(state)))
            {
                Assert.True(HasKey(commands, key), $"{state}: the bar shows {key}, which the palette does not list");
            }
        }
    }

    [Fact]
    public void Every_key_of_the_right_hint_except_the_palette_key_is_a_palette_command_key()
    {
        foreach (ActionState state in States)
        {
            IReadOnlyList<PaletteCommand> commands = PaletteCommands.Build(state);

            // The palette's own key opens the palette, so it is not one of its commands.
            foreach (Key key in KeysOf(PaletteCommands.HintRight).Where(key => key != CommandPalette.OpenKey))
            {
                Assert.True(HasKey(commands, key), $"{state}: the right hint shows {key}, which the palette does not list");
            }
        }
    }

    [Fact]
    public void Every_palette_command_names_a_name_and_a_key_text()
    {
        foreach (ActionState state in States)
        {
            foreach (PaletteCommand command in PaletteCommands.Build(state))
            {
                Assert.False(string.IsNullOrWhiteSpace(command.Name), $"{state}: a command has no name");
                Assert.False(string.IsNullOrWhiteSpace(command.KeyText), $"{state}: {command.Name} has no key text");
            }
        }
    }

    [Fact]
    public void The_right_hint_reads_the_palette_key_and_the_quit_key_after_two_spaces()
    {
        Assert.Equal("  ^F1 Commands  ^Q Quit", PaletteCommands.HintRight.Text);
    }

    [Fact]
    public void Run_mode_lists_Stop_and_Restart_on_a_command_row_and_Toggle_log_and_Mark()
    {
        var state = new ActionState(false, CopyPane.List, RowKind.Command, "Start", false, RunCommandRowCopy, false, false);

        IReadOnlyList<string> names = Names(PaletteCommands.Build(state));

        Assert.Equal(
            new[] { "Start", "Stop", "Restart", "Mark", "Mark all", "Toggle log", "Clear output", "Copy command", "Maximize output", "Edit mode", "Edit config", "Find", "Find next", "Find previous", "Next pane", "Previous pane", "Quit" },
            names);
    }

    [Fact]
    public void Run_mode_lists_Toggle_fold_on_a_group_row_and_not_Mark_or_Toggle_log()
    {
        var state = new ActionState(false, CopyPane.List, RowKind.Group, "Kill", false, null, false, false);

        IReadOnlyList<string> names = Names(PaletteCommands.Build(state));

        Assert.Contains("Toggle fold", names);
        Assert.DoesNotContain("Mark", names);
        Assert.DoesNotContain("Toggle log", names);
        Assert.Equal("Kill", names[0]);
    }

    [Fact]
    public void Run_mode_lists_the_info_pane_command_keys_without_Mark_or_Mark_all()
    {
        var state = new ActionState(false, CopyPane.Details, RowKind.Command, "Start", false, "c Copy selection", false, false);

        IReadOnlyList<string> names = Names(PaletteCommands.Build(state));

        Assert.Contains("Stop", names);
        Assert.Contains("Restart", names);
        Assert.Contains("Toggle log", names);
        Assert.DoesNotContain("Mark", names);
        Assert.DoesNotContain("Mark all", names);
        Assert.DoesNotContain("Toggle fold", names);
    }

    [Fact]
    public void Run_mode_lists_no_command_keys_with_nothing_focused()
    {
        var state = new ActionState(false, CopyPane.None, RowKind.None, null, false, null, false, false);

        IReadOnlyList<string> names = Names(PaletteCommands.Build(state));

        Assert.DoesNotContain("Stop", names);
        Assert.DoesNotContain("Restart", names);
        Assert.DoesNotContain("Clear output", names);
        Assert.DoesNotContain("Copy command", names);
        Assert.DoesNotContain("Start", names);
        Assert.Equal(new[] { "Maximize output", "Edit mode", "Edit config", "Find", "Find next", "Find previous", "Next pane", "Previous pane", "Quit" }, names);
    }

    [Fact]
    public void Enter_is_listed_as_Start_or_Kill_only_when_it_does_something()
    {
        Assert.Contains("Kill", Names(PaletteCommands.Build(new ActionState(false, CopyPane.List, RowKind.Group, "Kill", false, null, false, false))));
        Assert.DoesNotContain(
            "Start",
            Names(PaletteCommands.Build(new ActionState(false, CopyPane.List, RowKind.Group, null, false, null, false, false))));
    }

    [Fact]
    public void Env_scripts_entry_is_listed_only_with_environment_scripts_on_a_command_pane()
    {
        var withScripts = new ActionState(false, CopyPane.List, RowKind.Command, null, true, null, false, false);
        var withoutScripts = withScripts with { EnvScripts = false };
        var noCommandKeys = new ActionState(false, CopyPane.List, RowKind.File, null, true, null, false, false);

        Assert.Contains("Run environment scripts again", Names(PaletteCommands.Build(withScripts)));
        Assert.DoesNotContain("Run environment scripts again", Names(PaletteCommands.Build(withoutScripts)));
        Assert.DoesNotContain("Run environment scripts again", Names(PaletteCommands.Build(noCommandKeys)));
    }

    [Fact]
    public void Save_is_listed_in_run_mode_only_with_unsaved_changes()
    {
        Assert.Contains("Save", Names(PaletteCommands.Build(new ActionState(false, CopyPane.None, RowKind.None, null, false, null, true, false))));
        Assert.DoesNotContain("Save", Names(PaletteCommands.Build(new ActionState(false, CopyPane.None, RowKind.None, null, false, null, false, false))));
    }

    [Fact]
    public void Save_is_listed_in_edit_mode_without_unsaved_changes()
    {
        Assert.Contains("Save", Names(PaletteCommands.Build(new ActionState(true, CopyPane.None, RowKind.None, null, false, null, false, false))));
    }

    [Fact]
    public void Copy_is_named_as_the_copy_hint_describes_it()
    {
        IReadOnlyList<PaletteCommand> commands = PaletteCommands.Build(
            new ActionState(false, CopyPane.Output, RowKind.Command, null, false, "c Copy selection", false, false));

        PaletteCommand copy = Assert.Single(commands, command => command.Key == Key.C);
        Assert.Equal("Copy selection", copy.Name);
        Assert.Equal("c", copy.KeyText);
    }

    [Fact]
    public void Copy_is_listed_only_when_c_copies_something()
    {
        Assert.DoesNotContain("Copy line", Names(PaletteCommands.Build(new ActionState(true, CopyPane.Output, RowKind.Command, null, false, null, false, false))));
        Assert.Contains("Copy line", Names(PaletteCommands.Build(new ActionState(true, CopyPane.Output, RowKind.Command, null, false, "c Copy line", false, false))));
    }

    [Fact]
    public void Edit_mode_lists_Edit_Delete_and_Move_on_a_command_row_in_the_list()
    {
        var state = new ActionState(true, CopyPane.List, RowKind.Command, null, false, null, false, false);

        IReadOnlyList<string> names = Names(PaletteCommands.Build(state));

        Assert.Equal(new[] { "Edit", "New command", "New group", "Delete", "Move up", "Move down", "Save", "Run mode", "Edit config", "Find", "Find next", "Find previous", "Next pane", "Previous pane", "Quit" }, names);
    }

    [Fact]
    public void Edit_mode_lists_Toggle_fold_on_a_group_row_only()
    {
        var group = new ActionState(true, CopyPane.List, RowKind.Group, null, false, null, false, false);
        var command = group with { Row = RowKind.Command };

        Assert.Contains("Toggle fold", Names(PaletteCommands.Build(group)));
        Assert.DoesNotContain("Toggle fold", Names(PaletteCommands.Build(command)));
    }

    [Fact]
    public void Edit_mode_on_the_opened_file_row_lists_Edit_only_without_Delete_or_Move()
    {
        var state = new ActionState(true, CopyPane.List, RowKind.File, null, false, null, false, true);

        IReadOnlyList<string> names = Names(PaletteCommands.Build(state));

        Assert.Contains("Edit", names);
        Assert.DoesNotContain("Delete", names);
        Assert.DoesNotContain("Move up", names);
        Assert.DoesNotContain("Toggle fold", names);
    }

    [Fact]
    public void Edit_mode_on_a_base_file_row_lists_no_Edit()
    {
        var state = new ActionState(true, CopyPane.List, RowKind.File, null, false, null, false, false);

        Assert.DoesNotContain("Edit", Names(PaletteCommands.Build(state)));
    }

    [Fact]
    public void Edit_mode_and_run_mode_switch_to_each_other_in_the_commands()
    {
        Assert.Contains("Edit mode", Names(PaletteCommands.Build(new ActionState(false, CopyPane.None, RowKind.None, null, false, null, false, false))));
        Assert.Contains("Run mode", Names(PaletteCommands.Build(new ActionState(true, CopyPane.None, RowKind.None, null, false, null, false, false))));
    }

    [Fact]
    public void The_search_field_palette_lists_only_the_mode_wide_commands()
    {
        IReadOnlyList<string> names = Names(PaletteCommands.ForSearchField(editMode: false, dirty: true));

        Assert.Equal(new[] { "Save", "Edit mode", "Edit config", "Find next", "Find previous", "Quit" }, names);
    }

    [Fact]
    public void The_search_field_palette_lists_Run_mode_in_edit_mode_and_no_Save_when_clean()
    {
        IReadOnlyList<string> names = Names(PaletteCommands.ForSearchField(editMode: true, dirty: false));

        Assert.Equal(new[] { "Run mode", "Edit config", "Find next", "Find previous", "Quit" }, names);
    }

    private static IEnumerable<Key> KeysOf(Hint hint) => hint.Targets.Select(target => target.Key);

    private static bool HasKey(IEnumerable<PaletteCommand> commands, Key key) => commands.Any(command => command.Key == key);

    private static IReadOnlyList<string> Names(IEnumerable<PaletteCommand> commands) => commands.Select(command => command.Name).ToList();
}
