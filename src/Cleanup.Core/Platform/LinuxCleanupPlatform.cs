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

    public LinuxCleanupPlatform(string homeFolder, string tempFolder, string procRoot)
    {
        HomeFolder = homeFolder;
        TempFolder = tempFolder;
        _procRoot = procRoot;
        _processes = new Lazy<ProcessPaths>(() => new ProcessPaths(procRoot), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public PlatformKind Kind => PlatformKind.Linux;

    public bool IsSupported => true;

    public string HomeFolder { get; }

    public string TempFolder { get; }

    public string UserToken => TreeUsage.CurrentOwner;

    public bool RunsElevated => TreeUsage.CurrentOwner == "0";

    public bool BelongsToCurrentUser(string path) => TreeUsage.OwnerOf(path) == TreeUsage.CurrentOwner;

    public InUseAnswer InUse(string path) => _processes.Value.Check(path);

    public int UncheckedProcesses => _processes.Value.OtherUsersCount;

    public bool IsProcessRunning(int processId) =>
        Directory.Exists(Path.Combine(_procRoot, processId.ToString(CultureInfo.InvariantCulture)));

    public string? DeviceOf(string path) => TreeUsage.DeviceOf(path);

    public TreeUsageReport Measure(string path, Func<string, bool>? onEntry, CancellationToken cancellation) =>
        TreeUsage.Measure(path, onEntry, cancellation);
}
