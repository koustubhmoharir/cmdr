using System.Runtime.InteropServices;
using Shared.Core;

namespace Shared.Core.Tests.Files;

/// <summary>A host that answers from delegates and records every question it is asked.</summary>
internal sealed class ScriptedHost : IFileJobHost
{
    public Func<FileConflict, ConflictAnswer> Answer { get; set; } = _ => new ConflictAnswer(ConflictChoice.Skip, false);

    public Func<string, string, string?> Refuse { get; set; } = (_, _) => null;

    /// <summary>The answer to the question about set-aside items. False leaves them.</summary>
    public Func<IReadOnlyList<FileJobError>, bool> DeleteSetAside { get; set; } = _ => false;

    public List<FileConflict> Conflicts { get; } = [];

    /// <summary>Each guard asked, as "operation:path".</summary>
    public List<string> Guards { get; } = [];

    /// <summary>Each set-aside list the job asked about, in order.</summary>
    public List<IReadOnlyList<FileJobError>> SetAsideAsked { get; } = [];

    public ConflictAnswer Resolve(FileConflict conflict)
    {
        Conflicts.Add(conflict);
        return Answer(conflict);
    }

    public string? Guard(string operation, string path)
    {
        Guards.Add($"{operation}:{path}");
        return Refuse(operation, path);
    }

    public bool DeletePermanently(IReadOnlyList<FileJobError> setAside)
    {
        SetAsideAsked.Add(setAside);
        return DeleteSetAside(setAside);
    }
}

/// <summary>Runs a <see cref="FileJob"/> with the common arguments filled in.</summary>
internal static class Job
{
    public static FileJobResult Copy(string[] sources, string destination, IFileJobHost? host = null, FileJobProgress? progress = null, CancellationToken token = default) =>
        Run(FileJobKind.Copy, sources, destination, host, progress, token);

    public static FileJobResult Move(string[] sources, string destination, IFileJobHost? host = null, FileJobProgress? progress = null, CancellationToken token = default) =>
        Run(FileJobKind.Move, sources, destination, host, progress, token);

    public static FileJobResult Delete(string[] sources, IFileJobHost? host = null, FileJobProgress? progress = null, CancellationToken token = default) =>
        Run(FileJobKind.Delete, sources, null, host, progress, token);

    public static FileJobResult Trash(string[] sources, IFileJobHost? host = null, FileJobProgress? progress = null, CancellationToken token = default) =>
        Run(FileJobKind.Trash, sources, null, host, progress, token);

    public static FileJobResult Run(FileJobKind kind, string[] sources, string? destination, IFileJobHost? host = null, FileJobProgress? progress = null, CancellationToken token = default) =>
        FileJob.Run(new FileJobRequest(kind, sources, destination), host ?? new ScriptedHost(), progress ?? new FileJobProgress(), token);
}

/// <summary>File helpers. Every check reads the disk, not the job's own report.</summary>
internal static class Files
{
    /// <summary>True where the permission tests can mean something: Linux, run as an ordinary user (root can read anything).</summary>
    [System.Runtime.Versioning.SupportedOSPlatformGuard("linux")]
    public static bool CanTestPermissions => OperatingSystem.IsLinux() && !UnixOwnership.IsRoot;

    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public static void WriteBytes(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    public static string Read(string path) => File.ReadAllText(path);

    /// <summary>Bytes that differ from one position to the next, so that a wrong or shifted copy would not look right.</summary>
    public static byte[] Pattern(int length)
    {
        var bytes = new byte[length];
        for (int i = 0; i < length; i++)
        {
            bytes[i] = (byte)((i * 31) ^ (i >> 8));
        }

        return bytes;
    }

    /// <summary>True when a temp file of the job is left anywhere under the folder.</summary>
    public static bool HasTempFiles(string folder) =>
        Directory.Exists(folder) && Directory.EnumerateFiles(folder, ".termex-*", SearchOption.AllDirectories).Any();

    /// <summary>The names of the entries directly in a folder, sorted.</summary>
    public static string[] Names(string folder) =>
        Directory.EnumerateFileSystemEntries(folder).Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal).ToArray();

