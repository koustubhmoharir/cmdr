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
                procRoot: "/proc");
        }

        return new UnsupportedCleanupPlatform(
            OperatingSystem.IsWindows() ? PlatformKind.Windows : PlatformKind.Other,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Path.GetTempPath());
    }
}
