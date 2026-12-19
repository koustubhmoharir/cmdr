using Shared.Core;

namespace Cleanup.Core;

/// <summary>
/// A system where the cleanup does not run yet. The scan checks <see cref="ICleanupPlatform.IsSupported"/> first and answers with a message, so
/// the questions that would need a real answer refuse rather than guess.
/// </summary>
internal sealed class UnsupportedCleanupPlatform(PlatformKind kind, string homeFolder, string tempFolder) : ICleanupPlatform
{
    public PlatformKind Kind { get; } = kind;

    public bool IsSupported => false;

    public string HomeFolder { get; } = homeFolder;

    public string TempFolder { get; } = tempFolder;

    public string UserToken => string.Empty;

    public bool RunsElevated => false;

    public bool BelongsToCurrentUser(string path) => throw new PlatformNotSupportedException("The cleanup is not supported on this system yet.");

    // Unknown refuses every item, so nothing could be deleted here even if a caller went on.
    public InUseAnswer InUse(string path) => InUseAnswer.Unknown;

    public int UncheckedProcesses => 0;

    public bool IsProcessRunning(int processId) => false;

    public string? DeviceOf(string path) => throw new PlatformNotSupportedException("The cleanup is not supported on this system yet.");

    public TreeUsageReport Measure(string path, Func<string, bool>? onEntry, CancellationToken cancellation) =>
        throw new PlatformNotSupportedException("The cleanup is not supported on this system yet.");
}
