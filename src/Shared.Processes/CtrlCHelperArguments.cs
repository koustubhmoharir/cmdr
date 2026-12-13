using System.Globalization;

namespace Shared.Processes;

/// <summary>
/// The helper mode of a program that starts its own executable as the Ctrl+C helper (see <see cref="CtrlCHelperCommand"/>):
/// <c>&lt;program&gt; --send-ctrl-c &lt;pid&gt;</c>. The program's entry point calls <see cref="TryRun"/> before anything else, so that the helper
/// never starts the program's own interface.
/// </summary>
/// <remarks>
/// Kept apart from <see cref="CtrlCHelper"/>, which is Windows-only, so that a program can call this on every platform.
/// </remarks>
public static class CtrlCHelperArguments
{
    private const string Flag = CtrlCHelperCommand.HelperFlag;

    /// <summary>
    /// Runs the helper when <paramref name="args"/> are the helper's arguments. Returns null, and does nothing, for any other arguments.
    /// Off Windows the helper prints an error. A bad pid prints the usage. Exit codes are those of <see cref="CtrlCHelper.Run(int)"/>, and 1 for
    /// the two errors.
    /// </summary>
    /// <param name="args">The program's command-line arguments.</param>
    /// <param name="programName">The program's name for the messages, such as <c>cmdr</c>.</param>
    /// <returns>The exit code of the helper, or null when the arguments are not the helper's.</returns>
    public static int? TryRun(string[] args, string programName)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentException.ThrowIfNullOrEmpty(programName);

        if (args is not [Flag, ..])
        {
            return null;
        }

        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine($"{programName}: {Flag} is only supported on Windows.");
            return 1;
        }

        if (Pid(args) is not { } pid)
        {
            Console.Error.WriteLine($"usage: {programName} {Flag} <pid>");
            return 1;
        }

        return CtrlCHelper.Run(pid);
    }

    /// <summary>The process id of the arguments <c>[--send-ctrl-c, pid]</c>, or null for any other shape or a pid that is not a plain number.</summary>
    internal static int? Pid(string[] args) =>
        args is [Flag, var text] && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) ? pid : null;
}
