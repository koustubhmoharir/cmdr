using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Services.Core;

public enum ServiceScope { System, User }
public enum ServiceAction { Start, Stop, Restart }
public enum ServiceState { Running, Stopped, Failed, Starting, Stopping, Restarting, Paused, Active, Unknown }
public record ServiceInfo(string Unit, ServiceState State, string Startup, string Description, int? Pid, TimeSpan? Uptime, string Detail)
{
    public bool IsLive => State is ServiceState.Running or ServiceState.Active or ServiceState.Failed or ServiceState.Starting or ServiceState.Stopping or ServiceState.Restarting or ServiceState.Paused;
    public bool CanStart => (State is ServiceState.Stopped or ServiceState.Failed) && Startup is not ("masked" or "masked-runtime");
    public bool CanStop => State is ServiceState.Running or ServiceState.Active or ServiceState.Paused;
    public bool CanRestart => CanStop && Startup is not ("masked" or "masked-runtime");
}
public enum Outcome { Success, Denied, PasswordRequired, Error }
public record ServiceResult(Outcome Outcome, string Message);

public static class LinuxCommands
{
    internal const string Systemctl = "/usr/bin/systemctl", Journalctl = "/usr/bin/journalctl", Sudo = "/usr/bin/sudo";
    // systemctl and journalctl accept patterns as well as exact names. Only the
    // discovery query uses a pattern. An action must identify one instance.
    internal static bool Valid(string unit) =>
        unit is { Length: <= 255 } && Regex.IsMatch(unit, @"\A[a-zA-Z0-9_:][a-zA-Z0-9_.:@\\-]*\.service\z", RegexOptions.CultureInvariant)
        && !unit.EndsWith("@.service", StringComparison.Ordinal);

    internal static void Validate(string unit)
    {
        if (!Valid(unit))
            throw new ArgumentException("Expected an exact service unit name.", nameof(unit));
    }

    internal static ProcessStartInfo Create(string command, bool sudo, bool redirect = true)
    {
        var p = new ProcessStartInfo(sudo ? Sudo : command) { UseShellExecute = false, RedirectStandardOutput = redirect, RedirectStandardError = redirect };
        p.Environment["LC_ALL"] = "C";
        if (sudo)
        {
            p.ArgumentList.Add("-n");
            p.ArgumentList.Add(command);
        }
        return p;
    }

    public static ProcessStartInfo Journal(ServiceScope scope, string unit, bool sudo)
    {
        Validate(unit);
        if (scope == ServiceScope.User && sudo) throw new ArgumentException("User services cannot use sudo.", nameof(sudo));
        var p = Create(Journalctl, sudo);
        if (scope == ServiceScope.User) p.ArgumentList.Add("--user");
        foreach (var a in new[] { "--no-pager", "--follow", "--lines=500", "--output=json", "--unit", unit }) p.ArgumentList.Add(a);
        return p;
    }

    public static ProcessStartInfo History(ServiceScope scope, string unit, bool sudo, string cursor)
    {
        Validate(unit);
        if (scope == ServiceScope.User && sudo)
            throw new ArgumentException("User services cannot use sudo.", nameof(sudo));
        if (string.IsNullOrWhiteSpace(cursor) || cursor.Length > 4096 || cursor.Any(char.IsControl))
            throw new ArgumentException("Expected a journal cursor.", nameof(cursor));
        var p = Create(Journalctl, sudo);
        if (scope == ServiceScope.User)
            p.ArgumentList.Add("--user");
        foreach (var arg in new[] { "--reverse", "--lines=501", "--cursor=" + cursor, "--output=json", "--no-pager", "--unit", unit })
            p.ArgumentList.Add(arg);
        return p;
    }

    internal static string Sanitize(string value) => new(value.Where(c => !char.IsControl(c) || c == '\n' || c == '\t').Take(4096).ToArray());

    public static ServiceResult Failure(int exitCode, string stderr, bool sudo)
    {
        var s = Sanitize(stderr).Trim();
        if (exitCode == 0) return new(Outcome.Success, s);
        bool Contains(string text) => s.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (sudo && (Contains("sudo: a password is required") || Contains("sudo: a terminal is required")))
            return new(Outcome.PasswordRequired, s);
        if (Contains("access denied") || Contains("permission denied") || Contains("interactive authentication is required")
            || Contains("interactive authentication required") || Contains("not authorized"))
            return new(Outcome.Denied, s);
        return new(Outcome.Error, string.IsNullOrEmpty(s) ? $"Command failed with exit code {exitCode}." : s);
    }
}

