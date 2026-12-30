using System.Diagnostics;

namespace Smgr;

/// <summary>
/// The termex that smgr opens a folder with: the one beside smgr's own executable, else the first on the search path.
/// </summary>
/// <param name="ownProgram">The path of the running program, or null when it is not known.</param>
/// <param name="searchPath">The folders to look in, as the <c>PATH</c> variable holds them, or null.</param>
/// <param name="windows">Whether the program is <c>termex.exe</c>.</param>
internal sealed class TermexLauncher(string? ownProgram, string? searchPath, bool windows)
{
    public static TermexLauncher ForThisSystem() =>
        new(Environment.ProcessPath, Environment.GetEnvironmentVariable("PATH"), OperatingSystem.IsWindows());

    /// <summary>The path of termex, or null when there is none.</summary>
    public string? Find()
    {
        string name = windows ? "termex.exe" : "termex";
        if (Path.GetDirectoryName(ownProgram) is { Length: > 0 } own && Runs(Path.Combine(own, name)))
        {
            return Path.Combine(own, name);
        }

        // A relative folder of the search path would be taken from whatever folder smgr was started in.
        return (searchPath ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => folder.Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .Select(folder => Path.Combine(folder, name))
            .FirstOrDefault(Runs);
    }

    /// <summary>The folder to show for a path: a folder itself, the folder that holds a file, or null when the path is gone.</summary>
    public static string? FolderOf(string path)
    {
        if (Directory.Exists(path)) return path;
        return File.Exists(path) ? Path.GetDirectoryName(Path.GetFullPath(path)) : null;
    }

    /// <summary>The start of termex on a folder, which takes over the terminal.</summary>
    public static ProcessStartInfo Start(string termex, string folder)
    {
        var start = new ProcessStartInfo(termex) { UseShellExecute = false, WorkingDirectory = folder };
        start.ArgumentList.Add(folder);
        return start;
    }

    private static bool Runs(string file)
    {
        if (!File.Exists(file)) return false;
        if (OperatingSystem.IsWindows()) return true;
        try
        {
            return (File.GetUnixFileMode(file) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
