using System.Runtime.InteropServices;

namespace Shared.Core;

/// <summary>
/// Where the temporary folders of archives are made, and their names. The folders are <see cref="PrivateTempFolder"/>s; one holds the
/// plain tar made from a compressed one, or the new archive of a save.
/// </summary>
internal static class ArchiveSpillFolder
{
    private const string Prefix = "termex-archive-";

    // A folder that keeps a saved archive for the user. Its name is not one that the removal of stale folders matches.
    private const string KeptPrefix = "termex-archive-kept-";

    private const int WriteAccess = 2;

    /// <summary>Makes a new temporary folder in <paramref name="parent"/>. See <see cref="PrivateTempFolder.Create"/>.</summary>
    /// <exception cref="IOException">The folder cannot be made, for example because the disk is full.</exception>
    internal static PrivateTempFolder Create(string parent) => PrivateTempFolder.Create(parent, Prefix);

    /// <summary>Makes a new folder for the user only, which nothing removes, and returns its path.</summary>
    /// <exception cref="IOException">The folder cannot be made.</exception>
    internal static string CreateKept(string parent) => PrivateTempFolder.MakeNew(parent, KeptPrefix, string.Empty);

    /// <summary>The folder that <see cref="Create"/> uses when none is given: TMPDIR when it is set, else /var/tmp on Linux when it is writable, else the system's.</summary>
    internal static string DefaultParent
    {
        get
        {
            string? configured = Environment.GetEnvironmentVariable("TMPDIR");
            if (!string.IsNullOrEmpty(configured))
            {
                return configured;
            }

            // /tmp is often held in memory, so the disk's own temporary folder is preferred where there is one.
            if (OperatingSystem.IsLinux() && Directory.Exists("/var/tmp") && ArchiveSpillNative.Access("/var/tmp", WriteAccess) == 0)
            {
                return "/var/tmp";
            }

            return System.IO.Path.GetTempPath();
        }
    }
}

/// <summary>The call the spill folder's place needs from libc, which the library does not expose.</summary>
internal static partial class ArchiveSpillNative
{
    [LibraryImport("libc", EntryPoint = "access", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Access(string path, int mode);
}
