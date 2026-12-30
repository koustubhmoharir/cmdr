using System.Diagnostics;
using Microsoft.Win32.SafeHandles;
using Terminal.Gui.App;

namespace Shared.Tui;

/// <summary>
/// Runs a program in the terminal while the application temporarily releases it. The caller decides whether it may run now, and what is
/// left and resumed around it.
/// </summary>
public static class ForegroundProgram
{
    /// <summary>Runs the program and waits for it. Returns its exit code, or null when it could not be run.</summary>
    /// <param name="app">The application whose terminal the program gets.</param>
    /// <param name="start">The program.</param>
    /// <param name="releaseTerminal">Releases the terminal in place of the application, for tests. Null releases that of <paramref name="app"/>.</param>
    /// <param name="returnTo">With a name, the exit status is shown and Enter is waited for before returning to it. Null returns at once.</param>
    /// <param name="failed">Receives the message when the program could not be run.</param>
    public static int? Run(IApplication app, ProcessStartInfo start, Func<IDisposable>? releaseTerminal, string? returnTo, Action<string> failed)
    {
        ConsoleCancelEventHandler cancel = (_, e) => e.Cancel = true;
        try
        {
            Console.CancelKeyPress += cancel;
            try
            {
                using (releaseTerminal?.Invoke() ?? app.ReleaseTerminal())
                {
                    using var process = Process.Start(start) ?? throw new InvalidOperationException("The process did not start.");
                    process.WaitForExit();
                    if (returnTo != null)
                    {
                        Console.WriteLine($"\nExit status: {process.ExitCode}. Press Enter to return to {returnTo}.");
                        if (OperatingSystem.IsWindows()) Console.ReadLine();
                        else
                        {
                            // Console input caches terminal state and can restore the UI's raw mode on exit.
                            using var input = new FileStream(new SafeFileHandle(IntPtr.Zero, ownsHandle: false), FileAccess.Read, bufferSize: 1);
                            WaitForEnter(input);
                        }
                    }
                    return process.ExitCode;
                }
            }
            finally { Console.CancelKeyPress -= cancel; }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        { failed($"Could not run program: {ex.Message}"); return null; }
    }

    /// <summary>Reads up to and including the next newline.</summary>
    public static void WaitForEnter(Stream input)
    {
        // Read only through the newline so input intended for the resumed UI stays available.
        byte[] buffer = new byte[1];
        while (input.Read(buffer, 0, 1) != 0 && buffer[0] != (byte)'\n') { }
    }
}
