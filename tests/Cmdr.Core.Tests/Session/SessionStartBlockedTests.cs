using Cmdr.Core.Config;
using Cmdr.Core.Processes;
using Cmdr.Core.Session;
using Cmdr.Core.Tests.Config;
using static Cmdr.Core.Tests.Processes.ProcessTestHelpers;
using static Cmdr.Core.Tests.Session.SessionTestHelpers;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Core.Tests.Session;

/// <summary>
/// <see cref="CmdrSession.IsStartBlocked(CommandEntry)"/> and <see cref="CmdrSession.IsStartBlocked(GroupEntry)"/>: a command or group
/// that could start by itself, but is held back by something else that is active (Linux only).
/// </summary>
public class SessionStartBlockedTests
{
    private static GroupSpec Excl(string name, params ItemSpec[] items) => new() { Name = name, Mode = GroupMode.Exclusive, Items = items.ToList() };

    private static GroupSpec Par(string name, params ItemSpec[] items) => new() { Name = name, Mode = GroupMode.Parallel, Items = items.ToList() };

    private static GroupSpec Seq(string name, params ItemSpec[] items) => new() { Name = name, Mode = GroupMode.Sequential, Items = items.ToList() };

    [Fact]
    public void NothingRunning_NothingIsBlocked()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Excl("E", Sleeper("a"), Sleeper("b")), Seq("S", Sleeper("s1"), Sleeper("s2")));
        try
        {
            Assert.All(session.Groups[0].AllCommands, c => Assert.False(session.IsStartBlocked(c)));
            Assert.All(session.Groups[1].AllCommands, c => Assert.False(session.IsStartBlocked(c)));
            Assert.All(session.Groups, g => Assert.False(session.IsStartBlocked(g)));
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void NothingRunning_InEditMode_NothingIsBlockedAndNothingStarts()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, SessionMode.Edit, Excl("E", Sleeper("a"), Sleeper("b")));
        try
        {
            GroupEntry e = session.Groups[0];

            Assert.All(e.Commands, c => Assert.False(session.IsStartBlocked(c)));
            Assert.False(session.IsStartBlocked(e));
            Assert.All(e.Commands, c => Assert.Equal(ProcessState.NotStarted, c.Process.Snapshot.State));
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void ExclusiveGroup_SiblingOfRunningCommandIsBlocked_RunningCommandAndGroupAreNot()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Excl("E", Sleeper("a"), Sleeper("b")));
        try
        {
            GroupEntry e = session.Groups[0];
            CommandEntry a = e.Commands[0];
            CommandEntry b = e.Commands[1];

            Assert.Null(session.Activate(new[] { a }));
            WaitUntil(() => a.Process.Snapshot.State == ProcessState.Running, "a running", a.Process);

            Assert.True(session.IsStartBlocked(b));
            Assert.False(session.IsStartBlocked(a));
            Assert.False(session.IsStartBlocked(e));
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void ExclusiveGroup_SubGroupsOfRunningCommand_SiblingSubGroupAndItsCommandAreBlocked()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Excl("E", Par("G1", Sleeper("x")), Par("G2", Sleeper("y"))));
        try
        {
            GroupEntry e = session.Groups[0];
            GroupEntry g1 = e.Groups[0];
            GroupEntry g2 = e.Groups[1];
            CommandEntry x = g1.Commands[0];
            CommandEntry y = g2.Commands[0];

            Assert.Null(session.Activate(new[] { x }));
            WaitUntil(() => x.Process.Snapshot.State == ProcessState.Running, "x running", x.Process);

            Assert.True(session.IsStartBlocked(g2));
            Assert.True(session.IsStartBlocked(y));
            Assert.False(session.IsStartBlocked(g1));
            Assert.False(session.IsStartBlocked(e));
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void SequentialGroup_NestedGroupAndCommandAreBlockedWhileItsStepRuns_StepIsNot()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Seq("S", Sleeper("s1"), Sleeper("s2"), Par("N", Sleeper("n"))));
        try
        {
            GroupEntry s = session.Groups[0];
            GroupEntry n = s.Groups[0];
            CommandEntry s1 = s.Commands[0];
            CommandEntry nCommand = n.Commands[0];

            Assert.Null(session.Activate(new[] { s1 }));
            WaitUntil(() => s1.Process.Snapshot.State == ProcessState.Running, "s1 running", s1.Process);

            Assert.True(session.IsStartBlocked(n));
            Assert.True(session.IsStartBlocked(nCommand));
            Assert.False(session.IsStartBlocked(s1));
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void ParallelGroup_SiblingOfStartedCommandIsNotBlocked()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Par("P", Sleeper("p1"), Sleeper("p2")));
        try
        {
            GroupEntry p = session.Groups[0];
            CommandEntry p1 = p.Commands[0];
            CommandEntry p2 = p.Commands[1];

            Assert.Null(session.Activate(new[] { p1 }));
            WaitUntil(() => p1.Process.Snapshot.State == ProcessState.Running, "p1 running", p1.Process);

            Assert.False(session.IsStartBlocked(p2));
            Assert.False(session.IsStartBlocked(p));
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void CommandQueuedInRunningSequence_IsNotBlocked()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Seq("S", Sleeper("s1"), Sleeper("s2")));
        try
        {
            GroupEntry s = session.Groups[0];
            CommandEntry s1 = s.Commands[0];
            CommandEntry s2 = s.Commands[1];

            Assert.Null(session.Activate(s));
            WaitUntil(() => s1.Process.Snapshot.State == ProcessState.Running && s2.IsQueued, "s1 running and s2 queued", s1.Process);

            Assert.False(session.IsStartBlocked(s2));
        }
        finally
        {
            Cleanup(session);
        }
    }
}
