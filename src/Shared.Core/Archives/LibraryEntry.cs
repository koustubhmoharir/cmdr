using System.Text;

namespace Shared.Core;

/// <summary>What the 7z and rar readers share: the times of an entry, and the target of a link that is stored as its content.</summary>
internal static class LibraryEntry
{
    /// <summary>The longest link target that is read, the same limit as for a zip link.</summary>
    internal const int MaxLinkTarget = 4096;

    /// <summary>The time in UTC. The library gives local times, so a local time is converted; any other is taken as UTC.</summary>
    internal static DateTime? ToUtc(DateTime? time) =>
        time is not { } value ? null : value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    /// <summary>
    /// The target text of a link whose target is its content, read through the same checks as any content: the length and, when the archive
    /// has one, the CRC-32.
    /// </summary>
    /// <param name="content">The content of the link. It is closed.</param>
    internal static string ReadTarget(Stream content, string archiveName, string entryName, long size, uint? crc)
    {
        using var target = new MemoryStream();
        using (var verified = new VerifiedEntryStream(content, archiveName, entryName, size, crc))
        {
            verified.CopyTo(target);
        }

        return Encoding.UTF8.GetString(target.ToArray());
    }
}
