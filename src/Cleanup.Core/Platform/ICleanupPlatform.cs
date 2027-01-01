using Shared.Core;

namespace Cleanup.Core;

/// <summary>Whether something uses a path, as the platform can tell.</summary>
public enum InUseAnswer
{
    No,
    Yes,

    /// <summary>The platform cannot tell. The guard refuses the item.</summary>
    Unknown,
}

/// <summary>
/// Everything the cleanup asks of the system it runs on. The shared code only asks questions; the answers come from the platform, so that a
/// system with other rules can supply its own. A platform answers each question when it is asked: nothing is assumed to be listed beforehand.
/// </summary>
public interface ICleanupPlatform
{
    /// <summary>The system this platform is.</summary>
    PlatformKind Kind { get; }

    /// <summary>False when the cleanup cannot run on this system yet; the scan then answers with a message and scans nothing.</summary>
    bool IsSupported { get; }

    /// <summary>The home folder of the user, a full path.</summary>
    string HomeFolder { get; }

    /// <summary>The temporary folder that the categories look in, a full path.</summary>
    string TempFolder { get; }

    /// <summary>A token that names the user the cleanup runs for in the temporary folders of programs, for example the user id on Linux.</summary>
    string UserToken { get; }

    /// <summary>
    /// True when the process runs with the rights of an administrator (root on Linux). The cleanup then runs only when the user agreed
    /// (<see cref="Config.CleanupEnvironment.AllowElevated"/>).
    /// </summary>
    bool RunsElevated { get; }

    /// <summary>
    /// Whether the entry at the path belongs to the user the cleanup runs for: the current user, and under sudo the user who ran it. Throws
    /// when it cannot be read.
    /// </summary>
    bool BelongsToCurrentUser(string path);

    /// <summary>
    /// Whether an entry that <see cref="BelongsToCurrentUser"/> refuses may go in an elevated cleanup: true when only its owner stands against it.
    /// </summary>
    bool MayBeTakenFromAnyUser(string path) => true;

    /// <summary>Whether the guard must check each entry during the walk. A process snapshot covers descendants in one lookup.</summary>
    bool CheckUsePerEntry => false;

    /// <summary>Whether a process uses the path, including descendants on platforms with a process snapshot.</summary>
    InUseAnswer InUse(string path);

    /// <summary>The processes of other users, which <see cref="InUse"/> cannot look into.</summary>
    int UncheckedProcesses { get; }

    /// <summary>Whether a process with this id is running.</summary>
    bool IsProcessRunning(int processId);

    /// <summary>The device of the entry at the path, read without following a link, or null when nothing is there.</summary>
    string? DeviceOf(string path);

    /// <summary>
    /// The data and log folders that the installed SQL Server instances are set to use, on a system that records them. None where it does not,
    /// or where they cannot be read.
    /// </summary>
    IReadOnlyList<string> SqlServerFolders => [];

    /// <summary>Walks the entry at the path, without following links and without leaving its device. See <see cref="TreeUsage.Measure"/>.</summary>
    TreeUsageReport Measure(string path, Func<string, bool>? onEntry, CancellationToken cancellation);
}
