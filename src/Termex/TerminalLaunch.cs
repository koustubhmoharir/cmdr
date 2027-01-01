using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Cmdr.Tui;
using Shared.Core;

namespace Termex;

/// <summary>What came of asking a launcher to open a shell or to run a command.</summary>
internal enum LaunchOutcome
{
    /// <summary>It was opened.</summary>
    Opened,

    /// <summary>Nothing was opened, so the current terminal can be used instead.</summary>
    NotOpened,

    /// <summary>Something may have been opened, so nothing else is done: a command never runs twice.</summary>
    Failed,
}

/// <param name="Outcome">What came of it.</param>
/// <param name="Message">What to tell the user when it <see cref="LaunchOutcome.Failed"/>.</param>
internal sealed record LaunchReport(LaunchOutcome Outcome, string Message = "");

/// <summary>
/// Opens a shell, or runs a command in one, beside termex: in a pane of zellij or a tab of Windows Terminal. The command lines are made by pure
/// functions.
/// </summary>
internal static class TerminalLaunch
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>Opens the shell in the folder, and runs the command in it when there is one. Blocks while the launcher runs.</summary>
    public static LaunchReport Open(TerminalHost host, LaunchTarget target, HostShell shell, string folder, string? command) => target switch
    {
        LaunchTarget.Zellij => OpenInZellij(host, shell, folder, command),
        LaunchTarget.WindowsTerminal => OpenTab(host, () => WindowsTab(
            WindowsTerminal.ProgramPath(host.LocalData), host.Variable("WT_PROFILE_ID"), folder, WindowsCommandLine(shell, command))),
        LaunchTarget.Wsl => OpenTab(host, () => WslTab(
            host.FindOnPath("wt.exe") ?? throw new FileNotFoundException("wt.exe is not in PATH."),
            host.Variable("WT_PROFILE_ID"),
            host.Variable("WSL_DISTRO_NAME") ?? "",
            host.UserName,
            WslScript(folder, shell.Path, command))),
        _ => new LaunchReport(LaunchOutcome.NotOpened),
    };

    // A tab is opened by one command, so a wt.exe that fails has opened nothing.
    private static LaunchReport OpenTab(TerminalHost host, Func<ProcessStartInfo> start)
    {
        try
        {
            LauncherResult result = host.Launch(start());

            // One that has not ended has taken the request, and is left to finish it.
            return new LaunchReport(result.Exited && result.ExitCode != 0 ? LaunchOutcome.NotOpened : LaunchOutcome.Opened);
        }
        catch (Exception ex) when (IsLaunchError(ex))
        {
            return new LaunchReport(LaunchOutcome.NotOpened);
        }
    }

    private static LaunchReport OpenInZellij(TerminalHost host, HostShell shell, string folder, string? command)
    {
        LauncherResult opened;
        string? zellij;
        try
        {
            zellij = host.FindOnPath(host.Windows ? "zellij.exe" : "zellij");
            if (zellij is null) return new LaunchReport(LaunchOutcome.NotOpened);
            opened = host.Launch(ZellijNewPane(zellij, folder, shell.Path));
        }
        catch (Exception ex) when (IsLaunchError(ex))
        {
            return new LaunchReport(LaunchOutcome.NotOpened);
        }

        if (!opened.Exited) return new LaunchReport(LaunchOutcome.Failed, "zellij did not answer in time. The pane may still open.");
        if (opened.ExitCode != 0) return new LaunchReport(LaunchOutcome.NotOpened);
        string pane = opened.Output.Trim();
        if (!pane.StartsWith("terminal_", StringComparison.Ordinal))
            return new LaunchReport(LaunchOutcome.Failed, "zellij opened a pane but did not name it.");

        try
        {
            if (command is not null)
            {
                // Keys typed before the shell reads them are lost in some shells, so its prompt is waited for.
                var waited = Stopwatch.StartNew();
                while (string.IsNullOrWhiteSpace(Step(ZellijDumpScreen(zellij, pane))))
                {
                    if (waited.Elapsed >= host.ShellWait) break;
                    Thread.Sleep(PollInterval);
                }

                Step(ZellijWriteChars(zellij, pane, command));
                Step(ZellijSendEnter(zellij, pane));
            }

            Step(ZellijFocus(zellij, pane));
            return new LaunchReport(LaunchOutcome.Opened);
        }
        catch (Exception ex) when (IsLaunchError(ex))
        {
            return new LaunchReport(LaunchOutcome.Failed, $"zellij opened a pane, but not all of it worked: {ex.Message}");
        }

        string Step(ProcessStartInfo start)
        {
            string name = start.ArgumentList[1];
            LauncherResult result = host.Launch(start);
            if (!result.Exited) throw new InvalidOperationException($"{name} did not answer in time.");
            if (result.ExitCode != 0) throw new InvalidOperationException($"{name} failed. {result.Error.Trim()}".TrimEnd());
            return result.Output;
        }
    }

    private static bool IsLaunchError(Exception ex) =>
        ex is Win32Exception or InvalidOperationException or NotSupportedException or IOException or UnauthorizedAccessException;

    /// <summary>A new pane beside that of termex. Without a command zellij ignores the folder, so the shell is named.</summary>
    internal static ProcessStartInfo ZellijNewPane(string zellij, string folder, string shell) =>
        Start(zellij, "action", "new-pane", "--near-current-pane", "--cwd", folder, "--close-on-exit", "--", shell);

    internal static ProcessStartInfo ZellijDumpScreen(string zellij, string pane) => Start(zellij, "action", "dump-screen", "--pane-id", pane);

    internal static ProcessStartInfo ZellijWriteChars(string zellij, string pane, string text) =>
        Start(zellij, "action", "write-chars", "--pane-id", pane, "--", text);

    internal static ProcessStartInfo ZellijSendEnter(string zellij, string pane) =>
        Start(zellij, "action", "send-keys", "--pane-id", pane, "Enter");

    internal static ProcessStartInfo ZellijFocus(string zellij, string pane) => Start(zellij, "action", "focus-pane-id", pane);

    /// <summary>A new tab in the window termex is in. With no command line, the tab runs the shell of its profile.</summary>
    internal static ProcessStartInfo WindowsTab(string terminal, string? profile, string folder, IReadOnlyList<string> commandLine) =>
        Tab(terminal, profile, ["-d", folder, .. commandLine.Count == 0 ? [] : (string[])["--", .. commandLine]]);

    /// <summary>A new tab that runs the script in the distribution, through sh. The folder is in the script.</summary>
    internal static ProcessStartInfo WslTab(string terminal, string? profile, string distribution, string user, string script) =>
        Tab(terminal, profile, ["--", "wsl.exe", "-d", distribution, "-u", user, "-e", "sh", "-c", WslBoot(script)]);

    private static ProcessStartInfo Tab(string terminal, string? profile, IEnumerable<string> rest)
    {
        string[] tab = ["-w", "0", "new-tab", .. string.IsNullOrEmpty(profile) ? [] : (string[])["-p", profile]];
        return Start(terminal, [.. tab.Concat(rest).Select(WindowsTerminal.Escape)]);
    }

    /// <summary>The command line of a tab on Windows: empty for the shell of the profile.</summary>
    internal static IReadOnlyList<string> WindowsCommandLine(HostShell shell, string? command)
    {
        if (command is null) return shell.Detected ? [shell.Path] : [];
        if (shell.Kind == ShellKind.PowerShell)
            return [shell.Path, "-NoExit", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(command))];

        // Windows Terminal joins the arguments and puts quotes around one with a space, without escaping the quotes in it. /s makes cmd strip
        // exactly the outer pair, so the added space makes sure there is a pair to strip and the command's own quotes stay.
        return ["cmd.exe", "/s", "/k", command + " "];
    }

    /// <summary>
    /// What sh runs in the tab of a WSL distribution. The command line passes through the quoting of Windows, so this has no double quote, and
    /// no semicolon, which Windows Terminal reads as the end of its command; the script itself is encoded.
    /// </summary>
    internal static string WslBoot(string script) =>
        $"IFS= && set -f && eval $(echo {Convert.ToBase64String(Encoding.UTF8.GetBytes(script))}|base64 -d)";

    /// <summary>The script of a WSL tab: to the folder, then the shell, or the command in the shell and then the shell.</summary>
    internal static string WslScript(string folder, string shell, string? command)
    {
        // The boot line set both for itself, so that eval gets the script whole.
        string script = $"unset IFS; set +f; cd -- {CommandLineFormatter.QuotePosix(folder)} || exit\n";
        string quoted = CommandLineFormatter.QuotePosix(shell);
        if (command is null) return script + $"exec {quoted} -l";

        // With job control the command's shell gets the terminal's foreground, so Ctrl+C ends it; the trap keeps this sh, which then starts the
        // shell the user stays in. -i reads the file that defines the aliases.
        return script + $"trap : INT; set -m; {quoted} -l -i -c {CommandLineFormatter.QuotePosix(command)}; trap - INT; set +m; exec {quoted} -l";
    }

    private static ProcessStartInfo Start(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }
}
