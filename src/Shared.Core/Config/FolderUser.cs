using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>
/// The user in whose folders something is about to be made while this process is root, so that a program can be run as that user instead of
/// leaving files of root there.
/// </summary>
/// <param name="Uid">The user's id.</param>
/// <param name="Gid">The user's primary group.</param>
/// <param name="Name">The login name.</param>
/// <param name="Home">The home folder.</param>
public sealed record FolderUser(uint Uid, uint Gid, string Name, string Home)
{
    private const int Erange = 34;
    private const int LargestBuffer = 1 << 20;

    /// <summary>
    /// The owner of the nearest folder at or above <paramref name="folder"/> that does not belong to root. Null when this process is not root on
    /// Linux, when all of them belong to root, or when the owner has no account.
    /// </summary>
    /// <param name="folder">The full path of the folder. It need not exist.</param>
    public static FolderUser? Of(string folder)
    {
        if (!OperatingSystem.IsLinux() || !UnixOwnership.IsRoot)
        {
            return null;
        }

        try
        {
            return NearestOwner(folder) is { } uid ? Find(uid) : null;
        }
        catch (IOException)
        {
            return null; // the owner cannot be read, so nothing is known about the user
        }
    }

    /// <summary>
    /// The user a program that works on <paramref name="folder"/> is run as while this process is root: the user who ran sudo, else the owner
    /// that <see cref="Of"/> finds. Null when this process is not root on Linux, or when the folder is root's own and there is no sudo user.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    public static FolderUser? ForWorkIn(string folder) => BySudo() ?? Of(folder);

    /// <summary>The user who ran sudo to start this process as root. Null when this process is not root on Linux, or not by sudo of another user.</summary>
    public static FolderUser? BySudo() =>
        OperatingSystem.IsLinux() ? BySudo(UnixOwnership.IsRoot, UnixOwnership.SudoUser()) : null;

    /// <summary><see cref="BySudo()"/> of a process that is or is not root, with what sudo recorded.</summary>
    /// <param name="root">Whether the effective user is root.</param>
    /// <param name="sudoUid">The id in SUDO_UID, or null when there is none.</param>
    internal static FolderUser? BySudo(bool root, uint? sudoUid) =>
        OperatingSystem.IsLinux() && root && sudoUid is { } uid and not 0 ? Find(uid) : null;

    /// <summary>
    /// Makes the folder for the user alone, with the missing folders above it, and gives them to the user. The folder is given away last, by
    /// <see cref="GiveFolder"/>, so that nobody can change it while files are put into it.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    /// <exception cref="IOException">The folder cannot be made.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder cannot be made.</exception>
    [SupportedOSPlatform("linux")]
    public void MakeFolder(string folder)
    {
        var missing = new List<string>();
        for (string? above = Path.GetDirectoryName(folder); above is not null && !Directory.Exists(above); above = Path.GetDirectoryName(above))
        {
            missing.Add(above);
        }

        if (missing.Count > 0)
        {
            Directory.CreateDirectory(missing[0]);
            UnixOwnership.GiveDirectories(missing, Uid, Gid);
        }

        Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>Gives the folder and what is directly in it to the user. Links are changed themselves and not followed.</summary>
    /// <param name="folder">The full path of the folder.</param>
    /// <exception cref="IOException">The folder cannot be read, or its owner cannot be changed.</exception>
    [SupportedOSPlatform("linux")]
    public void GiveFolder(string folder)
    {
        foreach (string item in Directory.GetFileSystemEntries(folder).Append(folder))
        {
            if (LinuxNative.LChown(item, Uid, Gid) != 0)
            {
                throw new IOException($"'{item}' cannot be given to {Name}: {Marshal.GetLastPInvokeErrorMessage()}");
            }
        }
    }

    /// <summary>The owner of the nearest existing folder at or above the path that is not root's, or null.</summary>
    /// <exception cref="IOException">An owner cannot be read.</exception>
    [UnsupportedOSPlatform("windows")]
    internal static uint? NearestOwner(string folder)
    {
        for (string? at = Path.GetFullPath(folder); at is not null; at = Path.GetDirectoryName(at))
        {
            if (Directory.Exists(at) && UnixOwnership.TryReadOwnership(at) is { Uid: not 0 } owner)
            {
                return owner.Uid;
            }
        }

        return null;
    }

    /// <summary>The account with the id, or null when there is none.</summary>
    [SupportedOSPlatform("linux")]
    internal static FolderUser? Find(uint uid)
    {
        for (int size = 4096; size <= LargestBuffer; size *= 4)
        {
            nint buffer = Marshal.AllocHGlobal(size);
            try
            {
                int error = LinuxNative.GetPasswordEntryById(uid, out LinuxNative.PasswordEntry entry, buffer, (nuint)size, out nint found);
                if (error == Erange)
                {
                    continue;
                }

                return error == 0 && found != 0 && Marshal.PtrToStringUTF8(entry.Name) is { Length: > 0 } name && Marshal.PtrToStringUTF8(entry.Directory) is { } home
                    ? new FolderUser(entry.Uid, entry.Gid, name, home)
                    : null;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return null;
    }
}
