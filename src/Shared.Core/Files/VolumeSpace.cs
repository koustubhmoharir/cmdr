namespace Shared.Core;

/// <summary>The free space of the volume that a folder is on.</summary>
public static class VolumeSpace
{
    /// <summary>The free space of the volume that the folder is on, or the nearest folder above it that exists. Null when it is unknown.</summary>
    public static long? Free(string folder)
    {
        if (Queried(folder) is not { } queried)
        {
            return null;
        }

        try
        {
            return new DriveInfo(queried).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>What <see cref="DriveInfo"/> is asked about for the folder, or null when no folder of the path exists.</summary>
    internal static string? Queried(string folder)
    {
        string? existing = folder;
        while (existing is not null && !Directory.Exists(existing))
        {
            existing = Path.GetDirectoryName(existing);
        }

        if (existing is null)
        {
            return null;
        }

        // NOT VERIFIED ON WINDOWS: a drive is asked by its root there, and by the folder itself on Unix, where a root says nothing of mounts.
        return OperatingSystem.IsWindows() ? Path.GetPathRoot(existing) : existing;
    }
}
