using Cleanup.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Smgr.Tests;

// The cleanup tab of an elevated smgr: the notice before anything is checked, and the lines of the questions.
public sealed partial class CleanupTabTests
{
    private static IEnumerable<bool> Notice(Context c)
    {
        Folder(c, "go-build1");
        c.Window.OpenCleanup();
        return UiScenario.Until(() => c.Cleanup.State is NoticeState, "the notice");
    }

    private static IEnumerable<bool> Ran(Context c) =>
        UiScenario.Until(() => c.Cleanup.State is ReadyState && c.Cleanup.Model.CheckedAtUtc != null, "the check to end");

    private static void NothingChecked(Context c)
    {
        Assert.IsType<NoticeState>(c.Cleanup.State);
        Assert.Equal(0, c.Looks);
        Assert.Equal(0, c.Cleanup.Model.ItemCount);
        Assert.Null(c.Cleanup.Model.CheckedAtUtc);
    }

    [Fact]
    public void As_root_the_tab_shows_the_risks_and_checks_nothing_until_the_button_is_pressed() => Test(NoticeSteps, elevated: true);

    private static IEnumerable<bool> NoticeSteps(Context c)
    {
        c.App.Driver!.SetScreenSize(80, 24);
        foreach (bool tick in Notice(c)) yield return tick;
        yield return true;

        string screen = string.Join("\n", Enumerable.Range(0, 24).Select(row => UiScenario.Row(c.App, row).TrimEnd()));
        Assert.Contains("Smgr runs as root", screen);
        Assert.Contains("Here it can also delete files of the system and of other users", screen);
        Assert.Contains("could not. A mistake in a config then does more harm.", screen);
        Assert.Contains("without a question.", screen);
        Assert.Contains("To clean up as yourself, quit and run: smgr cleanup", screen);
        Assert.Contains("Continue as root", screen);
        Assert.Contains("Enter Continue", screen);
        Assert.True(c.Cleanup.Tab.ContinueButton.HasFocus);
        NothingChecked(c);

        // The keys of the list do nothing.
        foreach (Key key in new[] { Key.F5, Key.Delete, Key.CursorDown, Key.CursorRight, Key.D0.WithAlt, Key.Esc })
        {
            c.Press(key);
            yield return true;
            NothingChecked(c);
        }
    }

    [Fact]
    public void Enter_on_the_button_of_the_notice_starts_the_check() => Test(ButtonSteps, elevated: true);

    private static IEnumerable<bool> ButtonSteps(Context c)
    {
        foreach (bool tick in Notice(c)) yield return tick;
        yield return true;
        NothingChecked(c);
        c.Press(Key.Enter);
        foreach (bool tick in Ran(c)) yield return tick;
        Assert.True(c.Looks > 0);
        Assert.Equal(1, c.Cleanup.Model.ItemCount);
        Assert.False(c.Cleanup.Tab.ContinueButton.Visible);
        Assert.True(c.Cleanup.Tab.HasFocus);
    }

