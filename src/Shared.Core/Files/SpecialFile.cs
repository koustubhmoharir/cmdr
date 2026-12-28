using System.Runtime.InteropServices;

namespace Shared.Core;

/// <summary>
/// Tells a FIFO, socket or device from a regular file before it is opened, since opening or reading one can block forever or misbehave.
/// </summary>
public static class SpecialFile
{
    private const int AtFdcwd = -100;
    private const uint StatxType = 0x1; // STATX_TYPE
    private const uint SIfmt = 0xF000;
    private const uint SIfreg = 0x8000;

    /// <summary>
    /// Whether the path is known to name something other than a regular file, following links. A folder is such a thing. False when
    /// nothing is there, when the type cannot be read, and off Linux, so that an odd file system still works.
    /// </summary>
    public static bool IsKnownNotRegular(string path)
    {
        if (!OperatingSystem.IsLinux() || path.Contains('\0'))
        {
            return false;
        }

        LinuxNative.StatxBuffer buffer;
        try
        {
            if (LinuxNative.Statx(AtFdcwd, path, flags: 0, StatxType, out buffer) != 0)
            {
                return false;
            }
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }

        return (buffer.Mask & StatxType) != 0 && (buffer.Mode & SIfmt) != SIfreg;
    }

    /// <summary>The message that refuses to open such a file.</summary>
    public static string Refusal(string path) => $"'{Path.GetFileName(path)}' is not a regular file, so it cannot be opened.";
}
