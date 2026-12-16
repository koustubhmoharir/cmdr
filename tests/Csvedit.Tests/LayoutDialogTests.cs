using System.Reflection;
using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Tui;
using Shared.Tui;
using Shared.Tui.TestSupport;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Csvedit.Tests;

/// <summary>
/// The Layout dialog, played with the fake driver: the reason above the choices, the preview (numbers, field counts, the skipped lines dimmed and
/// the header bold) as the choices change, the checks of Other and of the lines to skip, and OK and Esc. Every dialog is answered by
/// <see cref="DialogWatch"/>, and the action closes the dialog if it has not, so that a failing test never hangs.
/// </summary>
[Collection("Terminal GUI")]
public sealed class LayoutDialogTests : IDisposable
{
    // The screen the dialog is shown on: taller than the default, so that the preview has room for its lines.
    private const int Width = 72;
    private const int Height = 30;

    private const string Reason = "Rows 1–3 have 1 field, row 4 has 9 fields.";

    // The dim text of a skipped line, as the grid draws its dim cells.
    private static readonly Color Dim = new(0x80, 0x80, 0x80);

    private readonly List<string> _folders = [];

    [Fact]
    public void The_reason_is_shown_above_the_choices_in_the_error_colour()
    {
        string path = WriteFile("data.csv", "title\nid,name\n");
        TerminalScreen? screen = null;

        Show(path, (',', 0, true), Reason, (app, dialog) => screen = TerminalHarness.Snapshot(app, dialog, Width, Height));

        Assert.NotNull(screen);
        Assert.Equal(StatusColors.Error, screen.At(Reason).Foreground);
        Assert.True(screen.RowOf(Reason) < screen.RowOf("Delimiter"));
    }

    [Fact]
    public void Without_a_reason_the_choices_start_at_the_top_of_the_dialog()
    {
        string path = WriteFile("data.csv", "id,name\n");
        TerminalScreen? screen = null;

        Show(path, (',', 0, true), null, (app, dialog) => screen = TerminalHarness.Snapshot(app, dialog, Width, Height));

        Assert.NotNull(screen);
        Assert.DoesNotContain(Enumerable.Range(0, screen.Cells.Count), row => screen.Text(row).Contains(Reason, StringComparison.Ordinal));
        Assert.True(screen.RowOf("Delimiter") < screen.RowOf("Lines to skip"));
    }

    [Fact]
    public void The_preview_shows_each_line_with_its_number_and_its_field_count_with_the_chosen_delimiter()
    {
        // The quoted value holds a semicolon, which does not count: the third line has three fields, not four.
        string path = WriteFile("data.csv", "title line\nid;name;amount\n1;\"Ann; Lee\";10.5\n");
        TerminalScreen? screen = null;

        Show(path, (';', 0, true), null, (app, dialog) => screen = TerminalHarness.Snapshot(app, dialog, Width, Height));

        Assert.NotNull(screen);
        Assert.Contains("1 title line", Content(screen, screen.RowOf("title line")), StringComparison.Ordinal);
        Assert.EndsWith("1 field", Content(screen, screen.RowOf("title line")), StringComparison.Ordinal);
        Assert.EndsWith("3 fields", Content(screen, screen.RowOf("id;name;amount")), StringComparison.Ordinal);
        Assert.EndsWith("3 fields", Content(screen, screen.RowOf("Ann; Lee")), StringComparison.Ordinal);
    }

    [Fact]
    public void Changing_the_delimiter_changes_the_field_counts_of_the_preview()
    {
        string path = WriteFile("data.csv", "title line\nid;name;amount\n1;\"Ann; Lee\";10.5\n");
        TerminalScreen? screen = null;

        Show(path, (';', 0, true), null, (app, dialog) =>
        {
            dialog.DelimiterChoice.Value = 0;
            screen = TerminalHarness.Snapshot(app, dialog, Width, Height);
        });

        Assert.NotNull(screen);
        Assert.EndsWith("1 field", Content(screen, screen.RowOf("id;name;amount")), StringComparison.Ordinal);
        Assert.EndsWith("1 field", Content(screen, screen.RowOf("Ann; Lee")), StringComparison.Ordinal);
    }

