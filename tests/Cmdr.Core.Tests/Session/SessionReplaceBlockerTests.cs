using Cmdr.Core.Config;
using Cmdr.Core.Processes;
using Cmdr.Core.Session;
using Cmdr.Core.Tests.Config;
using static Cmdr.Core.Tests.Processes.ProcessTestHelpers;
using static Cmdr.Core.Tests.Session.SessionTestHelpers;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Core.Tests.Session;

/// <summary>
/// <see cref="CmdrSession.ReplaceBlocker"/>: the reasons a reload or an edit-mode switch is refused, without the prefix, and that it changes
/// nothing. <see cref="CmdrSession.SwitchToEdit"/> adds its prefix to the same reason.
/// </summary>
public class SessionReplaceBlockerTests
{
    [Fact]
    public void Nothing_running_gives_no_reason_in_run_mode()
    {
        using var dir = new TempDir();
        using CmdrSession session = OpenWith(dir, Group("g", GroupMode.Parallel, Sh("a", "true")));

        Assert.Null(session.ReplaceBlocker());
        Assert.Equal(SessionMode.Run, session.Mode);
    }

    [Fact]
    public void Nothing_running_gives_no_reason_in_edit_mode()
    {
        using var dir = new TempDir();
        using CmdrSession session = OpenWith(dir, SessionMode.Edit, Group("g", GroupMode.Parallel, Sh("a", "true")));

        Assert.Null(session.ReplaceBlocker());
    }

    [Fact]
    public void A_running_command_gives_the_reason_that_SwitchToEdit_prefixes()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Group("g", GroupMode.Parallel, Sleeper("loop")));
        try
        {
            CommandEntry loop = session.Groups[0].Commands[0];
            Assert.Null(session.Activate(new[] { loop }));
            WaitUntil(() => loop.Process.Snapshot.State == ProcessState.Running, "loop running", loop.Process);
            const string reason = "1 command(s) are running or have leftover processes.";

            Assert.Equal(reason, session.ReplaceBlocker());
            Assert.Equal("Cannot switch to edit mode: " + reason, session.SwitchToEdit());
            Assert.Equal(SessionMode.Run, session.Mode);
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void A_command_with_leftover_processes_gives_the_same_reason()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        // The leader exits at once and leaves its background sleep behind; with the default "track" leftovers, that is tracked.
        CmdrSession session = OpenWith(dir, Group("g", GroupMode.Parallel, Sh("left", "sleep 30 & echo started")));
        try
        {
            CommandEntry left = session.Groups[0].Commands[0];
            Assert.Null(session.Activate(new[] { left }));
            WaitUntil(() => left.Process.Snapshot.HasLeftovers, "leftovers tracked", left.Process);

            Assert.Equal("1 command(s) are running or have leftover processes.", session.ReplaceBlocker());
        }
        finally
        {
            Cleanup(session);
        }
    }
}
