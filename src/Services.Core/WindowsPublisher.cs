using System.Diagnostics;
using Microsoft.Win32;

namespace Services.Core;

internal static class WindowsPublisher
{
    internal static string Read(string serviceName, string command) =>
        OperatingSystem.IsWindows() ? Resolve(command, () => ServiceDll(serviceName), ReadCompany, SafeLocalFile, MightExist) : "";

    private static string? ServiceDll(string serviceName)
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + serviceName + @"\Parameters");
        return key?.GetValue("ServiceDll", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    // The injectable readers keep path selection testable without touching services.
    internal static string Resolve(string command, Func<string?> serviceDll, Func<string, string> company, Func<string, bool> safeFile, Func<string, bool>? mightExist = null)
    {
        try
        {
            var executable = ExecutablePath(command);
            if (executable == null || !safeFile(executable)) return "";
            // Do not infer a publisher if an earlier unquoted executable could win.
            if (!command.TrimStart().StartsWith('"'))
            {
                for (int i = 3; i < executable.Length; i++)
                    if (char.IsWhiteSpace(executable[i]) && (mightExist ?? safeFile)(executable[..i] + ".exe")) return "";
            }
            if (executable[(executable.LastIndexOf('\\') + 1)..].Equals("svchost.exe", StringComparison.OrdinalIgnoreCase))
            {
                var dll = ExpandPath(serviceDll() ?? "");
                if (dll == null || !safeFile(dll)) return "";
                return company(dll) ?? "";
            }
            return company(executable) ?? "";
        }
        catch (Exception ex) when (ExpectedFailure(ex)) { return ""; }
    }

    internal static string? ExecutablePath(string command)
    {
        command = command.Trim();
        if (command.Length == 0) return null;
        string path;
        if (command[0] == '"')
        {
            int end = command.IndexOf('"', 1);
            if (end < 0 || (end + 1 < command.Length && !char.IsWhiteSpace(command[end + 1]))) return null;
            path = command[1..end];
        }
        else
        {
            int end = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (end < 0 || (end + 4 < command.Length && !char.IsWhiteSpace(command[end + 4]))) return null;
            path = command[..(end + 4)];
        }
        return ExpandPath(path);
    }

    internal static string? ExpandPath(string path)
    {
        if (path.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
            path = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + path[11..];
        path = Environment.ExpandEnvironmentVariables(path);
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path.Contains('%') || path.Contains('"') || path.Contains('/') || path.IndexOf(':', 2) >= 0 ||
            path.Split('\\').Any(p => p is "." or ".." || p.EndsWith(' ') || p.EndsWith('.')) ||
            path.Any(char.IsControl)) return null;
        return path;
    }

    private enum ProbeResult { Present, Missing, Unsafe }
    private static bool SafeLocalFile(string path) => Probe(path) == ProbeResult.Present;
    private static bool MightExist(string path) => Probe(path) != ProbeResult.Missing;

    private static ProbeResult Probe(string path)
    {
        try
        {
            if (ExpandPath(path) == null || new DriveInfo(path[..3]).DriveType != DriveType.Fixed) return ProbeResult.Unsafe;
            var current = path[..3];
            foreach (var part in path[3..].Split('\\'))
            {
                if (part.Length == 0) return ProbeResult.Unsafe;
                current = Path.Combine(current, part);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return ProbeResult.Unsafe;
            }
            return ProbeResult.Present;
        }
        catch (FileNotFoundException) { return ProbeResult.Missing; }
        catch (DirectoryNotFoundException) { return ProbeResult.Missing; }
        catch (Exception ex) when (ExpectedFailure(ex)) { return ProbeResult.Unsafe; }
    }

    private static bool ExpectedFailure(Exception ex) => ex is IOException or UnauthorizedAccessException or
        System.Security.SecurityException or ArgumentException or System.ComponentModel.Win32Exception or NotSupportedException;
    private static string ReadCompany(string path) => FileVersionInfo.GetVersionInfo(path).CompanyName?.Trim() ?? "";
}