    /// <summary>Whether a path names something, a broken link included.</summary>
    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path) || IsLink(path);

    public static bool IsLink(string path) => new FileInfo(path).LinkTarget is not null;

    /// <summary>Sets a link's own modified time, not its target's.</summary>
    public static void SetLinkTime(string link, DateTime utc)
    {
        long ticks = (utc - DateTime.UnixEpoch).Ticks;
        var times = new LinuxNative.TimesPair
        {
            AccessSeconds = ticks / TimeSpan.TicksPerSecond,
            AccessNanoseconds = ticks % TimeSpan.TicksPerSecond * 100,
            ModifySeconds = ticks / TimeSpan.TicksPerSecond,
            ModifyNanoseconds = ticks % TimeSpan.TicksPerSecond * 100,
        };
        if (LinuxNative.UtimensAt(-100, link, times, 0x100) != 0)
        {
            throw new IOException($"utimensat failed for '{link}'.");
        }
    }
}

/// <summary>
/// A folder that is deleted at the end, after its permissions are restored, so that a test which makes a folder read-only does not leave
/// it behind. It is under the temp folder unless a parent is given.
/// </summary>
internal sealed class Work : IDisposable
{
    public Work(string? parent = null)
    {
        Root = parent is null
            ? Directory.CreateTempSubdirectory("shared-core-files-").FullName
            : Path.Combine(parent, "shared-core-files-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    // Tests write '/' between the parts, and Windows needs the separator of the system.
    public string At(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public void Dispose()
    {
        MakeWritable(Root);
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort cleanup.
        }
    }

    private static void MakeWritable(string root)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        try
        {
            foreach (string folder in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).Append(root))
            {
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        catch (IOException)
        {
            // Some folder cannot be read; the delete reports nothing more than this does.
        }
        catch (UnauthorizedAccessException)
        {
            // As above.
        }
    }
}

/// <summary>Native calls the tests need that the library does not expose.</summary>
internal static partial class TestNative
{
    [DllImport("libc", SetLastError = true)]
    internal static extern int mkfifo(string path, uint mode);

    [DllImport("libc", SetLastError = true)]
    internal static extern int link(string existingPath, string newPath);

    /// <summary>Makes a FIFO. The test then runs the job on a thread that can be waited for with a timeout, so a blocked open fails the test.</summary>
    internal static void MakeFifo(string path)
    {
        if (mkfifo(path, 0x180) != 0)
        {
            throw new IOException($"mkfifo failed for '{path}'.");
        }
    }

    /// <summary>A hard link: a second name for the same file.</summary>
    internal static void HardLink(string existing, string newName)
    {
        if (link(existing, newName) != 0)
        {
            throw new IOException($"link failed for '{newName}'.");
        }
    }
}

/// <summary>A folder on another file system, /dev/shm, for the cross-device tests. Null where it is not one.</summary>
internal static class OtherDevice
{
    private const string ShmRoot = "/dev/shm";

    public static Work? Create()
    {
        if (!OperatingSystem.IsLinux() || !Directory.Exists(ShmRoot))
        {
            return null;
        }

        using var here = new Work();
        if (FileEntry.SameDevice(here.Root, ShmRoot))
        {
            return null;
        }

        return new Work(ShmRoot);
    }
}

internal sealed class BatchHost : IConflictBatchHost
{
    public Func<ConflictBatch, ConflictResolution> Answer { get; set; } = _ => new(new Dictionary<string, ConflictDecision>(), Cancel: true);
    public Func<string, string, string?> Refuse { get; set; } = (_, _) => null;
    public List<ConflictBatch> Batches { get; } = [];
    public ConflictResolution ResolveBatch(ConflictBatch batch) { Batches.Add(batch); return Answer(batch); }
    public ConflictAnswer Resolve(FileConflict conflict) => throw new InvalidOperationException("Legacy conflict callback used.");
    public string? Guard(string operation, string path) => Refuse(operation, path);
    public bool DeletePermanently(IReadOnlyList<FileJobError> setAside) => false;
}
