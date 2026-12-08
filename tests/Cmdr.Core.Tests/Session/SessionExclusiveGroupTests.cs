using System.Text.Json;
using Cmdr.Core.Config;
using Cmdr.Core.Processes;
using Cmdr.Core.Session;
using Cmdr.Core.Tests.Config;
using Shared.Processes;
using static Cmdr.Core.Tests.Processes.ProcessTestHelpers;
using static Cmdr.Core.Tests.Session.SessionTestHelpers;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Core.Tests.Session;

/// <summary>
/// Exclusive groups: one child at a time (starts are refused while another child is active), no switching, a group cannot run as a
/// whole, and a restart covers only the active child (Linux only).
/// </summary>
public class SessionExclusiveGroupTests
{
    private const string Order = "order.txt";

    private static GroupSpec Excl(string name, params ItemSpec[] items) => new() { Name = name, Mode = GroupMode.Exclusive, Items = items.ToList() };

    private static GroupSpec Par(string name, params ItemSpec[] items) => new() { Name = name, Mode = GroupMode.Parallel, Items = items.ToList() };

    private static GroupSpec Seq(string name, params ItemSpec[] items) => new() { Name = name, Mode = GroupMode.Sequential, Items = items.ToList() };

    /// <summary>A command that appends its marker to the shared order file and exits.</summary>
    private static CommandSpec Mark(TempDir dir, string name, string marker) =>
        Sh(name, $"echo {marker} >> '{dir.File(Order)}'; exit 0");

    private static string[] OrderLines(TempDir dir) =>
        File.Exists(dir.File(Order)) ? File.ReadAllLines(dir.File(Order)) : Array.Empty<string>();

    [Fact]
    public void SecondChildRefusedWhileFirstRuns_AndStartsAfterFirstExits()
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

            Assert.Equal("Cannot start 'b': 'a' in exclusive group 'E' is still running.", session.Activate(new[] { b }));
            Assert.Equal(ProcessState.NotStarted, b.Process.Snapshot.State);

            Assert.Null(session.Stop(new[] { a }));
            WaitUntil(() => a.Process.CanStart, "a to exit", a.Process);