public class Systemd
{
    private static string Action(ServiceAction a) => a switch { ServiceAction.Start => "start", ServiceAction.Stop => "stop", ServiceAction.Restart => "restart", _ => throw new ArgumentOutOfRangeException(nameof(a)) };
    public static ProcessStartInfo Interactive(string unit, ServiceAction action)
    {
        LinuxCommands.Validate(unit);
        var p = new ProcessStartInfo(LinuxCommands.Sudo) { UseShellExecute = false };
        p.Environment["LC_ALL"] = "C";
        foreach (var a in new[] { LinuxCommands.Systemctl, "--no-block", "--no-ask-password", Action(action), "--", unit }) p.ArgumentList.Add(a);
        return p;
    }

    protected virtual async Task<(int Code, string Output, string Error)> Execute(ProcessStartInfo p, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var process = Process.Start(p) ?? throw new InvalidOperationException("Could not start command.");
        using var registration = ct.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return (process.ExitCode, await output, await error);
    }

    public virtual async Task<ServiceResult> RunAsync(ServiceScope scope, string unit, ServiceAction action, bool sudo, CancellationToken ct)
    {
        LinuxCommands.Validate(unit);
        if (scope == ServiceScope.User && sudo) throw new ArgumentException("User services cannot use sudo.", nameof(sudo));
        var p = LinuxCommands.Create(LinuxCommands.Systemctl, sudo);
        if (scope == ServiceScope.User) p.ArgumentList.Add("--user");
        if (sudo) p.ArgumentList.Add("--no-block");
        foreach (var a in new[] { "--no-ask-password", Action(action), "--", unit }) p.ArgumentList.Add(a);
        try
        {
            var result = await Execute(p, ct);
            return LinuxCommands.Failure(result.Code, result.Error, sudo);
        }
        catch (System.ComponentModel.Win32Exception ex) { return new(Outcome.Error, LinuxCommands.Sanitize(ex.Message)); }
    }

    public virtual async Task<IReadOnlyList<ServiceInfo>> ListAsync(ServiceScope scope, CancellationToken ct)
    {
        async Task<string> Query(params string[] args)
        {
            var p = LinuxCommands.Create(LinuxCommands.Systemctl, false);
            if (scope == ServiceScope.User) p.ArgumentList.Add("--user");
            p.ArgumentList.Add("--no-ask-password");
            p.ArgumentList.Add("--no-pager");
            foreach (var a in args) p.ArgumentList.Add(a);
            var result = await Execute(p, ct);
            if (result.Code != 0) throw new InvalidOperationException(LinuxCommands.Sanitize(result.Error));
            return result.Output;
        }
        // Installed files include stopped units. The manager also knows generated
        // units and instantiated templates which have no individual unit file.
        var installed = await Query("list-unit-files", "--type=service", "--no-legend", "--plain");
        var loaded = await Query("show", "--all", "--type=service", "--property=Id,Names,ActiveState,SubState,Description,MainPID,ActiveEnterTimestampMonotonic", "*.service");
        var result = new Dictionary<string, ServiceInfo>(StringComparer.Ordinal);
        var aliases = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in installed.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (columns.Length < 2 || !LinuxCommands.Valid(columns[0])) continue;
            if (columns[1] == "alias") { aliases.Add(columns[0]); continue; }
            result[columns[0]] = new(columns[0], ServiceState.Stopped, columns[1], "", null, null, "");
        }
        foreach (var block in loaded.Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var properties = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in block.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var index = line.IndexOf('=');
                if (index > 0) properties[line[..index]] = line[(index + 1)..];
            }
            string GetProperty(string name) => properties.GetValueOrDefault(name, "");
            var unit = GetProperty("Id");
            if (!LinuxCommands.Valid(unit) || aliases.Contains(unit)) continue;
            foreach (var name in GetProperty("Names").Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (name != unit) { aliases.Add(name); result.Remove(name); }
            var active = GetProperty("ActiveState");
            var sub = GetProperty("SubState");
            var state = active switch
            {
                "active" => sub == "running" ? ServiceState.Running : ServiceState.Active,
                "inactive" => ServiceState.Stopped,
                "failed" => ServiceState.Failed,
                "activating" => ServiceState.Starting,
                "deactivating" => ServiceState.Stopping,
                "reloading" => ServiceState.Restarting,
                _ => ServiceState.Unknown
            };
            result.TryGetValue(unit, out var existing);
            int? pid = int.TryParse(GetProperty("MainPID"), out var parsedPid) && parsedPid > 0 ? parsedPid : null;
            TimeSpan? uptime = null;
            if (state is ServiceState.Running or ServiceState.Active &&
                ulong.TryParse(GetProperty("ActiveEnterTimestampMonotonic"), out var entered) && entered > 0)
            {
                var elapsed = (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency - entered / 1_000_000d;
                if (elapsed >= 0) uptime = TimeSpan.FromSeconds(elapsed);
            }
            result[unit] = new(unit, state, existing?.Startup ?? "unknown", GetProperty("Description"), pid, uptime, sub);
        }
        foreach (var alias in aliases) result.Remove(alias);
        return result.Values.OrderBy(x => x.Unit, StringComparer.Ordinal).ToArray();
    }
}
