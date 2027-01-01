using System.Diagnostics;
using System.Text;

namespace Termex.Tests;

// Nothing of zellij or Windows Terminal is started: the launcher is a stand-in.
public class TerminalLaunchTests
{
    private const string TerminalClass = "CASCADIA_HOSTING_WINDOW_CLASS";

    private static readonly HostShell Bash = HostShell.At("/bin/bash");

    [Theory]
    // zellij comes first, whatever else is set.
    [InlineData(false, false, "ZELLIJ=0;WT_SESSION=1;WSL_DISTRO_NAME=U", null, nameof(LaunchTarget.Zellij))]
    [InlineData(true, false, "ZELLIJ=0;WT_SESSION=1", null, nameof(LaunchTarget.Zellij))]
    [InlineData(true, false, "WT_SESSION=1", null, nameof(LaunchTarget.WindowsTerminal))]
    [InlineData(true, false, "", TerminalClass, nameof(LaunchTarget.WindowsTerminal))]
    [InlineData(true, false, "", "ConsoleWindowClass", nameof(LaunchTarget.CurrentTerminal))]
    [InlineData(false, false, "WT_SESSION=1;WSL_DISTRO_NAME=U", null, nameof(LaunchTarget.Wsl))]
    [InlineData(false, false, "WT_SESSION=1", null, nameof(LaunchTarget.CurrentTerminal))]
    [InlineData(false, false, "WSL_DISTRO_NAME=U", null, nameof(LaunchTarget.CurrentTerminal))]
    [InlineData(false, false, "", null, nameof(LaunchTarget.CurrentTerminal))]
    [InlineData(false, true, "ZELLIJ=0;WT_SESSION=1;WSL_DISTRO_NAME=U", null, nameof(LaunchTarget.CurrentTerminal))]
    public void The_target_follows_the_surroundings(bool windows, bool sudo, string variables, string? owner, string expected)
    {
        var fake = new FakeTerminal { Windows = windows, Sudo = sudo, OwnerClass = owner };
        foreach (string pair in variables.Split(';', StringSplitOptions.RemoveEmptyEntries))
            fake.Variables[pair[..pair.IndexOf('=')]] = pair[(pair.IndexOf('=') + 1)..];
        Assert.Equal(expected, fake.Host().Target().ToString());
    }

    [Fact]
    public void The_shell_is_that_of_the_variable_on_Linux_and_the_detected_one_on_Windows()
    {
        var linux = new FakeTerminal();
        Assert.Equal(new HostShell("/bin/sh", ShellKind.Posix, "sh"), linux.Host().Shell());
        linux.Variables["SHELL"] = "/usr/bin/zsh";
        Assert.Equal(new HostShell("/usr/bin/zsh", ShellKind.Posix, "zsh"), linux.Host().Shell());
        linux.Variables["SHELL"] = "/usr/bin/pwsh";
        Assert.Equal(ShellKind.PowerShell, linux.Host().Shell().Kind);

        var windows = new FakeTerminal { Windows = true };
        windows.Variables["COMSPEC"] = @"C:\Windows\system32\cmd.exe";
        Assert.Equal(new HostShell(@"C:\Windows\system32\cmd.exe", ShellKind.Cmd, "cmd"), windows.Host().Shell());
        windows.Detected = @"C:\Program Files\PowerShell\7\pwsh.EXE";
        Assert.Equal(new HostShell(windows.Detected, ShellKind.PowerShell, "pwsh", true), windows.Host().Shell());
    }

    [Fact]
    public void The_current_terminal_gives_the_command_to_the_shell()
    {
        var linux = new FakeTerminal().Host();
        var start = ForegroundActions.CreateStartInfo(linux, TerminalAction.RunCommand, "/tmp", "a b", Bash);
        Assert.Equal("/bin/bash", start.FileName);
        Assert.Equal(["-c", "a b"], start.ArgumentList);

        var fake = new FakeTerminal { Windows = true };
        fake.Variables["COMSPEC"] = @"C:\cmd.exe";
        var windows = fake.Host();
        var pwsh = HostShell.At(@"C:\ps\pwsh.exe", true);
        start = ForegroundActions.CreateStartInfo(windows, TerminalAction.RunCommand, "/tmp", "& '.\\a b'", pwsh);
        Assert.Equal(pwsh.Path, start.FileName);
        Assert.Equal(["-Command", "& '.\\a b'"], start.ArgumentList);
        start = ForegroundActions.CreateStartInfo(windows, TerminalAction.RunCommand, "/tmp", "\".\\a b.bat\" x", HostShell.At(@"C:\cmd.exe", true));
        Assert.Equal(@"C:\cmd.exe", start.FileName);
        Assert.Equal("/s /c \"\".\\a b.bat\" x\"", start.Arguments);

        // Open shell is the same shell.
        Assert.Equal(pwsh.Path, ForegroundActions.CreateStartInfo(windows, TerminalAction.OpenShell, "/tmp", null, pwsh).FileName);
    }

