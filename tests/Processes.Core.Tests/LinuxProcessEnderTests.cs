using System.Diagnostics;

namespace Processes.Core.Tests;

// Only processes that a test starts itself are ever signalled.
public sealed class LinuxProcessEnderTests : IDisposable
{
    private readonly List<Process> _children = [];
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("process-ender-");

    public void Dispose()
    {
        foreach (var child in _children)
        {
            if (!child.HasExited) child.Kill();
            child.WaitForExit();
            child.Dispose();
        }

        _folder.Delete(recursive: true);
    }

    private Process Start(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        var child = Process.Start(start)!;
        _children.Add(child);
        return child;
    }

    private Process Sleeper() => Start("/bin/sleep", "30");

    // It reads its input, so it has no child of its own to leave behind.
    private Process Stubborn(string ignored = "TERM HUP")
    {
        var child = Start("/bin/sh", "-c", $"trap '' {ignored}; echo ready; read line");
        Assert.Equal("ready", child.StandardOutput.ReadLine());
        return child;
    }

    private static ProcessKey Key(Process child) =>
        new("", child.Id, ProcFile.ParseStat(File.ReadAllBytes($"/proc/{child.Id}/stat"))!.Value.StartTicks);

    private static void Ends(Process child) => Assert.True(child.WaitForExit(5000), "The process still runs.");

    private static void Runs(Process child) => Assert.False(child.WaitForExit(200), "The process has ended.");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChildIsAskedToEnd(bool withoutPidfd)
    {
        if (!OperatingSystem.IsLinux()) return;
        var child = Sleeper();
        var result = Assert.Single(await new LinuxProcessEnder { WithoutPidfd = withoutPidfd }.EndAsync([Key(child)], false, default));
        Assert.Equal(EndOutcome.Signalled, result.Outcome);
        Ends(child);
        Assert.Equal(128 + 15, child.ExitCode);
    }

