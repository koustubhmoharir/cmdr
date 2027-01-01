using System.Globalization;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Termex;

namespace Termex.Tests;

/// <summary>The conflict question and the problem list of a finished job: their choices, their text, and what a key or a click answers.</summary>
public sealed class JobDialogTests
{
    private static readonly FileConflict Overwritable = new(
        "/src/report.txt", "/dest/report.txt", false, true, 1536, new DateTime(2026, 12, 13, 10, 5, 0), 2048, new DateTime(2026, 11, 2, 8, 30, 0));

    private static readonly FileConflict NotOverwritable = new("/src/docs", "/dest/docs", true, false, null, null, null, null) { TargetIsFolder = true };

    // The keys that move the selection down, then the keys given.
    private static Key[] Down(int times, params Key[] then) => [.. Enumerable.Repeat(Key.CursorDown, times), .. then];

    // Shows the conflict in a dialog, which the keys answer in turn, and returns the answer the dialog gave. The key script ends with Esc when it runs
    // out, so a dialog that stays open fails the test instead of hanging it.
    private static ConflictAnswer? AskWith(FileConflict conflict, params Key[] keys)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(40, 12);
        var script = new Queue<Key>(keys);
        bool shown = false;
        int ticks = 0;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (++ticks > 600) throw new TimeoutException("The conflict dialog did not finish.");
            if (app.TopRunnableView is not ConflictDialog)
            {
                return !shown;
            }

