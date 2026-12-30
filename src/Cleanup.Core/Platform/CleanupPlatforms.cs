using Shared.Core;

namespace Cleanup.Core;

/// <summary>The one place where the platform of this system is chosen.</summary>
public static class CleanupPlatforms
{
    /// <summary>The platform of the system the process runs on, with its real home folder, temporary folder and process table.</summary>
    public static ICleanupPlatform ForThisSystem()
    {
        if (OperatingSystem.IsLinux())
        {
            return new LinuxCleanupPlatform(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                tempFolder: "/tmp",
                procRoot: "/proc",
                sudoUser: FolderUser.BySudo()?.Uid);
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string temp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        return OperatingSystem.IsWindows()
            ? new WindowsCleanupPlatform(home, temp)
            : new UnsupportedCleanupPlatform(PlatformKind.Other, home, temp);
    }
}
