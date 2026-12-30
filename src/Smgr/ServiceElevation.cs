using System.ComponentModel;
using System.Diagnostics;
using Services.Core;

namespace Smgr;

// The elevated process has no UI, configuration file, IPC endpoint or command interpreter.
// It opens the service again and performs the same state and capability checks as its caller.
internal static class ServiceElevation
{
    internal const string Flag = "--windows-service-action";
    private const int Failure = 0x51000000, Partial = 0x52000000;

    internal static int Execute(string[] args)
    {
        if (!OperatingSystem.IsWindows() || args is not [Flag, var verb, var unit]
            || verb is not ("Start" or "Stop" or "Restart") || !WindowsServices.ValidName(unit))
            return Failure | 87; // ERROR_INVALID_PARAMETER

        try
        {
            var manager = new WindowsServices((_, _, _) => throw new InvalidOperationException());
            return Encode(manager.RunAsync(ServiceScope.System, unit, Enum.Parse<ServiceAction>(verb),
                false, CancellationToken.None).GetAwaiter().GetResult());
        }
        catch (Exception) { return Failure; }
    }

    // Reserve the upper bits for the completed phase. Unexpected process exits are errors.
    internal static int Encode(ServiceResult result) => result.Outcome == Outcome.Success ? 0 :
        (result.Outcome == Outcome.PartialFailure ? Partial : Failure) |
        (result.NativeError is > 0 and <= 65535 ? result.NativeError : 0);

    internal static ServiceResult Decode(int code)
    {
        if (code == 0) return new(Outcome.Success, "");
        int kind = code & ~65535;
        if (kind is not (Failure or Partial)) return new(Outcome.Error, $"Administrator process exited unexpectedly ({code}).");
        int error = code & 65535;
        string message = error == 0 ? "Service state or configuration changed. Refresh and retry." : new Win32Exception(error).Message;
        return new(kind == Partial ? Outcome.PartialFailure : Outcome.Error,
            kind == Partial ? $"Service stopped but restart failed. {message}" : message) { NativeError = error };
    }

    internal static ProcessStartInfo Command(string path, string? assembly, string unit, ServiceAction action)
    {
        if (!Path.IsPathFullyQualified(path) || !WindowsServices.ValidName(unit) || !Enum.IsDefined(action))
            throw new ArgumentException("Invalid service request.");
        var start = Copy(path, assembly);
        start.ArgumentList.Add(Flag);
        start.ArgumentList.Add(action.ToString());
        start.ArgumentList.Add(unit);
        return start;
    }

    /// <summary>The start of an elevated copy of smgr, without the arguments of its request.</summary>
    internal static ProcessStartInfo Copy(string path, string? assembly)
    {
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Environment.SystemDirectory
        };
        foreach (string argument in Launch(path, assembly).Skip(1)) start.ArgumentList.Add(argument);
        return start;
    }

    /// <summary>What starts this smgr again: its program, and under dotnet also its assembly.</summary>
    /// <exception cref="InvalidOperationException">Under dotnet the assembly is not known.</exception>
    internal static IReadOnlyList<string> Launch(string path, string? assembly)
    {
        if (!Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return [path];
        if (string.IsNullOrEmpty(assembly) || !Path.IsPathFullyQualified(assembly))
            throw new InvalidOperationException("Cannot resolve Smgr assembly.");
        return [path, assembly];
    }

    internal static async Task<ServiceResult> RunAsync(string unit, ServiceAction action, CancellationToken ct)
    {
        // Under 'dotnet smgr.dll' the runtime supplies the entry assembly as argv[0].
        // An apphost (including a single-file publish) only needs its own path.
        var start = Command(Environment.ProcessPath ?? throw new InvalidOperationException("Unknown executable."),
            Environment.GetCommandLineArgs()[0], unit, action);
        ct.ThrowIfCancellationRequested();
        try
        {
            using var process = Process.Start(start) ?? throw new IOException("Unable to launch administrator process.");
            await process.WaitForExitAsync(ct);
            return Decode(process.ExitCode);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new(Outcome.Error, "Administrator request cancelled.");
        }
    }
}
