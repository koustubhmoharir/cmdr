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
    public void The_view_commands_list_the_headings_levels_one_to_six_on_Alt_1_to_Alt_6()
    {
        IReadOnlyList<PaletteCommand> commands = MdeditHints.ViewCommands(onLink: false, inTable: false, canGoBack: false);

        for (int level = 1; level <= 6; level++)
        {
            Assert.Contains(commands, command => command.Name == $"Show headings to level {level}" && command.KeyText == $"Alt+{level}");
        }
    }
}