            Assert.Null(session.Activate(new[] { b }));
            WaitUntil(() => b.Process.Snapshot.State == ProcessState.Running, "b running", b.Process);
            Assert.Equal(ProcessState.Exited, a.Process.Snapshot.State);
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void TwoCommandsOfExclusiveGroupActivatedTogether_AreRefused()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Excl("E", Sleeper("a"), Sleeper("b")));
        try
        {
            GroupEntry e = session.Groups[0];

            Assert.Equal(
                "Only one item of exclusive group 'E' can run at a time.",
                session.Activate(new[] { e.Commands[0], e.Commands[1] }));
            Assert.All(e.Commands, c => Assert.Equal(ProcessState.NotStarted, c.Process.Snapshot.State));
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void ParallelGroupChild_EnterStartsBothCommands_OtherChildRefused_CommandInsideItAllowed()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Excl("E", Par("p", Sleeper("p1"), Sleeper("p2")), Sleeper("c")));
        try
        {
            GroupEntry e = session.Groups[0];
            GroupEntry p = e.Groups[0];
            CommandEntry p1 = p.Commands[0];
            CommandEntry p2 = p.Commands[1];
            CommandEntry c = e.Commands[0];

            Assert.Null(session.Activate(p));
            WaitUntil(
                () => p1.Process.Snapshot.State == ProcessState.Running && p2.Process.Snapshot.State == ProcessState.Running,
                "p1 and p2 running",
                p1.Process);

            Assert.Equal("Cannot start 'c': 'p1' in exclusive group 'E' is still running.", session.Activate(new[] { c }));
            Assert.Equal(ProcessState.NotStarted, c.Process.Snapshot.State);

            // Inside the parallel child, a command that is not running starts: the exclusive group has no other active child.
            Assert.Null(session.Stop(new[] { p2 }));
            WaitUntil(() => p2.Process.CanStart, "p2 to exit", p2.Process);
            Assert.Null(session.Activate(new[] { p2 }));
            WaitUntil(() => p2.Process.Snapshot.State == ProcessState.Running, "p2 running again", p2.Process);
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void SequentialChildWithRunningStep_BlocksOtherChildren()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Excl("E", Seq("s", Sleeper("s1"), Mark(dir, "s2", "s2")), Sleeper("c")));
        try
        {
            GroupEntry e = session.Groups[0];
            GroupEntry s = e.Groups[0];
            CommandEntry s1 = s.Commands[0];
            CommandEntry c = e.Commands[0];

            Assert.Null(session.Activate(s));
            WaitUntil(() => s1.Process.Snapshot.State == ProcessState.Running, "s1 running", s1.Process);

            Assert.Equal("Cannot start 'c': 's1' in exclusive group 'E' is still running.", session.Activate(new[] { c }));
            Assert.Equal(ProcessState.NotStarted, c.Process.Snapshot.State);

            Assert.Null(session.Stop(new[] { s1 }));
            // The run ends when it is cancelled; s1 blocks c until it has exited.
            WaitUntil(() => !s.IsSequenceRunning, "sequence to end", s1.Process);
            WaitForExited(s1.Process);
            Assert.Null(session.Activate(new[] { c }));
            WaitUntil(() => c.Process.Snapshot.State == ProcessState.Running, "c running", c.Process);
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void Nested_InnerChildBlocksSiblingsAndOuterChildren_NotOtherCommandsOfTheMiddleGroup()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Excl(
            "E1",
            Par("p", Excl("E2", Sleeper("a"), Sleeper("b")), Sleeper("d")),
            Sleeper("c")));
        try
        {
            GroupEntry e1 = session.Groups[0];
            GroupEntry p = e1.Groups[0];
            GroupEntry e2 = p.Groups[0];
            CommandEntry a = e2.Commands[0];
            CommandEntry b = e2.Commands[1];
            CommandEntry d = p.Commands[0];
            CommandEntry c = e1.Commands[0];

            Assert.Null(session.Activate(new[] { a }));
            WaitUntil(() => a.Process.Snapshot.State == ProcessState.Running, "a running", a.Process);

            Assert.Equal("Cannot start 'b': 'a' in exclusive group 'E2' is still running.", session.Activate(new[] { b }));
            Assert.Equal("Cannot start 'c': 'a' in exclusive group 'E1' is still running.", session.Activate(new[] { c }));
            Assert.Equal(ProcessState.NotStarted, b.Process.Snapshot.State);
            Assert.Equal(ProcessState.NotStarted, c.Process.Snapshot.State);

            Assert.Null(session.Activate(new[] { d }));
            WaitUntil(() => d.Process.Snapshot.State == ProcessState.Running, "d running", d.Process);
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void EnterOnExclusiveGroup_ReportsItStartsNothing()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Excl("E", Sleeper("a"), Sleeper("b")));
        try
        {
            GroupEntry e = session.Groups[0];

            Assert.Equal("Group 'E' is exclusive: start one of its items.", session.Activate(e));
            Assert.All(e.Commands, c => Assert.Equal(ProcessState.NotStarted, c.Process.Snapshot.State));
            Assert.Empty(session.InputsForActivate(e));
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void EnterOnParallelParentOfExclusiveGroup_StartsOnlyTheOtherCommands()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Par("g", Excl("E", Sleeper("a"), Sleeper("b")), Sleeper("x")));
        try
        {
            GroupEntry g = session.Groups[0];
            CommandEntry a = g.Groups[0].Commands[0];
            CommandEntry b = g.Groups[0].Commands[1];
            CommandEntry x = g.Commands[0];

            Assert.Null(session.Activate(g));
            WaitUntil(() => x.Process.Snapshot.State == ProcessState.Running, "x running", x.Process);
            Assert.Equal(ProcessState.NotStarted, a.Process.Snapshot.State);
            Assert.Equal(ProcessState.NotStarted, b.Process.Snapshot.State);
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void EnterOnSequentialParentOfExclusiveGroup_RunsTheOtherStepsOnly()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Seq("s", Excl("E", Sleeper("a"), Sleeper("b")), Mark(dir, "y", "y")));
        try
        {
            GroupEntry s = session.Groups[0];

            Assert.Null(session.Activate(s));
            WaitUntil(() => !s.IsSequenceRunning, "sequence to end");

            Assert.Equal(new[] { "y" }, OrderLines(dir));
            Assert.All(s.Groups[0].Commands, c => Assert.Equal(ProcessState.NotStarted, c.Process.Snapshot.State));
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void EnterOnExclusiveGroupWithStoppingCommand_KillsItAndStartsNothing()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Excl(
            "E",
            Sh("stubborn", "trap '' INT; echo ready; while :; do sleep 0.1; done"),
            Sleeper("idle")));
        GroupEntry e = session.Groups[0];
        CommandEntry stubborn = e.Commands[0];
        CommandEntry idle = e.Commands[1];
        try
        {
            Assert.Null(session.Activate(new[] { stubborn }));
            WaitForText(stubborn.Process, "ready");
            Assert.Null(session.Stop(new[] { stubborn }));
            WaitUntil(() => stubborn.Process.Snapshot.State == ProcessState.Stopping, "the stop to be requested", stubborn.Process);

            Assert.Null(session.Activate(e));

            WaitUntil(() => stubborn.Process.Snapshot.State == ProcessState.Exited, "the stubborn command to be killed", stubborn.Process);
            Assert.Equal(ProcessState.NotStarted, idle.Process.Snapshot.State);
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public async Task RestartOfExclusiveGroup_RestartsItsActiveChildOnly()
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
            int oldRunId = a.Process.RunId;

            Assert.Null(await session.RestartAsync(e));

            WaitUntil(
                () => a.Process.Snapshot.State == ProcessState.Running && a.Process.RunId != oldRunId,
                "a restarted",
                a.Process);
            Assert.Equal(ProcessState.NotStarted, b.Process.Snapshot.State);
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public async Task RestartOfExclusiveGroupWithNothingRunning_StartsNothing()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Excl("E", Sleeper("a"), Sleeper("b")));
        try
        {
            GroupEntry e = session.Groups[0];

            Assert.Null(await session.RestartAsync(e));

            Assert.Empty(session.ActiveEntries);
            Assert.All(e.Commands, c => Assert.Equal(ProcessState.NotStarted, c.Process.Snapshot.State));
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public async Task RestartOfParallelParentOfExclusiveGroup_RestartsActiveChildAndSiblingsNotOtherChildren()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Par("g", Excl("E", Sleeper("a"), Sleeper("b")), Sleeper("x")));
        try
        {
            GroupEntry g = session.Groups[0];
            CommandEntry a = g.Groups[0].Commands[0];
            CommandEntry b = g.Groups[0].Commands[1];
            CommandEntry x = g.Commands[0];

            Assert.Null(session.Activate(new[] { a }));
            Assert.Null(session.Activate(new[] { x }));
            WaitUntil(
                () => a.Process.Snapshot.State == ProcessState.Running && x.Process.Snapshot.State == ProcessState.Running,
                "a and x running",
                a.Process);
            int oldA = a.Process.RunId;
            int oldX = x.Process.RunId;

            Assert.Null(await session.RestartAsync(g));

            WaitUntil(
                () => a.Process.Snapshot.State == ProcessState.Running && a.Process.RunId != oldA
                    && x.Process.Snapshot.State == ProcessState.Running && x.Process.RunId != oldX,
                "a and x restarted",
                a.Process);
            Assert.Equal(ProcessState.NotStarted, b.Process.Snapshot.State);
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void RestartStarts_FollowTheActiveChild()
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

            Assert.Equal(new[] { a }, session.RestartStarts(e));
            Assert.Empty(session.InputsForRestart(e));
            Assert.Empty(session.RestartStarts(new[] { b }));
            Assert.Equal(new[] { a }, session.RestartStarts(new[] { a }));
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void ExclusiveGroupConfig_ValidatesAndSavesAsFormatVersion2()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        CmdrSession session = OpenWith(dir, Excl("E", Sleeper("a"), Sleeper("b")));
        try
        {
            Assert.Empty(session.Validate());
            Assert.Equal(2, session.BuildConfig().Version);

            session.Save();

            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(dir.File("cmdr.json")));
            Assert.Equal(2, document.RootElement.GetProperty("version").GetInt32());
        }
        finally
        {
            Cleanup(session);
        }
    }

    [Fact]
    public void DeclaredVersion1_IsKeptBySave_AndRaisedWhenAGroupBecomesExclusive()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("cmdr.json"), """{ "version": 1, "groups": [ { "name": "g", "items": [ { "name": "a", "program": "true" } ] } ] }""");
        CmdrSession session = CmdrSession.Load(dir.File("cmdr.json"), SessionMode.Edit);
        try
        {
            Assert.Equal(1, session.BuildConfig().Version);

            session.UpdateGroup(session.Groups[0], Settings("g", GroupMode.Exclusive), parent: null);

            Assert.Empty(session.Validate());
            Assert.Equal(2, session.BuildConfig().Version);
        }
        finally
        {
            Cleanup(session);
        }
    }
}