    [Theory]
    [InlineData("/home/a b/it's; \"x\" é")]
    [InlineData("-x")]
    public void The_zellij_commands_take_their_values_as_single_arguments(string value)
    {
        Assert.Equal(["action", "new-pane", "--near-current-pane", "--cwd", value, "--close-on-exit", "--", value],
            TerminalLaunch.ZellijNewPane("zellij", value, value).ArgumentList);
        Assert.Equal(["action", "dump-screen", "--pane-id", "terminal_1"], TerminalLaunch.ZellijDumpScreen("zellij", "terminal_1").ArgumentList);
        Assert.Equal(["action", "write-chars", "--pane-id", "terminal_1", "--", value],
            TerminalLaunch.ZellijWriteChars("zellij", "terminal_1", value).ArgumentList);
        Assert.Equal(["action", "send-keys", "--pane-id", "terminal_1", "Enter"], TerminalLaunch.ZellijSendEnter("zellij", "terminal_1").ArgumentList);
        Assert.Equal(["action", "focus-pane-id", "terminal_1"], TerminalLaunch.ZellijFocus("zellij", "terminal_1").ArgumentList);
    }

    [Fact]
    public void A_Windows_Terminal_tab_escapes_every_semicolon()
    {
        var start = TerminalLaunch.WindowsTab("wt.exe", "{p;1}", @"C:\a b;é", [@"C:\s;h\pwsh.exe", "-x", "say \"a;b\""]);
        Assert.Equal("wt.exe", start.FileName);
        Assert.Equal(["-w", "0", "new-tab", "-p", "{p\\;1}", "-d", @"C:\a b\;é", "--", @"C:\s\;h\pwsh.exe", "-x", "say \"a\\;b\""], start.ArgumentList);
        Assert.Equal(["-w", "0", "new-tab", "-d", "-f"], TerminalLaunch.WindowsTab("wt.exe", "", "-f", []).ArgumentList);
    }

    [Fact]
    public void The_command_line_of_a_Windows_tab_depends_on_the_shell()
    {
        var pwsh = HostShell.At(@"C:\ps\pwsh.exe", true);
        var cmd = HostShell.At(@"C:\cmd.exe", true);
        Assert.Equal([pwsh.Path], TerminalLaunch.WindowsCommandLine(pwsh, null));
        Assert.Empty(TerminalLaunch.WindowsCommandLine(new HostShell("cmd.exe", ShellKind.Cmd, "cmd"), null));

        const string Command = "& '.\\é ; \"q\".ps1' -x";
        var line = TerminalLaunch.WindowsCommandLine(pwsh, Command);
        Assert.Equal([pwsh.Path, "-NoExit", "-EncodedCommand"], line.Take(3));
        Assert.Equal(Command, Encoding.Unicode.GetString(Convert.FromBase64String(line[3])));

        Assert.Equal(["cmd.exe", "/s", "/k", "-dir \"a b\" "], TerminalLaunch.WindowsCommandLine(cmd, "-dir \"a b\""));
        Assert.Equal(["cmd.exe", "/s", "/k", "dir "], TerminalLaunch.WindowsCommandLine(cmd, "dir"));
    }

