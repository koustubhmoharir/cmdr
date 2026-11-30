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
}