    [Fact]
    public void Skipped_lines_are_dimmed_and_the_header_line_after_them_is_bold()
    {
        string path = WriteFile("data.csv", "title line\nid;name;amount\n1;Ann;10.5\n");
        TerminalScreen? screen = null;

        Show(path, (';', 0, true), null, (app, dialog) =>
        {
            dialog.SkipField.Text = "1";
            screen = TerminalHarness.Snapshot(app, dialog, Width, Height);
        });

        Assert.NotNull(screen);
        Assert.Equal(Dim, screen.At("title line").Foreground);
        Assert.True(screen.At("id;name;amount").Style.HasFlag(TextStyle.Bold));
        Assert.Equal(new Color(0xEB, 0xCB, 0x8B), screen.At("id;name;amount").Foreground);
        Assert.False(screen.At("1;Ann;10.5").Style.HasFlag(TextStyle.Bold));
        Assert.NotEqual(Dim, screen.At("1;Ann;10.5").Foreground);
    }

    [Fact]
    public void Turning_the_header_off_takes_the_bold_from_the_line_after_the_skipped_lines()
    {
        string path = WriteFile("data.csv", "title line\nid;name;amount\n1;Ann;10.5\n");
        TerminalScreen? screen = null;

        Show(path, (';', 1, true), null, (app, dialog) =>
        {
            dialog.HeaderBox.Value = CheckState.UnChecked;
            screen = TerminalHarness.Snapshot(app, dialog, Width, Height);
        });

        Assert.NotNull(screen);
        Assert.False(screen.At("id;name;amount").Style.HasFlag(TextStyle.Bold));
    }

    [Fact]
    public void Other_takes_the_typed_character_as_the_delimiter_and_OK_returns_it()
    {
        string path = WriteFile("data.csv", "a^b^c\n1^2^3\n");
        TerminalScreen? screen = null;

        var result = Show(path, (',', 0, true), null, (app, dialog) =>
        {
            dialog.DelimiterChoice.Value = 4;
            dialog.OtherField.SetFocus();
            app.Keyboard.RaiseKeyDownEvent(new Key('^'));
            screen = TerminalHarness.Snapshot(app, dialog, Width, Height);
            Press(dialog, "OK");
        });

        Assert.NotNull(screen);
        Assert.EndsWith("3 fields", Content(screen, screen.RowOf("a^b^c")), StringComparison.Ordinal);
        Assert.Equal(('^', 0, true), result);
    }

    [Fact]
    public void An_Other_delimiter_that_is_not_one_usable_character_is_refused_with_its_message_and_the_dialog_stays_open()
    {
        string path = WriteFile("data.csv", "a,b\n");
        bool stillOpen = false;

        var result = Show(path, (',', 0, true), null, (app, dialog) =>
        {
            dialog.DelimiterChoice.Value = 4;
            dialog.OtherField.Text = "\"";
            Press(dialog, "OK");
            stillOpen = app.TopRunnableView == dialog;
            Assert.Equal("Type a character other than quote, CR or LF.", dialog.DelimiterMessage);
            dialog.OtherField.Text = string.Empty;
            Press(dialog, "OK");
            Assert.Equal("Type one character.", dialog.DelimiterMessage);
        });

        Assert.True(stillOpen);
        Assert.Null(result);
    }

    [Fact]
    public void A_non_ASCII_Other_delimiter_is_refused_for_a_UTF_8_file()
    {
        string path = WriteFile("data.csv", "a,b\n");
        string? message = null;

        Show(path, (',', 0, true), null, (app, dialog) =>
        {
            dialog.DelimiterChoice.Value = 4;
            dialog.OtherField.Text = "é";
            Press(dialog, "OK");
            message = dialog.DelimiterMessage;
        });

        Assert.Equal("A UTF-8 file needs an ASCII delimiter.", message);
    }

    [Fact]
    public void An_invalid_number_of_lines_to_skip_is_refused_with_its_message_and_the_dialog_stays_open()
    {
        string path = WriteFile("data.csv", "a,b\n");
        bool stillOpen = false;
        TerminalScreen? screen = null;

        var result = Show(path, (',', 0, true), null, (app, dialog) =>
        {
            dialog.SkipField.Text = "1001";
            Press(dialog, "OK");
            stillOpen = app.TopRunnableView == dialog;
            screen = TerminalHarness.Snapshot(app, dialog, Width, Height);
        });

        Assert.True(stillOpen);
        Assert.NotNull(screen);
        Assert.Contains(LayoutDialog.SkipMessage, Content(screen, screen.RowOf(LayoutDialog.SkipMessage)), StringComparison.Ordinal);
        Assert.Null(result);
    }