    [Fact]
    public void A_WSL_tab_passes_an_encoded_script_through_sh()
    {
        string script = TerminalLaunch.WslScript("/home/a b/it's;é", "/bin/bash", "./x \"y\"; z");
        var start = TerminalLaunch.WslTab("/mnt/c/wt.exe", "{p}", "My; Distro", "ana", script);
        var arguments = start.ArgumentList.ToList();
        Assert.Equal(["-w", "0", "new-tab", "-p", "{p}", "--", "wsl.exe", "-d", "My\\; Distro", "-u", "ana", "-e", "sh", "-c"], arguments.Take(14));

        string boot = arguments[14];
        Assert.DoesNotContain('"', boot);
        Assert.DoesNotContain(';', boot);
        const string Before = "IFS= && set -f && eval $(echo ";
        Assert.StartsWith(Before, boot);
        Assert.EndsWith("|base64 -d)", boot);
        Assert.Equal(script, Encoding.UTF8.GetString(Convert.FromBase64String(boot[Before.Length..^"|base64 -d)".Length])));
    }

    [Fact]
    public void The_WSL_script_goes_to_the_folder_and_runs_the_command_in_the_shell()
    {
        Assert.Equal("unset IFS; set +f; cd -- '/a b' || exit\nexec /bin/bash -l", TerminalLaunch.WslScript("/a b", "/bin/bash", null));
        Assert.Equal(
            "unset IFS; set +f; cd -- /a || exit\ntrap : INT; set -m; /bin/zsh -l -i -c 'echo '\\''x'\\'''; trap - INT; set +m; exec /bin/zsh -l",
            TerminalLaunch.WslScript("/a", "/bin/zsh", "echo 'x'"));
    }

    [Fact]
    public void Zellij_types_the_command_into_the_new_pane_and_then_focuses_it()
    {
        var fake = new FakeTerminal().InZellij();

        var report = TerminalLaunch.Open(fake.Host(), LaunchTarget.Zellij, Bash, "/work", "./a");

        Assert.Equal(LaunchOutcome.Opened, report.Outcome);
        Assert.Equal(["new-pane", "dump-screen", "write-chars", "send-keys", "focus-pane-id"], fake.Starts.Select(start => start.ArgumentList[1]));
        Assert.All(fake.Starts, start => Assert.Equal(Path.Combine(Path.GetFullPath("bin"), "zellij"), start.FileName));
        Assert.All(fake.Starts.Skip(1), start => Assert.Contains("terminal_7", start.ArgumentList));
    }

    [Fact]
    public void Zellij_only_focuses_a_new_shell()
    {
        var fake = new FakeTerminal().InZellij();
        Assert.Equal(LaunchOutcome.Opened, TerminalLaunch.Open(fake.Host(), LaunchTarget.Zellij, Bash, "/work", null).Outcome);
        Assert.Equal(["new-pane", "focus-pane-id"], fake.Starts.Select(start => start.ArgumentList[1]));
    }

    [Fact]
    public void Zellij_waits_for_text_on_the_screen_and_types_after_the_wait_all_the_same()
    {
        int dumps = 0;
        var fake = new FakeTerminal { ShellWait = TimeSpan.FromMinutes(1) }.InZellij();
        var answer = fake.Answer;
        fake.Answer = start => start.ArgumentList[1] == "dump-screen" && ++dumps < 3 ? new LauncherResult(true, 0, " \n\n") : answer(start);
        TerminalLaunch.Open(fake.Host(), LaunchTarget.Zellij, Bash, "/work", "./a");
        Assert.Equal(3, dumps);

        var blank = new FakeTerminal().InZellij();
        blank.Answer = start => start.ArgumentList[1] == "dump-screen" ? new LauncherResult(true, 0, "") : answer(start);
        Assert.Equal(LaunchOutcome.Opened, TerminalLaunch.Open(blank.Host(), LaunchTarget.Zellij, Bash, "/work", "./a").Outcome);
        Assert.Equal(["new-pane", "dump-screen", "write-chars", "send-keys", "focus-pane-id"], blank.Starts.Select(start => start.ArgumentList[1]));
    }

