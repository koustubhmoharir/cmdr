using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Shared.Core;

/// <summary>
/// The folder that a move to another file system makes (Linux). It has the group, ACLs and mode of its source before it has its name
/// or any entry, so that it is never open to more users than the source is, also when the move stops before it is finished.
/// </summary>
internal sealed partial class FileJobRun
{
    /// <summary>
    /// What is left to do with a moved folder: whether its owner is still to be given, and whether it keeps the setgid bit that the
    /// destination gives to what is moved into it.
    /// </summary>
    private readonly record struct MovedFolder(bool OwnerWaits, bool SharedGroup);

    private readonly Dictionary<string, MovedFolder> _movedFolders = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether root gives a folder to its owner only once it is filled. While root works in it by path, its owner could put a link in
    /// the place of an entry, and root would follow it.
    /// </summary>
    internal static bool OwnerWaits(uint euid, uint sourceUid) => euid == 0 && sourceUid != 0;

    /// <summary>
    /// Gives the new folder <paramref name="temp"/>, which will be <paramref name="target"/>, what <see cref="KeepForMove"/> gives, with
    /// read, write and enter for the owner so that it can be filled.
    /// </summary>
    /// <param name="source">The folder that is moved.</param>
    /// <param name="temp">The new folder, empty and open to its owner alone.</param>
    /// <param name="target">The name that the new folder gets.</param>
    /// <param name="mode">The source's permission bits, used when its owners cannot be read.</param>
    /// <returns>The mode that the folder has once it is filled, and what is left to do.</returns>
    [SupportedOSPlatform("linux")]
    private (UnixFileMode Mode, MovedFolder Left) PrepareMovedFolder(string source, string temp, string target, UnixFileMode mode)
    {
        using SafeFileHandle folder = OpenMovedFolder(temp);

        // A setgid bit of the destination stays, on the folders moved into it too. One that only comes from a moved folder does not.
        bool shared = _movedFolders.TryGetValue(Path.GetDirectoryName(target)!, out MovedFolder outer)
            ? outer.SharedGroup
            : (File.GetUnixFileMode(folder) & UnixFileMode.SetGroup) != 0;
        bool ownerWaits = UnixOwnership.TryReadOwnership(source, followLink: false) is { } from && OwnerWaits(LinuxNative.GetEffectiveUserId(), from.Uid);
        var left = new MovedFolder(ownerWaits, shared);
        UnixFileMode final = (KeepForMove(source, folder, folder: true, ownerWaits) ?? mode) | (shared ? UnixFileMode.SetGroup : 0);
        UnixAttributes.TrySetMode(folder, final | UserWritable);
        return (final, left);
    }

    /// <summary>Gives a filled folder what could not be given before: the owner's own bits, and the owner when it waited.</summary>
    [SupportedOSPlatform("linux")]
    private void FinishMovedFolder(string source, string target, UnixFileMode mode)
    {
        using SafeFileHandle folder = OpenMovedFolder(target);
        if (_movedFolders.TryGetValue(target, out MovedFolder left) && left.OwnerWaits)
        {
            mode = (KeepForMove(source, folder, folder: true) ?? mode) | (left.SharedGroup ? UnixFileMode.SetGroup : 0);
        }

        UnixAttributes.TrySetMode(folder, mode);
    }

    [SupportedOSPlatform("linux")]
    private static SafeFileHandle OpenMovedFolder(string folder) =>
        LinuxNative.OpenFolderNoFollow(folder) ?? throw NativeFailure(Marshal.GetLastPInvokeError());

    /// <summary>
    /// Makes the folder <paramref name="target"/> under a temp name, and renames it into place. False when the name was taken
    /// meanwhile, with nothing left behind.
    /// </summary>
    /// <param name="mode">The source's permission bits; on return of a move on Linux, the mode that the folder is finished with.</param>
    private bool TryCreateFolder(string source, string target, ref UnixFileMode? mode, bool moving)
    {
        string temp = Path.Join(Path.GetDirectoryName(target)!, ".termex-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            bool closed = moving && OperatingSystem.IsLinux();
            CreateFilledFolder(temp, closed ? UnixFileMode.None : mode);
            MovedFolder left = default;
            if (OperatingSystem.IsLinux() && moving)
            {
                (mode, left) = PrepareMovedFolder(source, temp, target, mode ?? UserWritable);
            }

            RenameOutcome outcome = TryRename(temp, target, replace: false);
            if (outcome == RenameOutcome.Taken) return false;
            if (outcome != RenameOutcome.Renamed) throw new IOException("The temporary folder could not be put in place.");
            if (closed) _movedFolders[target] = left;
            return true;
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: false);
        }
    }
}