    [Fact]
    public void OK_returns_the_choices_as_they_are_set()
    {
        string path = WriteFile("data.csv", "title\nid|name\n1|Ann\n");

        var result = Show(path, (',', 0, true), null, (_, dialog) =>
        {
            dialog.DelimiterChoice.Value = 3;
            dialog.SkipField.Text = "1";
            dialog.HeaderBox.Value = CheckState.UnChecked;
            Press(dialog, "OK");
        });

        Assert.Equal(('|', 1, false), result);
    }

    [Fact]
    public void The_dialog_starts_with_the_initial_choices()
    {
        string path = WriteFile("data.csv", "title\nid;name\n");
        int? delimiter = null;
        string? skip = null;
        bool? header = null;

        Show(path, (';', 1, false), null, (_, dialog) =>
        {
            delimiter = dialog.DelimiterChoice.Value;
            skip = dialog.SkipField.Text;
            header = dialog.HeaderBox.Value == CheckState.Checked;
            Press(dialog, "Cancel");
        });

        Assert.Equal(2, delimiter);
        Assert.Equal("1", skip);
        Assert.False(header);
    }

    [Fact]
    public void Esc_returns_null_and_changes_nothing()
    {
        string path = WriteFile("data.csv", "a,b\n");

        var result = Show(path, (',', 0, true), null, (app, dialog) =>
        {
            dialog.DelimiterChoice.Value = 1;
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });

        Assert.Null(result);
    }

    [Fact]
    public void Cancel_returns_null()
    {
        string path = WriteFile("data.csv", "a,b\n");

        var result = Show(path, (',', 0, true), null, (_, dialog) => Press(dialog, "Cancel"));

        Assert.Null(result);
    }

    // The text of a row inside the dialog's border, with the spaces at its end removed.
    private static string Content(TerminalScreen screen, int row) => screen.Text(row).Trim('┃').TrimEnd();

    [Fact]
    public void Tab_moves_through_every_field_and_button_and_wraps()
    {
        string path = WriteFile("data.csv", "id,name\n");

        // The default delimiter, a preset: the character field is disabled then, so it is not a stop, and the delimiter choice is.
        Show(path, (',', 0, true), null, (app, dialog) =>
        {
            var preview = (View)typeof(LayoutDialog).GetField("_preview", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(dialog)!;
            View[] stops = [dialog.DelimiterChoice, dialog.SkipField, dialog.HeaderBox, preview, .. dialog.Buttons];
            stops[0].SetFocus();
            foreach (int expected in TabOrder.ForwardStops(stops.Length))
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                TabOrder.AssertFocusOn(stops, expected);
            }

            foreach (int expected in TabOrder.BackStops(stops.Length))
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Tab.WithShift);
                TabOrder.AssertFocusOn(stops, expected);
            }
        });
    }

    // Shows the dialog over the file on a fake screen, and returns the choices, or null when it was cancelled. The action runs while the dialog is
    // open; the dialog is closed afterwards if the action has not closed it.
    private static (char Delimiter, int SkipLines, bool HasHeader)? Show(
        string path,
        (char Delimiter, int SkipLines, bool HasHeader) initial,
        string? reason,
        Action<IApplication, LayoutDialog> whileOpen)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);
        using var watch = new DialogWatch(app, "the Layout dialog", view => view is LayoutDialog, view => WhileOpen(app, (LayoutDialog)view, whileOpen));
        var result = LayoutDialog.Show(app, path, CsvEncoding.Utf8, initial, reason);
        watch.Finish();
        return result;
    }

    private static void WhileOpen(IApplication app, LayoutDialog dialog, Action<IApplication, LayoutDialog> whileOpen)
    {
        try
        {
            whileOpen(app, dialog);
        }
        finally
        {
            if (app.TopRunnableView == dialog)
            {
                app.RequestStop(dialog);
            }
        }
    }

    // Presses a button of the dialog, as a click or Enter on it does.
    private static void Press(LayoutDialog dialog, string label) =>
        dialog.Buttons.Single(button => button.Text == label).InvokeCommand(Command.Accept);

    private string WriteFile(string name, string text)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"csvedit-layout-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (string dir in _folders)
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
