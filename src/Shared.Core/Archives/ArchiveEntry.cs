namespace Shared.Core;

/// <summary>The kinds of entry that an archive holds, as far as an extraction cares.</summary>
internal enum ArchiveEntryKind
{
    File,
    Directory,
    SymbolicLink,
    HardLink,

    /// <summary>A device, a pipe, a socket, a sparse file or any other kind that is not extracted.</summary>
    Other,
}

/// <summary>
/// One entry as a reader reports it. <see cref="RawName"/> is the name exactly as the archive has it. <see cref="Size"/> is the declared
/// content length, which for a link is the length of its target text. <see cref="LinkName"/> is the target of a link, or the name of the
/// file that a hard link names. <see cref="Mode"/> is null when the archive does not say. <see cref="Unusable"/> gives the reason an entry
/// cannot be used at all, such as a link whose target is too long to read, and <see cref="OtherReason"/> says what an entry of the
/// <see cref="ArchiveEntryKind.Other"/> kind is.
/// </summary>
internal sealed record ArchiveEntry(
    string RawName,
    ArchiveEntryKind Kind,
    long Size,
    DateTime? ModifiedUtc,
    UnixFileMode? Mode,
    string? LinkName = null,
    string? Unusable = null,
    string? OtherReason = null);
