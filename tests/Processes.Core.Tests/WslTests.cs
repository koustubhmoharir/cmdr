using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Processes.Core.Tests;

public sealed class WslTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wsl-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private const string Verbose = "  NAME                   STATE           VERSION\r\n"
        + "* FedoraLinux-44         Running         2\r\n  Ubuntu_22.04           Stopped         2\r\n  old                    Running         1\r\n";

    private static byte[] Bytes(string text, string encoding) => encoding switch
    {
        "utf8" => Encoding.UTF8.GetBytes(text),
        "utf8-bom" => [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text)],
        "utf16" => Encoding.Unicode.GetBytes(text),
        _ => [.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes(text)],
    };

    private static FakeWslHost Lists(string running, string verbose, string encoding = "utf8") => new()
    {
        Answer = arguments => new(0, Bytes(arguments.Contains("--verbose") ? verbose : running, encoding), []),
    };

    [Theory]
    [InlineData("utf8")]
    [InlineData("utf8-bom")]
    [InlineData("utf16")]
    [InlineData("utf16-bom")]
    public async Task TheRunningDistrosOfVersion2AreGivenOn(string encoding)
    {
        var host = Lists("FedoraLinux-44\r\nold\r\nUbuntu_22.04\r\n\r\n", Verbose, encoding);

        Assert.Equal(["FedoraLinux-44", "Ubuntu_22.04"], await new Wsl(host).RunningAsync(default));
        Assert.Equal(["--list --running --quiet", "--list --verbose"], host.Calls);
    }

    [Theory]
    [InlineData("  名称            状态            版本\r\n* deb             正在运行        2\r\n")]
    [InlineData("  NOM    ÉTAT    VERSION\n  deb    En cours d'exécution    2\n")]
    [InlineData("\n\n  deb Running 2")]
    public async Task ATranslatedHeadingAndStateAreNoHindrance(string verbose)
    {
        foreach (string encoding in (string[])["utf8", "utf16"])
            Assert.Equal(["deb"], await new Wsl(Lists("deb\n", verbose, encoding)).RunningAsync(default));
    }

    [Fact]
    public async Task VersionsAreAskedAgainOnlyForANameWithoutOne()
    {
        string running = "a\n", verbose = "a Running 2\nb Stopped 1\n";
        var host = new FakeWslHost { Answer = arguments => FakeWslHost.Out(arguments.Contains("--verbose") ? verbose : running) };
        var wsl = new Wsl(host);
        Assert.Equal(["a"], await wsl.RunningAsync(default));
        running = "b\na\n";
        Assert.Equal(["a"], await wsl.RunningAsync(default));
        Assert.Equal(1, host.Calls.Count(call => call == "--list --verbose"));

        running = "c\na\n";
        verbose = "a Running 2\nc Running 2\n";
        Assert.Equal(["c", "a"], await wsl.RunningAsync(default));
        Assert.Equal(2, host.Calls.Count(call => call == "--list --verbose"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public async Task AnErrorExitMeansNoneRunning(int code)
    {
        var host = new FakeWslHost { Answer = _ => FakeWslHost.Out("There are no running distributions.\r\n", code) };
        Assert.Empty(await new Wsl(host).RunningAsync(default));
        Assert.Single(host.Calls);
    }

    [Fact]
    public async Task WithoutVersionsNothingIsGivenOnAndTheyAreAskedAgain()
    {
        var host = new FakeWslHost
        {
            Answer = arguments => arguments.Contains("--verbose") ? FakeWslHost.Out("a Running 2\n", 1) : FakeWslHost.Out("a\n"),
        };
        var wsl = new Wsl(host);
        Assert.Empty(await wsl.RunningAsync(default));
        Assert.Empty(await wsl.RunningAsync(default));
        Assert.Equal(2, host.Calls.Count(call => call == "--list --verbose"));
    }

    [Fact]
    public async Task NoDistroAndOddNamesAreLeftOut()
    {
        Assert.Empty(await new Wsl(Lists("", Verbose)).RunningAsync(default));

        string running = "-x\nmy distro\na;b\n$(x)\nä\nWindows Subsystem for Linux has no installed distributions.\nok.1-b_2\n";
        var wsl = new Wsl(Lists(running, "-x Running 2\nmy Running 2\na;b Running 2\nok.1-b_2 Running 2\n"));
        Assert.Equal(["ok.1-b_2"], await wsl.RunningAsync(default));
    }

    [Theory]
    [InlineData("Ubuntu-22.04", true)]
    [InlineData("docker-desktop", true)]
    [InlineData("a_b", true)]
    [InlineData("", false)]
    [InlineData("-d", false)]
    [InlineData("a b", false)]
    [InlineData("a\"b", false)]
    [InlineData("a\nb", false)]
    [InlineData("a/b", false)]
    [InlineData("é", false)]
    public async Task OnlyPlainNamesAreGivenToWsl(string name, bool good)
    {
        Assert.Equal(good, Wsl.IsDistroName(name));
        var host = new FakeWslHost { Answer = _ => FakeWslHost.Out("") };
        var wsl = new Wsl(host);
        Assert.Equal(good, (await wsl.TerminateAsync(name, default)).Success);
        Assert.Equal(good ? [$"--terminate {name}"] : [], host.Calls);
        if (!good)
            Assert.Throws<ArgumentException>(() => wsl.Shell(name));
    }

    [Fact]
    public void AShellRunsAsRootWithTheArgumentsOfItsScript()
    {
        var start = new Wsl(new WslExe()).Shell("fedora", "TERM", "12:3");

        Assert.EndsWith("wsl.exe", start.FileName);
        Assert.Equal(["-d", "fedora", "-u", "root", "--cd", "/", "--exec", "/bin/sh", "-s", "TERM", "12:3"], start.ArgumentList);
        Assert.Equal("1", start.Environment["WSL_UTF8"]);
        Assert.True(start.RedirectStandardInput && start.RedirectStandardOutput && start.RedirectStandardError && start.CreateNoWindow);
        Assert.False(start.UseShellExecute);
        Assert.Empty(start.StandardInputEncoding!.Preamble.ToArray());
    }

    [Fact]
    public async Task ACommandThatFailsSaysWhatWslSaid()
    {
        var host = new FakeWslHost { Answer = _ => new(-1, Encoding.Unicode.GetBytes("There is no distribution.\r\nCode: X\r\n"), []) };
        var wsl = new Wsl(host);
        Assert.Equal(new WslResult(false, "There is no distribution. Code: X"), await wsl.TerminateAsync("gone", default));
        Assert.Equal(new WslResult(false, "There is no distribution. Code: X"), await wsl.ShutDownAsync(default));
        Assert.Equal(["--terminate gone", "--shutdown"], host.Calls);

        host.Answer = _ => new(3, [], []);
        Assert.Equal("wsl.exe ended with exit code 3.", (await wsl.ShutDownAsync(default)).Error);
        host.Broken = true;
        Assert.Equal(new WslResult(false, "wsl.exe did not end."), await wsl.ShutDownAsync(default));
        host.Broken = false;
        host.Answer = _ => FakeWslHost.Out("The operation completed successfully.\n");
        Assert.Equal(new WslResult(true, ""), await wsl.ShutDownAsync(default));
    }

    // /bin/sh stands for wsl.exe, and a script for what it does.
    private string Script(string body)
    {
        string path = Path.Combine(_folder, $"{Guid.NewGuid():N}.sh");
        File.WriteAllText(path, body + "\n");
        return path;
    }

    [Fact]
    public async Task ARunHasItsInputClosedAndGivesOutputErrorsAndExitCode()
    {
        if (!OperatingSystem.IsLinux()) return;
        var run = await new WslExe("/bin/sh").RunAsync([Script("cat; printf 'u%s' \"$WSL_UTF8\"; echo bad >&2; exit 3")], default);

        Assert.Equal((3, "u1", "bad\n"), (run.ExitCode, Encoding.UTF8.GetString(run.Output), Encoding.UTF8.GetString(run.Error)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunThatDoesNotEndIsKilled(bool cancelled)
    {
        if (!OperatingSystem.IsLinux()) return;
        string pid = Path.Combine(_folder, "pid");
        var exe = new WslExe("/bin/sh") { Timeout = TimeSpan.FromSeconds(cancelled ? 20 : 1) };
        using var cancel = new CancellationTokenSource();
        var run = exe.RunAsync([Script($"echo $$ > '{pid}'; exec sleep 30")], cancel.Token);
        if (cancelled)
        {
            Wait.Until(() => File.Exists(pid) && File.ReadAllText(pid).EndsWith('\n'), "not started");
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<IOException>(() => run);
            Assert.Contains("did not end within 1 seconds", failure.Message);
        }

        Wait.Gone(int.Parse(File.ReadAllText(pid), CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task AWslThatIsNotThereIsAFailure()
    {
        var exe = new WslExe(Path.Combine(_folder, "wsl.exe"));
        var failure = await Assert.ThrowsAsync<IOException>(() => exe.RunAsync(["--shutdown"], default));
        Assert.StartsWith("Cannot start wsl.exe", failure.Message);
    }
}
