using System.Diagnostics;

namespace Processes.Core.Tests;

// A distro is a /bin/sh of this system, as the current user. Only processes that a test starts itself are ever signalled.
public sealed class WslProcessEnderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wsl-ender-").FullName;
    private readonly List<Process> _children = [];
    private readonly FakeWslHost _host = new();

    public void Dispose()
    {
        foreach (var child in _children)
        {
            if (!child.HasExited) child.Kill();
            child.WaitForExit(5000);
            child.Dispose();
        }

        Directory.Delete(_folder, recursive: true);
    }

    private Process Start(string program, params string[] arguments)
    {
        var start = FakeWslHost.Command(program, arguments);
        start.RedirectStandardError = false;
        var child = Process.Start(start)!;
        _children.Add(child);
        return child;
    }

    private Process Sleeper() => Start("/bin/sleep", "30");

    // It reads its input, so it has no child of its own to leave behind.
    private Process Stubborn(string ignored)
    {
        var child = Start("/bin/sh", "-c", $"trap '' {ignored}; echo ready; read line");
        Assert.Equal("ready", child.StandardOutput.ReadLine());
        return child;
    }

    private static ProcessKey Key(Process child, string system = "fedora") =>
        new(system, child.Id, ProcFile.ParseStat(File.ReadAllBytes($"/proc/{child.Id}/stat"))!.Value.StartTicks);

    private static void Ends(Process child, int signal)
    {
        Assert.True(child.WaitForExit(5000), "The process still runs.");
        Assert.Equal(128 + signal, child.ExitCode);
    }

    private static void Runs(Process child) => Assert.False(child.WaitForExit(200), "The process has ended.");

    private WslProcessEnder Ender(IProcessEnder? own = null, double timeout = 10) => new(new Wsl(_host), own) { Timeout = TimeSpan.FromSeconds(timeout) };

    private ProcessStartInfo Script(string body)
    {
        string path = Path.Combine(_folder, $"{Guid.NewGuid():N}.sh");
        File.WriteAllText(path, body + "\n");
        return FakeWslHost.Command("/bin/sh", [path]);
    }

    [Fact]
    public async Task ADistrosProcessIsAskedToEndAndThenForced()
    {
        if (!OperatingSystem.IsLinux()) return;
        var plain = Sleeper();
        var shell = Stubborn("TERM");
        var stubborn = Stubborn("TERM HUP");

        var results = await Ender().EndAsync([Key(plain), Key(shell), Key(stubborn)], false, default);

        Assert.All(results, result => Assert.Equal(EndOutcome.Signalled, result.Outcome));
        Ends(plain, 15);
        // It ignores TERM and hears a hang up, as an interactive shell does.
        Ends(shell, 1);
        Runs(stubborn);
        var key = Key(stubborn);
        Assert.Equal(EndOutcome.Signalled, Assert.Single(await Ender().EndAsync([key], true, default)).Outcome);
        Ends(stubborn, 9);
        Assert.Equal(["KILL", $"{stubborn.Id}:{key.Started}"], _host.Shells[^1].Arguments);
    }

    [Fact]
    public async Task APidWithANewOwnerAndAnOddNameAreToldApart()
    {
        if (!OperatingSystem.IsLinux()) return;
        string name = Path.Combine(_folder, "a)\nS 1 (b");
        File.CreateSymbolicLink(name, "/bin/sleep");
        var odd = Start(name, "30");
        var reused = Sleeper();
        var key = Key(reused);

        var results = await Ender().EndAsync([Key(odd), key with { Started = key.Started + 1 }], true, default);

        Assert.Equal([EndOutcome.Signalled, EndOutcome.Gone], results.Select(result => result.Outcome));
        Ends(odd, 9);
        Runs(reused);
    }

    [Fact]
    public async Task EachSystemIsEndedByItsOwnAndAFailureStopsNoOther()
    {
        if (!OperatingSystem.IsLinux()) return;
        var here = Sleeper();
        var there = Sleeper();
        var last = Sleeper();
        var spared = Sleeper();
        _host.Distro = (distro, arguments) => distro == "broken"
            ? FakeWslHost.Command(Path.Combine(_folder, "nothing"), [])
            : FakeWslHost.Command("/bin/sh", ["-s", .. arguments]);
        ProcessKey[] keys = [Key(there), Key(spared, "broken"), Key(here, ""), new("-bad", 50, 1), Key(last, "debian"), new("fedora", 999999999, 1)];

        var results = await Ender(new LinuxProcessEnder()).EndAsync(keys, false, default);

        Assert.Equal(keys, results.Select(result => result.Key));
        Assert.Equal([EndOutcome.Signalled, EndOutcome.Failed, EndOutcome.Signalled, EndOutcome.Failed, EndOutcome.Signalled, EndOutcome.Gone],
            results.Select(result => result.Outcome));
        Assert.StartsWith("Cannot start nothing", results[1].Message);
        Assert.Contains("not passed to wsl.exe", results[3].Message);
        Ends(there, 15);
        Ends(here, 15);
        Ends(last, 15);
        Runs(spared);
        Assert.Equal(["broken", "debian", "fedora"], _host.Shells.Select(shell => shell.Distro).Order());
    }

    [Fact]
    public async Task Pid1AndWhatIsNoProcessAreRefusedWithoutAShell()
    {
        ProcessKey[] keys = [new("fedora", 1, 5), new("fedora", 0, 5), new("fedora", -1, 5), new("fedora", 20, -1)];

        var results = await Ender().EndAsync(keys, true, default);

        Assert.Equal(keys, results.Select(result => result.Key));
        Assert.All(results, result => Assert.Equal(EndOutcome.Failed, result.Outcome));
        Assert.Empty(_host.Shells);
    }

    [Fact]
    public async Task WithoutAnEnderOfItsOwnOrWithOneThatThrowsTheOthersAreStillEnded()
    {
        if (!OperatingSystem.IsLinux()) return;
        var first = Sleeper();
        var second = Sleeper();
        ProcessKey own = new("", 77, 1);

        var results = await Ender().EndAsync([own, Key(first)], false, default);
        Assert.Equal([EndOutcome.Failed, EndOutcome.Signalled], results.Select(result => result.Outcome));

        results = await Ender(new Throwing()).EndAsync([own, Key(second)], false, default);
        Assert.Equal([EndOutcome.Failed, EndOutcome.Signalled], results.Select(result => result.Outcome));
        Assert.Equal("no such luck", results[0].Message);
        Ends(first, 15);
        Ends(second, 15);
    }

    private sealed class Throwing : IProcessEnder
    {
        public Task<IReadOnlyList<EndResult>> EndAsync(IReadOnlyList<ProcessKey> keys, bool force, CancellationToken ct) =>
            throw new InvalidOperationException("no such luck");
    }

    [Fact]
    public async Task WhatWslSaysIsTheMessage()
    {
        if (!OperatingSystem.IsLinux()) return;
        _host.Distro = (distro, _) => distro == "one"
            ? Script("echo 'There is no distribution with the supplied name.'; exit 1")
            : Script("echo 'sh: not found' >&2; exit 127");

        var results = await Ender().EndAsync([new("one", 20, 1), new("two", 21, 1)], false, default);

        Assert.Equal(["There is no distribution with the supplied name.", "sh: not found"], results.Select(result => result.Message));
        Assert.All(results, result => Assert.Equal(EndOutcome.Failed, result.Outcome));
    }

    [Fact]
    public async Task ARunThatDoesNotEndFailsWhatWasNotAnsweredAndNoOtherSystem()
    {
        if (!OperatingSystem.IsLinux()) return;
        var child = Sleeper();
        string pid = Path.Combine(_folder, "pid");
        _host.Distro = (distro, arguments) => distro == "hung"
            ? Script($"echo '20 ended'; echo $$ > '{pid}'; exec sleep 30")
            : FakeWslHost.Command("/bin/sh", ["-s", .. arguments]);

        var results = await Ender(timeout: 1.5).EndAsync([new("hung", 20, 1), new("hung", 21, 1), Key(child)], false, default);

        Assert.Equal([EndOutcome.Signalled, EndOutcome.Failed, EndOutcome.Signalled], results.Select(result => result.Outcome));
        Assert.Contains("did not answer within 1.5 seconds", results[1].Message);
        Ends(child, 15);
        Wait.Gone(int.Parse(File.ReadAllText(pid)));
    }

    [Fact]
    public async Task ManyProcessesGoInSeveralRuns()
    {
        if (!OperatingSystem.IsLinux()) return;
        var child = Sleeper();
        // No system has PIDs that high.
        ProcessKey[] keys = [.. Enumerable.Range(0, 2 * WslProcessEnder.Batch).Select(i => new ProcessKey("fedora", 100_000_000 + i, 1)), Key(child)];

        var results = await Ender(timeout: 60).EndAsync(keys, false, default);

        Assert.Equal(keys, results.Select(result => result.Key));
        Assert.All(results.SkipLast(1), result => Assert.Equal(EndOutcome.Gone, result.Outcome));
        Assert.Equal(EndOutcome.Signalled, results[^1].Outcome);
        Assert.Equal([501, 501, 2], _host.Shells.Select(shell => shell.Arguments.Length));
        Ends(child, 15);
    }

    [Fact]
    public async Task ACancelledCallStartsNothing()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ender().EndAsync([new("fedora", 20, 1)], false, cancel.Token));
        Assert.Empty(_host.Shells);
    }
}