            shown = true;
            app.Keyboard.RaiseKeyDownEvent(script.Count > 0 ? script.Dequeue() : Key.Esc);
            return true;
        });
        ConflictAnswer? answer = null;
        ConflictDialog.Ask(app, null, conflict, null, result => answer = result);
        return answer;
    }

    [Fact]
    public void The_choices_of_an_overwritable_conflict_are_the_seven_in_order_with_their_answers()
    {
        var choices = ConflictDialog.Choices(Overwritable);
        Assert.Equal(
            new[] { "Skip", "Overwrite", "Keep both", "Skip all", "Overwrite all", "Keep both all", "Cancel" },
            choices.Select(choice => choice.Label));
        Assert.Equal(
            new[]
            {
                new ConflictAnswer(ConflictChoice.Skip, false),
                new ConflictAnswer(ConflictChoice.Overwrite, false),
                new ConflictAnswer(ConflictChoice.KeepBoth, false),
                new ConflictAnswer(ConflictChoice.Skip, true),
                new ConflictAnswer(ConflictChoice.Overwrite, true),
                new ConflictAnswer(ConflictChoice.KeepBoth, true),
                new ConflictAnswer(ConflictChoice.Cancel, false),
            },
            choices.Select(choice => choice.Answer));
    }

    [Fact]
    public void The_overwrite_choices_are_left_out_where_the_target_cannot_be_overwritten()
    {
        var choices = ConflictDialog.Choices(NotOverwritable);
        Assert.Equal(new[] { "Skip", "Keep both", "Skip all", "Keep both all", "Cancel" }, choices.Select(choice => choice.Label));
    }

    [Fact]
    public void The_lines_name_the_target_and_give_the_size_and_date_of_both_when_known()
    {
        var lines = ConflictDialog.InfoFields(Overwritable, CultureInfo.InvariantCulture, null);
        Assert.Equal(
            new[]
            {
                "/dest/report.txt",
                "1.5 KB  2026-12-13 10:05",
                "2.0 KB  2026-11-02 08:30",
            },
            lines.Select(f => f.Value));
    }

    [Fact]
    public void Conflict_fields_style_the_target_and_align_item_values()
    {
        var fields = ConflictDialog.InfoFields(Overwritable with { SourceSize = 2 }, CultureInfo.InvariantCulture, null);
        Assert.Equal(FieldKind.File, fields[0].Kind);
        Assert.Equal("/dest/report.txt", fields[0].Value);
        Assert.Equal("New", fields[1].Label);
        Assert.Equal("Existing", fields[2].Label);
        Assert.Equal(fields[1].Value.IndexOf("2026", StringComparison.Ordinal), fields[2].Value.IndexOf("2026", StringComparison.Ordinal));
        Assert.Equal(FieldKind.Warning, ConflictDialog.InfoFields(NotOverwritable, CultureInfo.InvariantCulture, null)[1].Kind);
    }

    [Fact]
    public void The_dates_are_in_the_chosen_date_format()
    {
        var lines = ConflictDialog.InfoFields(Overwritable, CultureInfo.InvariantCulture, "dd/MM/yyyy h:mm tt");
        Assert.Equal(
            new[]
            {
                "/dest/report.txt",
                "1.5 KB  13/12/2026 10:05 AM",
                "2.0 KB  02/11/2026 08:30 AM",
            },
            lines.Select(f => f.Value));
    }

    [Fact]
    public void A_folder_conflict_says_why_it_cannot_be_overwritten_and_gives_no_size()
    {
        var lines = ConflictDialog.InfoFields(NotOverwritable, CultureInfo.InvariantCulture, null);
        Assert.Equal(FieldKind.Folder, lines[0].Kind);
        Assert.Equal(new[] { "/dest/docs", "A folder cannot be overwritten." }, lines.Select(f => f.Value));
    }

    [Fact]
    public void A_target_cut_to_fit_keeps_both_ends_of_its_path()
    {
        string target = "/" + new string('a', 60) + "/report-final-version.txt";
        var conflict = new FileConflict("/src/x", target, false, true, null, null, null, null);
        var field = ConflictDialog.InfoFields(conflict, CultureInfo.InvariantCulture, null)[0];
        var (dir, name) = FilePaths.FitPath(field.Value, ConflictDialog.ContentWidth);
        string first = dir + name;
        Assert.True(Shared.Tui.TextWidth.Columns(first) <= 38);
        Assert.StartsWith("/aaa", first);
        Assert.EndsWith("final-version.txt", first);
    }

    [Fact]
    public void Enter_picks_the_first_choice_which_is_selected_at_the_start()
    {
        Assert.Equal(new ConflictAnswer(ConflictChoice.Skip, false), AskWith(Overwritable, Key.Enter));
    }

    [Fact]
    public void The_arrow_keys_move_the_selection_and_enter_picks_the_row_selected()
    {
        Assert.Equal(new ConflictAnswer(ConflictChoice.Overwrite, false), AskWith(Overwritable, Key.CursorDown, Key.Enter));
        Assert.Equal(new ConflictAnswer(ConflictChoice.KeepBoth, false), AskWith(Overwritable, Key.CursorDown, Key.CursorDown, Key.Enter));
        Assert.Equal(new ConflictAnswer(ConflictChoice.Skip, true), AskWith(Overwritable, Key.CursorDown, Key.CursorDown, Key.CursorDown, Key.Enter));
        Assert.Equal(new ConflictAnswer(ConflictChoice.Overwrite, true), AskWith(Overwritable, Down(4, Key.Enter)));
        Assert.Equal(new ConflictAnswer(ConflictChoice.KeepBoth, true), AskWith(Overwritable, Down(5, Key.Enter)));
        Assert.Equal(new ConflictAnswer(ConflictChoice.Cancel, false), AskWith(Overwritable, Down(6, Key.Enter)));
    }

    [Fact]
    public void The_arrow_keys_stop_at_the_first_and_the_last_choice()
    {
        Assert.Equal(new ConflictAnswer(ConflictChoice.Skip, false), AskWith(Overwritable, Key.CursorUp, Key.Enter));
        Assert.Equal(new ConflictAnswer(ConflictChoice.Cancel, false), AskWith(Overwritable, Down(9, Key.Enter)));
    }

    [Fact]
    public void A_choice_of_a_conflict_that_cannot_be_overwritten_maps_to_the_row_it_is_on()
    {
        Assert.Equal(new ConflictAnswer(ConflictChoice.Skip, true), AskWith(NotOverwritable, Key.CursorDown, Key.CursorDown, Key.Enter));
        Assert.Equal(new ConflictAnswer(ConflictChoice.Cancel, false), AskWith(NotOverwritable, Down(4, Key.Enter)));
    }

    [Fact]
    public void Letters_pick_nothing_and_Esc_leaves_the_question_unanswered()
    {
        Assert.Null(AskWith(Overwritable, (Key)'o', (Key)'k', (Key)'c', (Key)'s'));
        Assert.Null(AskWith(Overwritable, Key.Esc));
    }

    [Fact]
    public void A_click_on_a_row_picks_that_choice()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(40, 12);
        bool clicked = false;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not ConflictDialog) return !clicked;
            clicked = true;

            // The frame is one row and column; the lines of the target, the new and the existing item come first, then the rows of the choices.
            // "Keep both" is the third row.
            app.Mouse.RaiseMouseEvent(new Terminal.Gui.Input.Mouse
            {
                Flags = Terminal.Gui.Input.MouseFlags.LeftButtonClicked,
                ScreenPosition = new System.Drawing.Point(10, 1 + 3 + 2),
            });
            return false;
        });
        ConflictAnswer? answer = null;
        ConflictDialog.Ask(app, null, Overwritable, null, result => answer = result);
        Assert.Equal(new ConflictAnswer(ConflictChoice.KeepBoth, false), answer);
    }

    [Fact]
    public void The_problem_list_shows_the_first_eight_messages_and_how_many_more()
    {
        var errors = Enumerable.Range(1, 11).Select(i => new FileJobError($"/x/{i}", $"Cannot copy item {i}.")).ToArray();
        var fields = ProblemsDialog.Fields(errors);
        Assert.Equal(8, fields.Count(f => f.Kind == FieldKind.File));
        Assert.Equal(new DialogField("Problem", "Cannot copy item 1.", FieldKind.Warning), fields[0]);
        Assert.Equal("/x/8", fields[^2].Value);
        Assert.Equal("and 3 more", fields[^1].Value);
    }

    [Fact]
    public void Repeated_problems_share_a_reason_and_preserve_the_paths_and_other_destinations()
    {
        FileJobError[] errors = [
            new("/a", "Cannot copy '/a' to '/out'."),
            new("/b", "Cannot copy '/b' to '/out'."),
            new("/c", "No access.")
        ];
        Assert.Equal(new DialogField[]
        {
            new("Problem", "Cannot copy this item to '/out'.", FieldKind.Warning),
            new("Path", "/a", FieldKind.File),
            new("Path", "/b", FieldKind.File),
            new("Problem", "No access.", FieldKind.Warning),
            new("Path", "/c", FieldKind.File)
        }, ProblemsDialog.Fields(errors));
    }
}
