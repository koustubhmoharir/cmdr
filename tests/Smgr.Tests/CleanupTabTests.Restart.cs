using Cleanup.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Smgr.Tests;

// The command that restarts smgr with sudo, as the cleanup tab and its unsaved config meet it.
public sealed partial class CleanupTabTests
{
    // Chooses the command in the palette of the shown tab. Sudo is a stand-in that takes the password.
    private static void Restart(Context c)
    {
        c.Window.Authenticate = (_, _) => 0;
        c.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (c.App.TopRunnableView is not CommandPaletteDialog) return true;
            foreach (char name in "Restart with") c.Press((Key)name);
            c.Press(Key.Enter);
            return false;
        });
        c.Press(Key.P.WithCtrl);
    }

    private static IEnumerable<bool> Ends(Context c) => UiScenario.Until(() => c.Window.RestartWithSudo != null, "the restart");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_restart_opens_the_cleanup_with_a_config_that_is_not_the_default(bool named)
    {
        string? config = null;
        Test(Steps, after: c => Assert.Equal(named ? ["cleanup", config!] : ["cleanup"], c.Window.RestartWithSudo!.Arguments));

        IEnumerable<bool> Steps(Context c)
        {
            if (named)
            {
                config = Path.Combine(c.Root, "my.json");
                File.WriteAllText(config, Minimal);
            }

            c.Window.Open(FixedTab.Cleanup, config);
            yield return true;
            Restart(c);
            foreach (bool tick in Ends(c)) yield return tick;
        }
    }

    [Fact]
    public void Unsaved_changes_are_asked_about_before_the_restart()
    {
        if (!OperatingSystem.IsLinux()) return;
        var asked = new List<IEditorSession>();
        int answer = 2;
        Test(Steps, config: Minimal, after: c =>
        {
            Assert.Equal(["services"], c.Window.RestartWithSudo!.Arguments);
            Assert.Equal([c.Cleanup, c.Cleanup], asked);
            Assert.Equal(Minimal, File.ReadAllText(c.Config));
        });

        IEnumerable<bool> Steps(Context c)
        {
            c.Window.ClosePrompt = session =>
            {
                asked.Add(session);
                return answer;
            };
            foreach (bool tick in Checked(c)) yield return tick;
            Dirty(c);
            c.Window.OpenServices();
            yield return true;

            // Cancel keeps smgr, on the tab with the changes.
            Restart(c);
            foreach (bool tick in UiScenario.Until(() => asked.Count == 1, "the question")) yield return tick;
            yield return true;
            Assert.Null(c.Window.RestartWithSudo);
            Assert.Same(c.Cleanup, c.Window.Active);
            Assert.True(c.Cleanup.IsDirty);

            c.Window.OpenServices();
            yield return true;
            answer = 1;
            Restart(c);
            foreach (bool tick in Ends(c)) yield return tick;
        }
    }

    [Fact]
    public void A_running_deletion_is_stopped_for_a_restart_only_by_its_own_button() => Test(RestartDeletionSteps);

    private static IEnumerable<bool> RestartDeletionSteps(Context c)
    {
        Folder(c, "go-build1");
        foreach (bool tick in Checked(c)) yield return tick;
        CleanupSession session = c.Cleanup;
        session.Ask = (_, _, _, _, chosen) => chosen(0);
        var asked = new List<string[]>();
        session.AskNow = (_, _, choices) =>
        {
            asked.Add(choices);
            return 1;
        };

        // The result of the deletion does not come back while the question is put, as nothing else runs on this thread.
        session.Dispatch = _ => { };
        session.Tab.HandleKey(Key.Delete);
        Assert.True(session.IsDeleting);
        Assert.False(session.AskToClose("Restart"));

        Assert.Equal(["_Stop and restart", "_Cancel"], Assert.Single(asked));
    }
}