    [Fact]
    public void Space_and_a_click_on_the_button_start_the_check()
    {
        Test(Space, elevated: true);
        Test(Click, elevated: true);

        static IEnumerable<bool> Space(Context c)
        {
            foreach (bool tick in Notice(c)) yield return tick;
            yield return true;
            c.Press(Key.Space);
            foreach (bool tick in Ran(c)) yield return tick;
        }

        static IEnumerable<bool> Click(Context c)
        {
            foreach (bool tick in Notice(c)) yield return tick;
            yield return true;
            NothingChecked(c);
            var button = c.Cleanup.Tab.ContinueButton.FrameToScreen();
            c.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = new(button.X + 3, button.Y) });
            c.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonReleased, ScreenPosition = new(button.X + 3, button.Y) });
            c.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(button.X + 3, button.Y) });
            foreach (bool tick in Ran(c)) yield return tick;
        }
    }

    [Fact]
    public void From_the_notice_the_config_is_edited_and_another_chosen_and_after_the_agreement_nothing_asks_again()
    {
        if (!OperatingSystem.IsLinux()) return;
        Test(Steps, elevated: true, config: Minimal);

        static IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in Notice(c)) yield return tick;
            yield return true;

            // F4 edits the config, and saving it before the agreement shows the notice again.
            c.Press(Key.F4);
            yield return true;
            Assert.NotNull(c.Cleanup.Editor.Session);
            c.Cleanup.Editor.Session!.Save(_ => { });
            yield return true;
            c.Cleanup.Editor.Leave();
            yield return true;
            Assert.Null(c.Cleanup.Editor.Session);
            NothingChecked(c);
            Assert.True(c.Cleanup.Tab.ContinueButton.HasFocus);

            var menus = new List<IReadOnlyList<PaletteCommand>[]>();
            c.Window.ShowMenu = (_, groups) => menus.Add(groups);
            c.Press(Key.O.WithCtrl);
            yield return true;
            Assert.Contains(Assert.Single(menus).SelectMany(group => group), command => command.Name.EndsWith("Default", StringComparison.Ordinal));
            Assert.Equal(["Continue as root", "Edit config", CleanupView.ConfigsCommand],
                c.Cleanup.Tab.Commands().Select(command => command.Name));

            // Another config, before the agreement: the notice again.
            string other = Path.Combine(c.Root, "my.json");
            File.WriteAllText(other, Minimal);
            c.Window.AskConfigFile = (_, _, chosen) => chosen(other);
            c.Window.ShowMenu = (_, groups) => Choose(groups, "Open config file…");
            CleanupSession first = c.Cleanup;
            c.Press(Key.O.WithCtrl);
            foreach (bool tick in UiScenario.Until(() => c.Cleanup != first && c.Cleanup.State is NoticeState, "the other config")) yield return tick;
            yield return true;
            NothingChecked(c);

            c.Press(Key.Enter);
            foreach (bool tick in Ran(c)) yield return tick;

            // Saving and switching check at once from now on.
            c.Cleanup.Tab.HandleKey(Key.F4);
            yield return true;
            int looks = c.Looks;
            c.Cleanup.Editor.Session!.Save(_ => { });
            c.Cleanup.Editor.Leave();
            foreach (bool tick in UiScenario.Until(() => c.Looks > looks && c.Cleanup.State is ReadyState, "the check after the save")) yield return tick;

            CleanupSession second = c.Cleanup;
            c.Window.ShowMenu = (_, groups) => Choose(groups, "Default");
            c.Press(Key.O.WithCtrl);
            foreach (bool tick in UiScenario.Until(() => c.Cleanup != second && c.Cleanup.State is ReadyState
                && c.Cleanup.Model.CheckedAtUtc != null, "the default config")) yield return tick;
        }
    }

    [Fact]
    public void The_questions_of_an_elevated_smgr_say_so_and_count_the_items_of_other_users() => Test(QuestionSteps, elevated: true);

    private static IEnumerable<bool> QuestionSteps(Context c)
    {
        Folder(c, "go-build9");
        foreach (bool tick in Notice(c)) yield return tick;
        c.Press(Key.Enter);
        foreach (bool tick in Ran(c)) yield return tick;
        var asked = new List<string>();
        c.Cleanup.Ask = (_, _, message, _, chosen) =>
        {
            asked.Add(message);
            chosen(null);
        };

        c.Cleanup.Tab.HandleKey(Key.Delete);

        string[] lines = Assert.Single(asked).Split('\n');
        Assert.StartsWith("Delete 2 items permanently?", lines[0]);
        Assert.Equal(["Smgr runs as root.", "1 of them belongs to another user."], lines[1..]);
    }

    [Fact]
    public void Without_the_rights_there_is_no_notice_and_no_line() => Test(PlainSteps);

    private static IEnumerable<bool> PlainSteps(Context c)
    {
        Folder(c, "go-build1");
        foreach (bool tick in Checked(c)) yield return tick;
        Assert.False(c.Cleanup.Tab.ContinueButton.Visible);
        var asked = new List<string>();
        c.Cleanup.Ask = (_, _, message, _, chosen) =>
        {
            asked.Add(message);
            chosen(null);
        };

        c.Cleanup.Tab.HandleKey(Key.Delete);

        Assert.DoesNotContain("Smgr runs", Assert.Single(asked));
    }
}