    [Theory]
    [InlineData("missing", nameof(LaunchOutcome.NotOpened))]
    [InlineData("start", nameof(LaunchOutcome.NotOpened))]
    [InlineData("exit", nameof(LaunchOutcome.NotOpened))]
    [InlineData("timeout", nameof(LaunchOutcome.Failed))]
    [InlineData("unnamed", nameof(LaunchOutcome.Failed))]
    public void A_new_pane_that_fails_says_whether_anything_was_opened(string how, string expected)
    {
        var fake = new FakeTerminal().InZellij();
        if (how == "missing") fake.Missing.Add("zellij");
        fake.Answer = _ => how switch
        {
            "start" => FakeTerminal.CannotStart(),
            "exit" => new LauncherResult(true, 1),
            "timeout" => new LauncherResult(false, 0),
            _ => new LauncherResult(true, 0, ""),
        };

        Assert.Equal(expected, TerminalLaunch.Open(fake.Host(), LaunchTarget.Zellij, Bash, "/work", "./a").Outcome.ToString());
        Assert.Equal(how == "missing" ? 0 : 1, fake.Starts.Count);
    }

    [Theory]
    [InlineData("dump-screen", "exit")]
    [InlineData("write-chars", "exit")]
    [InlineData("write-chars", "timeout")]
    [InlineData("send-keys", "start")]
    [InlineData("focus-pane-id", "exit")]
    public void A_step_after_the_new_pane_that_fails_is_an_error_and_stops(string step, string how)
    {
        var fake = new FakeTerminal().InZellij();
        var answer = fake.Answer;
        fake.Answer = start => start.ArgumentList[1] != step ? answer(start)
            : how == "start" ? FakeTerminal.CannotStart()
            : new LauncherResult(how == "exit", 1, "", "no pane");

        var report = TerminalLaunch.Open(fake.Host(), LaunchTarget.Zellij, Bash, "/work", "./a");

        Assert.Equal(LaunchOutcome.Failed, report.Outcome);
        Assert.Contains("zellij opened a pane", report.Message);
        Assert.Equal(step, fake.Starts[^1].ArgumentList[1]);
    }

    [Theory]
    [InlineData(true, 0, nameof(LaunchOutcome.Opened))]
    [InlineData(true, 1, nameof(LaunchOutcome.NotOpened))]
    [InlineData(false, 0, nameof(LaunchOutcome.Opened))]
    public void A_tab_is_open_unless_wt_fails(bool exited, int code, string expected)
    {
        var windows = new FakeTerminal { Windows = true, Answer = _ => new LauncherResult(exited, code) };
        windows.Variables["WT_PROFILE_ID"] = "{p}";
        Assert.Equal(expected, TerminalLaunch.Open(windows.Host(), LaunchTarget.WindowsTerminal, Bash, "/work", null).Outcome.ToString());
        Assert.EndsWith("wt.exe", windows.Starts.Single().FileName);
        Assert.Contains("{p}", windows.Starts.Single().ArgumentList);

        var wsl = new FakeTerminal { Answer = _ => new LauncherResult(exited, code) };
        wsl.Variables["PATH"] = Path.GetFullPath("bin");
        wsl.Variables["WSL_DISTRO_NAME"] = "Ubuntu";
        Assert.Equal(expected, TerminalLaunch.Open(wsl.Host(), LaunchTarget.Wsl, Bash, "/work", "./a").Outcome.ToString());
        Assert.Equal(Path.Combine(Path.GetFullPath("bin"), "wt.exe"), wsl.Starts.Single().FileName);
        Assert.Contains("ana", wsl.Starts.Single().ArgumentList);
    }

    [Fact]
    public void A_wt_that_cannot_be_started_or_found_opens_nothing()
    {
        var windows = new FakeTerminal { Windows = true, Answer = _ => FakeTerminal.CannotStart() };
        Assert.Equal(LaunchOutcome.NotOpened, TerminalLaunch.Open(windows.Host(), LaunchTarget.WindowsTerminal, Bash, "/work", null).Outcome);

        var wsl = new FakeTerminal();
        Assert.Equal(LaunchOutcome.NotOpened, TerminalLaunch.Open(wsl.Host(), LaunchTarget.Wsl, Bash, "/work", null).Outcome);
        Assert.Empty(wsl.Starts);
    }