    [Fact]
    public async Task OnlyForceEndsAProcessThatIgnoresTheRequest()
    {
        if (!OperatingSystem.IsLinux()) return;
        var child = Stubborn();
        var ender = new LinuxProcessEnder();
        Assert.Equal(EndOutcome.Signalled, Assert.Single(await ender.EndAsync([Key(child)], false, default)).Outcome);
        Runs(child);
        Assert.Equal(EndOutcome.Signalled, Assert.Single(await ender.EndAsync([Key(child)], true, default)).Outcome);
        Ends(child);
        Assert.Equal(128 + 9, child.ExitCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProcessThatIgnoresTermOnlyIsHungUpAsAnInteractiveShellNeeds(bool script)
    {
        if (!OperatingSystem.IsLinux()) return;
        var child = Stubborn("TERM");
        if (script) Assert.Equal((0, $"{child.Id} ended\n"), Script(false, "", Key(child)));
        else await new LinuxProcessEnder().EndAsync([Key(child)], false, default);
        Ends(child);
        Assert.Equal(128 + 1, child.ExitCode);
    }

    [Fact]
    public void WithTheTerminalTheScriptIsQuiet()
    {
        if (!OperatingSystem.IsLinux()) return;
        var child = Sleeper();
        Assert.Equal((0, ""), Script(false, "set -- quiet \"$@\"\n", Key(child)));
        Ends(child);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnotherStartTimeIsAnotherProcess(bool withoutPidfd)
    {
        if (!OperatingSystem.IsLinux()) return;
        var child = Sleeper();
        var key = Key(child);
        var result = Assert.Single(await new LinuxProcessEnder { WithoutPidfd = withoutPidfd }
            .EndAsync([key with { Started = key.Started + 1 }], true, default));
        Assert.Equal(EndOutcome.Gone, result.Outcome);
        Runs(child);
    }

    [Fact]
    public async Task AnEndedProcessIsGone()
    {
        if (!OperatingSystem.IsLinux()) return;
        var child = Sleeper();
        var key = Key(child);
        child.Kill();
        Ends(child);
        Assert.Equal(EndOutcome.Gone, Assert.Single(await new LinuxProcessEnder().EndAsync([key], false, default)).Outcome);
    }

    [Fact]
    public async Task TheKeysAreTakenInOrderAndAFailureStopsNothing()
    {
        if (!OperatingSystem.IsLinux()) return;
        var first = Key(Sleeper());
        var second = Key(Sleeper());
        var sent = new List<int>();
        var ender = new LinuxProcessEnder
        {
            // Nothing is sent: the second process is refused.
            Send = (pid, _) => { sent.Add(pid); return pid == second.Pid ? 1 : 0; },
        };
        ProcessKey[] keys =
        [
            second, new("fedora", first.Pid, first.Started), new("", 0, 0), new("", 1, first.Started), new("", -1, 0), first,
        ];
        var results = await ender.EndAsync(keys, false, default);
        Assert.Equal(keys, results.Select(result => result.Key));
        Assert.Equal([EndOutcome.Denied, EndOutcome.Failed, EndOutcome.Failed, EndOutcome.Failed, EndOutcome.Failed, EndOutcome.Signalled],
            results.Select(result => result.Outcome));
        Assert.Equal([second.Pid, first.Pid], sent);
    }

    [Fact]
    public void TheElevatedCommandHasTheValuesAsArgumentsOnly()
    {
        ProcessKey[] keys = [new("", 12, 345), new("", 67, 8)];
        var quiet = LinuxProcessEnder.Elevated(keys, false, false);
        Assert.Equal("/usr/bin/sudo", quiet.FileName);
        Assert.Equal("C", quiet.Environment["LC_ALL"]);
        Assert.True(quiet.RedirectStandardOutput && quiet.RedirectStandardError);
        var arguments = quiet.ArgumentList.ToArray();
        Assert.Equal(["-n", "/bin/sh", "-c"], arguments[..3]);
        Assert.Equal(["cmdr-end", "TERM", "12:345", "67:8"], arguments[4..]);

        var asking = LinuxProcessEnder.Elevated(keys, true, true);
        Assert.False(asking.RedirectStandardOutput || asking.RedirectStandardError);
        Assert.Equal("/bin/sh", asking.ArgumentList[0]);
        Assert.Equal(arguments[3], asking.ArgumentList[2]);
        Assert.Equal(["cmdr-end", "quiet", "KILL", "12:345", "67:8"], asking.ArgumentList.Skip(3));

        foreach (var key in new ProcessKey[] { new("fedora", 12, 1), new("", 1, 1), new("", 0, 1), new("", -5, 1), new("", 12, -1) })
            Assert.Throws<ArgumentException>(() => LinuxProcessEnder.Elevated([key], false, false));
    }

    // The script as sudo would run it, but with our own rights. A prelude can stand in for what the system would do.
    private static (int Code, string Output) Script(bool force, string prelude, params ProcessKey[] keys)
    {
        var elevated = LinuxProcessEnder.Elevated(keys, force, false).ArgumentList.ToArray();
        var start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, RedirectStandardOutput = true };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(prelude + elevated[3]);
        foreach (string argument in elevated[4..]) start.ArgumentList.Add(argument);
        using var shell = Process.Start(start)!;
        string output = shell.StandardOutput.ReadToEnd();
        Assert.True(shell.WaitForExit(5000));
        return (shell.ExitCode, output);
    }

    private Process Renamed(string name)
    {
        string copy = Path.Combine(_folder.FullName, name);
        File.Copy("/bin/sleep", copy);
        var child = Start(copy, "30");
        Assert.StartsWith($"{child.Id} ({name})", File.ReadAllText($"/proc/{child.Id}/stat"));
        return child;
    }

    [Fact]
    public void TheScriptEndsTheProcessesWhateverTheirNames()
    {
        if (!OperatingSystem.IsLinux()) return;
        var plain = Sleeper();
        var parentheses = Renamed("a) S 1 (b");
        var lines = Renamed("a)\nS 1 (b");
        var other = Sleeper();
        ProcessKey[] keys = [Key(plain), Key(parentheses), Key(lines), Key(other) with { Started = 1 }];
        var (code, output) = Script(false, "", keys);
        Assert.Equal(0, code);
        Assert.Equal($"{plain.Id} ended\n{parentheses.Id} ended\n{lines.Id} ended\n{other.Id} gone\n", output);
        Ends(plain);
        Ends(parentheses);
        Ends(lines);
        Runs(other);
        Assert.Equal([EndOutcome.Signalled, EndOutcome.Signalled, EndOutcome.Signalled, EndOutcome.Gone],
            LinuxProcessEnder.ParseElevated(output, keys).Select(result => result.Outcome));
    }

    [Fact]
    public void TheScriptForcesAndSaysWhatIsGone()
    {
        if (!OperatingSystem.IsLinux()) return;
        var stubborn = Stubborn();
        var ended = Sleeper();
        var gone = Key(ended);
        ended.Kill();
        Ends(ended);
        var key = Key(stubborn);
        Assert.Equal((0, $"{key.Pid} ended\n"), Script(false, "", key));
        Runs(stubborn);
        Assert.Equal((0, $"{gone.Pid} gone\n{key.Pid} ended\n"), Script(true, "", gone, key));
        Ends(stubborn);
        Assert.Equal(128 + 9, stubborn.ExitCode);
    }

    [Fact]
    public void TheScriptSaysWhatIsRefusedAndGoesOn()
    {
        if (!OperatingSystem.IsLinux()) return;
        var refused = Sleeper();
        var allowed = Sleeper();
        // A kill that refuses the first process.
        string prelude = $"kill() {{ [ \"$3\" != {refused.Id} ] && command kill \"$@\"; }}\n";
        var (code, output) = Script(false, prelude, Key(refused), Key(allowed));
        Assert.Equal(1, code);
        Assert.Equal($"{refused.Id} denied\n{allowed.Id} ended\n", output);
        Ends(allowed);
        Runs(refused);
    }

    [Fact]
    public void TheOutputGivesAResultForEachKey()
    {
        ProcessKey[] keys = [new("", 10, 1), new("", 11, 1), new("", 12, 1), new("", 13, 1)];
        var results = LinuxProcessEnder.ParseElevated("noise\n12 denied\n10 ended\r\n11 gone\n99 ended\n", keys);
        Assert.Equal(keys, results.Select(result => result.Key));
        Assert.Equal([EndOutcome.Signalled, EndOutcome.Gone, EndOutcome.Denied, EndOutcome.Failed], results.Select(result => result.Outcome));
    }
}
