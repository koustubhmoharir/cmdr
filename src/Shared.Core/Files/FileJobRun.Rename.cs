using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>
/// The rename that moves an entry within one file system. It never falls back to a copy: a rename that crosses file systems is reported
/// as <see cref="RenameOutcome.CrossDevice"/> and the caller decides.
/// </summary>
internal sealed partial class FileJobRun
{
    private const int Eexist = 17;
    private const int Exdev = 18;
    private const int Einval = 22;
    private const int Enosys = 38;
    private const int Eopnotsupp = 95;
    private const uint RenameNoReplace = 1;
    private const uint MoveFileReplaceExisting = 0x1;
    private const int WinErrorNotSameDevice = 17;
    private const int WinErrorFileExists = 80;
    private const int WinErrorAlreadyExists = 183;

    internal enum RenameOutcome
    {
        Renamed,

        /// <summary>The name was taken, and nothing was changed. Only returned when <c>replace</c> is false.</summary>
        Taken,

        /// <summary>The entry is on another file system. Nothing was changed.</summary>
        CrossDevice,
    }

    /// <summary>
    /// Renames <paramref name="from"/> to <paramref name="to"/>, in one atomic step. With <paramref name="replace"/> false an existing name
    /// is never replaced. A rename is never a copy.
    /// </summary>
    /// <exception cref="IOException">The rename failed for another reason.</exception>
    internal static RenameOutcome TryRename(string from, string to, bool replace) =>
        OperatingSystem.IsWindows() ? RenameOnWindows(from, to, replace) : RenameOnLinux(from, to, replace);

    /// <summary>
    /// renameat2 with RENAME_NOREPLACE when a name must not be replaced. Where the file system or the kernel does not support that
    /// flag, the name is checked and then renamed with rename(2). That check can race, and is used only for that case.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private static RenameOutcome RenameOnLinux(string from, string to, bool replace)
    {
        int result;
        int errno = 0;
        try
        {
            result = LinuxNative.Renameat2(AtFdcwd, from, AtFdcwd, to, replace ? 0u : RenameNoReplace);
            if (result != 0)
            {
                errno = Marshal.GetLastPInvokeError();
            }
        }
        catch (EntryPointNotFoundException)
        {
            result = -1;
            errno = Enosys;
        }

        if (result == 0)
        {
            return RenameOutcome.Renamed;
        }

        if (errno == Eexist && !replace)
        {
            return RenameOutcome.Taken;
        }

        if (errno == Exdev)
        {
            return RenameOutcome.CrossDevice;
        }

        if (!replace && errno is Einval or Enosys or Eopnotsupp)
        {
            return RenameWithoutFlags(from, to);
        }

        throw NativeFailure(errno);
    }

    [UnsupportedOSPlatform("windows")]
    private static RenameOutcome RenameWithoutFlags(string from, string to)
    {
        if (FileEntry.Kind(to) != EntryKind.Missing)
        {
            return RenameOutcome.Taken;
        }

        if (LinuxNative.Rename(from, to) == 0)
        {
            return RenameOutcome.Renamed;
        }

        int errno = Marshal.GetLastPInvokeError();
        return errno switch
        {
            Exdev => RenameOutcome.CrossDevice,
            Eexist => RenameOutcome.Taken,
            _ => throw NativeFailure(errno),
        };
    }

    /// <summary>
    /// MoveFileEx without MOVEFILE_COPY_ALLOWED, so a move to another volume fails with ERROR_NOT_SAME_DEVICE.
    /// NOT VERIFIED ON WINDOWS: written without a Windows machine to run it on.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static RenameOutcome RenameOnWindows(string from, string to, bool replace)
    {
        if (WindowsNative.MoveFileEx(ExtendedPath(from), ExtendedPath(to), replace ? MoveFileReplaceExisting : 0u) != 0)
        {
            return RenameOutcome.Renamed;
        }

        int error = Marshal.GetLastPInvokeError();
        if (!replace && error is WinErrorFileExists or WinErrorAlreadyExists)
        {
            return RenameOutcome.Taken;
        }

        if (error == WinErrorNotSameDevice)
        {
            return RenameOutcome.CrossDevice;
        }

        throw NativeFailure(error);
    }
}
