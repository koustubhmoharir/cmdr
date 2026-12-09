using Shared.Tui;
using Terminal.Gui.Input;
using Mdedit.Tui;

namespace Mdedit.Tests;

/// <summary>
/// The key hint texts of the viewer and the pickers: the keys they name, their order, and that each fits 80 columns.
/// </summary>
public sealed class MdeditHintsTests
{
    [Fact]
    public void The_start_picker_row_is_Enter_Del_Open_file_digits_and_quit()
    {
        Assert.Equal("Enter Open  Del Remove  ^O Open  0-9 Select  Esc/^Q Quit", MdeditHints.Picker.Text);
    }

    [Fact]
    public void The_picker_over_the_viewer_row_is_Enter_Del_Open_file_digits_back_and_quit()
    {
        Assert.Equal("Enter Open  Del Remove  ^O Open  0-9 Select  Esc Back  ^Q Quit", MdeditHints.OpenPicker.Text);
    }

    [Fact]
    public void The_view_row_names_Ctrl_E_for_the_source_and_Alt_Z_for_the_fold()
    {
        Assert.StartsWith("^E Source  ^S Save  ^F Find  ^C Copy  Alt+Z Fold  Alt+O Outline  ^O Open", MdeditHints.View.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_view_and_edit_rows_end_with_Shift_F1_for_the_file_path_the_rarest_key()
    {
        Assert.EndsWith("Alt+L Lines  ⇧F1 Path", MdeditHints.View.Text, StringComparison.Ordinal);
        Assert.EndsWith("Alt+L Lines  ⇧F1 Path", MdeditHints.Edit.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_edit_row_names_Ctrl_E_for_the_view_and_Alt_W_for_the_wrap_and_Alt_Z_for_the_fold()
    {
        Assert.StartsWith("^E View  ^S Save  ^F Find  Alt+W Wrap  Alt+Z Fold  Alt+O Outline", MdeditHints.Edit.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_picker_rows_fit_80_columns()
    {
        Assert.True(MdeditHints.Picker.Text.Length <= 80);
        Assert.True(MdeditHints.OpenPicker.Text.Length <= 80);
    }

    [Fact]
    public void The_right_part_of_the_hints_is_the_palette_key_and_then_the_quit_key_in_both_modes()
    {
        Assert.Equal("^F1 Commands  ^Q Quit", MdeditHints.Right.Text);
        Assert.Contains(MdeditHints.Right.Targets, target => target.Key == Key.F1.WithCtrl && target.Start == 0 && target.Length == "^F1 Commands".Length);
        Assert.Contains(MdeditHints.Right.Targets, target => target.Key == Key.Q.WithCtrl && target.Start == "^F1 Commands  ".Length);
    }

    [Fact]
    public void Every_key_of_the_view_hints_is_a_view_command()
    {
        IReadOnlyList<PaletteCommand> commands = MdeditHints.ViewCommands(onLink: true, inTable: false, canGoBack: true);

        Assert.All(MdeditHints.View.Targets, target => Assert.Contains(target.Key, commands.Select(command => command.Key)));
    }

    [Fact]
    public void Every_key_of_the_edit_hints_is_an_edit_command()
    {
        IReadOnlyList<PaletteCommand> commands = MdeditHints.EditCommands();

        Assert.All(MdeditHints.Edit.Targets, target => Assert.Contains(target.Key, commands.Select(command => command.Key)));
    }

    [Fact]
    public void In_a_table_cell_Next_and_Previous_cell_replace_Next_and_Previous_link_and_Back_is_not_listed()
    {
        IReadOnlyList<string> names = MdeditHints.ViewCommands(onLink: false, inTable: true, canGoBack: true).Select(command => command.Name).ToList();

        Assert.Contains("Next cell", names);
        Assert.Contains("Previous cell", names);
        Assert.Contains("Table menu", names);
        Assert.DoesNotContain("Next link", names);
        Assert.DoesNotContain("Previous link", names);
        Assert.DoesNotContain("Back", names);
    }

    [Fact]
    public void Outside_a_table_cell_the_link_commands_and_Back_are_listed_and_the_table_commands_are_not()
    {
        IReadOnlyList<string> names = MdeditHints.ViewCommands(onLink: false, inTable: false, canGoBack: true).Select(command => command.Name).ToList();

        Assert.Contains("Next link", names);
        Assert.Contains("Previous link", names);
        Assert.Contains("Back", names);
        Assert.DoesNotContain("Edit cell", names);
        Assert.DoesNotContain("Table menu", names);
    }

    [Fact]
    public void Back_is_listed_only_when_there_is_a_file_to_go_back_to()
    {
        IReadOnlyList<string> names = MdeditHints.ViewCommands(onLink: false, inTable: false, canGoBack: false).Select(command => command.Name).ToList();

        Assert.DoesNotContain("Back", names);
    }

    [Fact]
    public void Follow_link_is_listed_only_on_a_link()
    {
        Assert.Contains(MdeditHints.ViewCommands(onLink: true, inTable: false, canGoBack: false), command => command.Name == "Follow link" && command.KeyText == "^Enter");
        Assert.DoesNotContain(MdeditHints.ViewCommands(onLink: false, inTable: false, canGoBack: false), command => command.Name == "Follow link");
    }

    [Fact]
    public void Forward_is_listed_only_when_there_is_a_file_to_go_forward_to_and_only_outside_a_table()
    {
        Assert.Contains(MdeditHints.ViewCommands(onLink: false, inTable: false, canGoBack: false, canGoForward: true), command => command.Name == "Forward" && command.KeyText == "Alt+→");
        Assert.DoesNotContain(MdeditHints.ViewCommands(onLink: false, inTable: false, canGoBack: false), command => command.Name == "Forward");
        Assert.DoesNotContain(MdeditHints.ViewCommands(onLink: false, inTable: true, canGoBack: false, canGoForward: true), command => command.Name == "Forward");
    }

    [Fact]
    public void The_read_row_names_the_bare_keys_most_important_first_then_Alt_L_and_Shift_F1()
    {
        Assert.Equal("e Edit  / Find  c Copy  z Fold  o Outline  : Line  ^H Back  Alt+L Lines  ⇧F1 Path", MdeditHints.Read.Text);
    }

    [Fact]
    public void Every_key_of_the_read_row_is_a_read_command()
    {
        IReadOnlyList<PaletteCommand> commands = MdeditHints.ReadCommands(onLink: true, inTable: true, canGoBack: true, canGoForward: true);

        Assert.All(MdeditHints.Read.Targets, target => Assert.Contains(target.Key, commands.Select(command => command.Key)));
    }

    [Fact]
    public void Every_read_key_is_listed_with_its_bare_key_as_its_label_where_the_caret_is_in_its_place()
    {
        IReadOnlyList<PaletteCommand> commands = MdeditHints.ReadCommands(onLink: true, inTable: true, canGoBack: true, canGoForward: true);

        foreach (ReadKey entry in ReadKeys.All)
        {
            Assert.Contains(commands, command => command.Name == entry.Name && command.Key == entry.Bare && command.KeyText == entry.KeyText);
        }
    }

    [Fact]
    public void The_read_commands_list_no_editing_command_and_no_read_mode_entry()
    {
        IReadOnlyList<string> names = MdeditHints.ReadCommands(onLink: true, inTable: true, canGoBack: true, canGoForward: true).Select(command => command.Name).ToList();

        foreach (string editing in new[] { "Cut", "Paste", "Undo", "Redo", "Read mode", "Edit cell", "Table menu", "Move row up", "Move column left" })
        {
            Assert.DoesNotContain(editing, names);
        }
    }

    [Fact]
    public void Follow_link_Back_and_Forward_are_read_commands_only_when_they_apply()
    {
        IReadOnlyList<string> none = MdeditHints.ReadCommands(onLink: false, inTable: false, canGoBack: false, canGoForward: false).Select(command => command.Name).ToList();
        IReadOnlyList<string> all = MdeditHints.ReadCommands(onLink: true, inTable: false, canGoBack: true, canGoForward: true).Select(command => command.Name).ToList();

        Assert.DoesNotContain("Follow link", none);
        Assert.Contains("Follow link", all);
        Assert.DoesNotContain("Back", none);
        Assert.Contains("Back", all);
        Assert.DoesNotContain("Forward", none);
        Assert.Contains("Forward", all);
    }

    [Fact]
    public void The_table_scroll_keys_are_read_commands_only_in_a_table_and_next_cell_replaces_next_link()
    {
        IReadOnlyList<string> inTable = MdeditHints.ReadCommands(onLink: false, inTable: true, canGoBack: false, canGoForward: false).Select(command => command.Name).ToList();
        IReadOnlyList<string> outside = MdeditHints.ReadCommands(onLink: false, inTable: false, canGoBack: false, canGoForward: false).Select(command => command.Name).ToList();

        Assert.Contains("Scroll table left", inTable);
        Assert.Contains("Scroll table right", inTable);
        Assert.DoesNotContain("Scroll table left", outside);
        Assert.Contains("Next cell", inTable);
        Assert.DoesNotContain("Next link", inTable);
        Assert.Contains("Next link", outside);
        Assert.DoesNotContain("Next cell", outside);
    }

    [Fact]
    public void The_view_commands_list_the_headings_levels_one_to_six_on_Alt_1_to_Alt_6()
    {
        IReadOnlyList<PaletteCommand> commands = MdeditHints.ViewCommands(onLink: false, inTable: false, canGoBack: false);

        for (int level = 1; level <= 6; level++)
        {
            Assert.Contains(commands, command => command.Name == $"Show headings to level {level}" && command.KeyText == $"Alt+{level}");
        }
    }
}
