namespace Shared.Core;

/// <summary>What a pending change does to an entry. An entry that is not changed is <see cref="None"/>.</summary>
public enum ArchiveChange
{
    None,
    Added,
    Replaced,
    Deleted,
}

/// <summary>What an entry of an archive is. A hard link is a <see cref="File"/>, since it holds the content of a file.</summary>
public enum ArchiveNodeKind
{
    File,
    Folder,
    Link,
}

/// <summary>
/// Which content a file has: the name of its entry as the archive has it, and which entry of that name it is, counted from 1. The same
/// name can occur more than once, and the last occurrence is the one that counts, so the number is needed as well.
/// </summary>
internal readonly record struct ContentKey(string RawName, int Occurrence);

/// <summary>
/// One entry of an archive's listing. It is immutable for callers. A folder that exists only as a part of other paths is a folder too.
/// </summary>
public sealed class ArchiveNode
{
    internal ArchiveNode(string path, ArchiveNodeKind kind, long? size, DateTime? modifiedUtc, UnixFileMode? mode, string? linkTarget, ContentKey? content, bool isHardLink)
    {
        Path = path;
        Name = path[(path.LastIndexOf('/') + 1)..];
        Kind = kind;
        Size = size;
        ModifiedUtc = modifiedUtc;
        Mode = mode;
        LinkTarget = linkTarget;
        Content = content;
        IsHardLink = isHardLink;
    }

    /// <summary>The name of the entry, the last part of its path. Empty for the root.</summary>
    public string Name { get; }

    /// <summary>The path in the archive, with '/' between the parts. Empty for the root.</summary>
    public string Path { get; }

    public ArchiveNodeKind Kind { get; }

    /// <summary>The content length of a file, and the length of the target text of a link. Null for a folder.</summary>
    public long? Size { get; }

    public DateTime? ModifiedUtc { get; }

    /// <summary>The permission bits the archive gives, or null when it gives none.</summary>
    public UnixFileMode? Mode { get; }

    /// <summary>The target text of a link, as the archive has it.</summary>
    public string? LinkTarget { get; }

    public ArchiveChange Change { get; internal init; } = ArchiveChange.None;

    /// <summary>The content of a file, and of a hard link: the content of the file it copies. Null for a folder and a link.</summary>
    internal ContentKey? Content { get; }

    /// <summary>Whether the entry is a hard link. It is a file for callers, but the selection writes it as a link to the file it copies.</summary>
    internal bool IsHardLink { get; }

    /// <summary>
    /// The file on disk that an added entry holds. Its content, and its size when it is saved, come from that file. Null for every entry that
    /// is in the archive.
    /// </summary>
    internal string? DiskPath { get; init; }
}