    [Fact]
    public void A_program_that_is_a_link_that_cannot_be_followed_is_found_and_a_folder_is_not()
    {
        if (OperatingSystem.IsWindows()) return;
        string folder = Path.Combine(Path.GetTempPath(), $"termex-path-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(folder, "folder"));
        try
        {
            File.CreateSymbolicLink(Path.Combine(folder, "wt.exe"), "/nowhere/wt.exe");
            Assert.True(TerminalHost.IsFileOrLink(Path.Combine(folder, "wt.exe")));
            Assert.False(TerminalHost.IsFileOrLink(Path.Combine(folder, "folder")));
            Assert.False(TerminalHost.IsFileOrLink(Path.Combine(folder, "missing")));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void A_launcher_is_run_with_its_streams_kept_off_the_screen()
    {
        if (OperatingSystem.IsWindows()) return;
        LauncherResult result = TerminalHost.RunLauncher(Shell("read line; echo out$line; echo err >&2; exit 3"), TimeSpan.FromSeconds(30));
        Assert.Equal(new LauncherResult(true, 3, "out\n", "err\n"), result);

        // Still running when the time is up, which is not a failure of the start.
        string stop = Path.Combine(Path.GetTempPath(), $"termex-launcher-{Guid.NewGuid():N}");
        Assert.False(TerminalHost.RunLauncher(Shell($"while [ ! -e '{stop}' ]; do sleep 0.1; done; : > '{stop}.done'"), TimeSpan.FromMilliseconds(200)).Exited);

        // It is left to run on.
        File.WriteAllText(stop, "");
        var waited = Stopwatch.StartNew();
        while (!File.Exists(stop + ".done") && waited.Elapsed < TimeSpan.FromSeconds(30)) Thread.Sleep(20);
        Assert.True(File.Exists(stop + ".done"));
        File.Delete(stop);
        File.Delete(stop + ".done");

        Assert.ThrowsAny<System.ComponentModel.Win32Exception>(() =>
            TerminalHost.RunLauncher(new ProcessStartInfo(Path.GetFullPath("no-such-launcher")), TimeSpan.FromSeconds(1)));

        static ProcessStartInfo Shell(string script) => new("/bin/sh") { ArgumentList = { "-c", script } };
    }

    [Theory]
    [InlineData(nameof(ShellKind.Posix), "a.sh", "./a.sh")]
    [InlineData(nameof(ShellKind.Posix), "a b's", "'./a b'\\''s'")]
    [InlineData(nameof(ShellKind.Posix), "-é;", "'./-é;'")]
    [InlineData(nameof(ShellKind.Posix), "sub/a", "./sub/a")]
    [InlineData(nameof(ShellKind.Posix), "..a", "./..a")]
    [InlineData(nameof(ShellKind.PowerShell), "a.ps1", "./a.ps1")]
    [InlineData(nameof(ShellKind.PowerShell), "a b's.ps1", "& './a b''s.ps1'")]
    [InlineData(nameof(ShellKind.PowerShell), "é", "& './é'")]
    [InlineData(nameof(ShellKind.Cmd), "a.bat", ".\\a.bat")]
    [InlineData(nameof(ShellKind.Cmd), "a b.bat", "\".\\a b.bat\"")]
    [InlineData(nameof(ShellKind.Cmd), "a&b", "\".\\a&b\"")]
    [InlineData(nameof(ShellKind.Cmd), "a`b", "\".\\a`b\"")]
    [InlineData(nameof(ShellKind.Cmd), "é%", ".\\é%")]
    [InlineData(nameof(ShellKind.Cmd), "a.PS1", "powershell -File .\\a.PS1")]
    [InlineData(nameof(ShellKind.Cmd), "a b.ps1", "powershell -File \".\\a b.ps1\"")]
    public void The_run_field_has_the_file_from_the_folder(string kind, string name, string expected)
    {
        string folder = Path.GetFullPath("work");
        Assert.Equal(expected, RunField.For(Enum.Parse<ShellKind>(kind), folder, Path.Combine(folder, name)));
    }

    [Fact]
    public void The_run_field_has_a_full_path_outside_the_folder_and_is_empty_without_a_usable_file()
    {
        string folder = Path.GetFullPath("work");
        string outside = Path.GetFullPath("other x");
        Assert.Equal($"'{outside}'", RunField.For(ShellKind.Posix, folder, outside));
        Assert.Equal($"& '{outside}'", RunField.For(ShellKind.PowerShell, folder, outside));
        Assert.Equal($"\"{outside}\"", RunField.For(ShellKind.Cmd, folder, outside));
        Assert.Equal("", RunField.For(ShellKind.Posix, folder, null));
        Assert.Equal("", RunField.For(ShellKind.Posix, folder, Path.Combine(folder, "a\nb")));
    }
}
