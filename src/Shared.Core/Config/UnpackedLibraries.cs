using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>
/// The folder into which .NET unpacks the native libraries of a published program, <c>~/.net/&lt;program&gt;/&lt;id&gt;</c>. .NET makes it
/// before the program's own code runs, for its user alone. Made by root in the home folder of a user who ran sudo, it would keep the program
/// from starting for that user from then on, so it is given to the user.
/// </summary>
public static class UnpackedLibraries
{
    // The folder .NET makes in the home folder.
    private const string BaseName = ".net";

    /// <summary>
    /// Gives the unpacked libraries of this program to the user whose home folder they are in. Does nothing unless this process is root on
    /// Linux. Failures are ignored.
    /// </summary>
    public static void GiveToUser()
    {
        if (!OperatingSystem.IsLinux() || !UnixOwnership.IsRoot || Path.GetFileName(Environment.ProcessPath) is not { Length: > 0 } program)
        {
            return;
        }

        string installed = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        string[] searched = (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (string folder in searched.Select(Path.TrimEndingDirectorySeparator))
        {
            if (folder != installed && Path.GetDirectoryName(folder) is { } versions && Path.GetFileName(versions) == program)
            {
                GiveToUser(versions);
            }
        }
    }

    /// <summary>
    /// Gives everything of root in the program's folder to the owner of the nearest folder above it that is not root's, and also the
    /// <c>.net</c> folder it is in.
    /// </summary>
    /// <param name="versions">The folder with the unpacked versions of one program.</param>
    [SupportedOSPlatform("linux")]
    internal static void GiveToUser(string versions)
    {
        try
        {
            if (Path.GetDirectoryName(versions) is not { } parent || FolderUser.Of(parent) is not { } user)
            {
                return;
            }

            // The innermost items first, so that the user cannot change a folder while it is being worked through. A link is not followed.
            GiveTree(new DirectoryInfo(versions), user);
            if (Path.GetFileName(parent) == BaseName)
            {
                Give(parent, user);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: the program itself runs all the same.
        }
    }

    [SupportedOSPlatform("linux")]
    private static void GiveTree(DirectoryInfo folder, FolderUser user)
    {
        foreach (FileSystemInfo item in folder.EnumerateFileSystemInfos())
        {
            if (item is DirectoryInfo { LinkTarget: null } inner)
            {
                GiveTree(inner, user);
            }
            else
            {
                Give(item.FullName, user);
            }
        }

        Give(folder.FullName, user);
    }

    [SupportedOSPlatform("linux")]
    private static void Give(string path, FolderUser user)
    {
        if (UnixOwnership.TryReadOwnership(path, followLink: false) is { Uid: 0 })
        {
            LinuxNative.LChown(path, user.Uid, user.Gid);
        }
    }
}
