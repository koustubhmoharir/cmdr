using System.Globalization;
using Shared.Core;

namespace Cleanup.Core;

/// <summary>
/// The Linux answers: users are user ids, processes are read from the proc file system, and the tree walk is <see cref="TreeUsage"/>.
/// The proc root is a parameter so that tests can give a fake one. The process table is read on the first question that needs it.
/// </summary>
internal sealed class LinuxCleanupPlatform : ICleanupPlatform
{
    private readonly string _procRoot;
    private readonly Lazy<ProcessPaths> _processes;
    private readonly string? _givenUser;
    private readonly uint? _sudoUser;

    /// <param name="homeFolder">The home folder of the user.</param>
    /// <param name="tempFolder">The temporary folder.</param>
    /// <param name="procRoot">The proc file system.</param>
    /// <param name="effectiveUser">The user id the process acts with, in decimal; this process's when null. Tests give another.</param>
    /// <param name="sudoUser">The user who ran sudo, which counts only when the process acts as root.</param>
    public LinuxCleanupPlatform(string homeFolder, string tempFolder, string procRoot, string? effectiveUser = null, uint? sudoUser = null)
    {
        _givenUser = effectiveUser;
        _sudoUser = sudoUser;
        HomeFolder = homeFolder;
        TempFolder = tempFolder;
        _procRoot = procRoot;
        _processes = new Lazy<ProcessPaths>(() => new ProcessPaths(procRoot, everyProcessCounts: RunsElevated), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public PlatformKind Kind => PlatformKind.Linux;

    public bool IsSupported => true;

    public string HomeFolder { get; }

    public string TempFolder { get; }

    private string EffectiveUser => _givenUser ?? TreeUsage.CurrentOwner;

    // Under sudo the user who ran it: that is whose folders in the temporary folder, and whose files, the cleanup is about.
    public string UserToken => RunsElevated && _sudoUser is { } user ? user.ToString(CultureInfo.InvariantCulture) : EffectiveUser;

    public bool RunsElevated => EffectiveUser == "0";

    public bool BelongsToCurrentUser(string path) => TreeUsage.OwnerOf(path) == UserToken;

    public InUseAnswer InUse(string path) => _processes.Value.Check(path);

    public int UncheckedProcesses => _processes.Value.OtherUsersCount;

    public bool IsProcessRunning(int processId) =>
        Directory.Exists(Path.Combine(_procRoot, processId.ToString(CultureInfo.InvariantCulture)));

    public string? DeviceOf(string path) => TreeUsage.DeviceOf(path);

    public TreeUsageReport Measure(string path, Func<string, bool>? onEntry, CancellationToken cancellation) =>
        TreeUsage.Measure(path, onEntry, cancellation);
}
