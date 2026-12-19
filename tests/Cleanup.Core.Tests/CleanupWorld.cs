using System.Diagnostics;
using Cleanup.Core.Categories;
using Cleanup.Core.Config;
using Cleanup.Core.Scan;
using Cleanup.Core.Safety;
using Shared.Core;

namespace Cleanup.Core.Tests;

/// <summary>
/// A temporary world for the cleanup: a home folder, a temporary folder, a projects folder, a fake proc folder and the folder the process runs in.
/// The clock is set in the world, so that items made now are old enough (<see cref="Now"/> is a month ahead) or too recent (set to the real time).
/// The folder is deleted on disposal, after its permissions are restored. Nothing outside it is written, and the search for a repository stops at it, as
/// other programs may make a <c>.git</c> in the shared temporary folder at any time.
/// </summary>
internal sealed class CleanupWorld : IDisposable
{
    public CleanupWorld()
    {
        Root = Directory.CreateTempSubdirectory("cleanup-tests-").FullName;
        foreach (string folder in new[] { Home, Temp, Current, Proc, Projects })
        {
            Directory.CreateDirectory(folder);
        }
    }

    public string Root { get; }

    public string Home => Path.Combine(Root, "home");

    public string Temp => Path.Combine(Root, "tmp");

    public string Current => Path.Combine(Root, "current");

    public string Proc => Path.Combine(Root, "proc");

    public string Projects => Path.Combine(Root, "projects");

    /// <summary>The clock of the world. A month ahead, so that anything made by the test is idle.</summary>
    public DateTime Now { get; set; } = DateTime.UtcNow.AddDays(30);

    /// <summary>The platform of the world: Linux answers, with the fake home, temporary and proc folders.</summary>
    public ICleanupPlatform Platform => new LinuxCleanupPlatform(Home, Temp, Proc);

    public CleanupEnvironment Env(string? goCache = null, string? configPath = null, string? currentFolder = null) =>
        new(Platform, () => Now, goCache, currentFolder ?? Current, configPath) { GitCeiling = Root };

    /// <summary>A folder below the root, created.</summary>
    public string Make(string relative)
    {
        string path = Path.Combine(Root, relative);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>A file below the root with the given size, its folders created.</summary>
    public string File(string relative, int bytes = 10)
    {
        string path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    /// <summary>Sets the modification time of an entry.</summary>
    public static void Age(string path, DateTime utc)
    {
        if (Directory.Exists(path))
        {
            Directory.SetLastWriteTimeUtc(path, utc);
        }
        else
        {
            System.IO.File.SetLastWriteTimeUtc(path, utc);
        }
    }

    /// <summary>A process in the fake proc folder: a folder named by its id.</summary>
    public string ProcessFolder(int id) => Make(Path.Combine("proc", id.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>Settings from a configuration text, read by the real loader. The path only names the file in messages.</summary>
    public CleanupSettings Settings(string json) => CleanupConfigLoader.Read(Path.Combine(Root, "cleanup.json"), json);

    /// <summary>A configuration that lets the cleanup empty the projects folder, and looks for test output and build output there.</summary>
    public CleanupSettings ProjectsSettings(string extraCategories = "") =>
        Settings($$"""
        {
          "allowed": ["{{Projects}}"],
          "categories": {
            "testOutput": { "folders": ["{{Projects}}"] },
            "dotnetBuildOutput": { "folders": ["{{Projects}}/bin"] }{{extraCategories}}
          }
        }
        """);

    /// <summary>Runs the scan of the world, with its clock and folders, and returns one category's result.</summary>
    public CategoryResult Scan(CleanupSettings settings, string categoryId, string? goCache = null)
    {
        CleanupScanResult result = CleanupScan.Run(settings, Env(goCache), new CleanupProgress(), CancellationToken.None);
        return result.Categories.Single(category => category.Id == categoryId);
    }

    /// <summary>Runs git in a folder, for the repositories that the guard reads. Throws when git fails.</summary>
    public static void Git(string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("-C");
        start.ArgumentList.Add(folder);
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {error}");
        }
    }

    /// <summary>Every entry below the root with its size and modification time: the state that a scan must leave unchanged.</summary>
    public List<string> Snapshot()
    {
        var lines = new List<string>();
        foreach (string entry in Directory.EnumerateFileSystemEntries(Root, "*", SearchOption.AllDirectories))
        {
            long length = System.IO.File.Exists(entry) ? new FileInfo(entry).Length : -1;
            DateTime written = System.IO.File.Exists(entry) ? System.IO.File.GetLastWriteTimeUtc(entry) : Directory.GetLastWriteTimeUtc(entry);
            lines.Add($"{entry}|{length}|{written.Ticks}");
        }

        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    public void Dispose()
    {
        try
        {
            RestorePermissions(Root);
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: the folder is under the temporary folder.
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort.
        }
    }

    private static void RestorePermissions(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        System.IO.File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        foreach (string child in Directory.EnumerateFileSystemEntries(folder))
        {
            if (Directory.Exists(child) && new DirectoryInfo(child).LinkTarget is null)
            {
                RestorePermissions(child);
            }
        }
    }
}

/// <summary>A category result's items and refusals, as paths, for the assertions.</summary>
internal static class ScanAssert
{
    public static bool Listed(CategoryResult result, string path) => result.Items.Any(item => item.Path == path);

    public static bool Refused(CategoryResult result, string path, RefusalKind kind) =>
        result.Refused.Any(item => item.Path == path && item.Refusal.Kind == kind);

    /// <summary>The path was not found at all: neither listed nor refused.</summary>
    public static bool Absent(CategoryResult result, string path) =>
        !Listed(result, path) && result.Refused.All(item => item.Path != path);
}
