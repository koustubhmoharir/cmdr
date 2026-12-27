namespace Shared.Core;

/// <summary>
/// The entry that one path of an extraction will hold. <see cref="Parts"/> are the parts of the path in the layout, below the target. A
/// node is alive until a later entry of the same path replaces it, or until it is refused.
/// </summary>
internal sealed class PlanNode(string rawName, string[] parts, ArchiveEntryKind kind)
{
    /// <summary>The name of the entry as the archive has it, for messages. A folder made for a path has the name of its path.</summary>
    public string RawName { get; } = rawName;

    public string[] Parts { get; } = parts;

    public ArchiveEntryKind Kind { get; } = kind;

    /// <summary>The path of the node below the target, with '/' between the parts. It is the key of the node in the planner.</summary>
    public string Key => string.Join('/', Parts);

    /// <summary>The content length of a file, and the length of the file that a hard link copies.</summary>
    public long Size { get; set; }

    public UnixFileMode? Mode { get; set; }

    public DateTime? ModifiedUtc { get; set; }

    /// <summary>For a symbolic link, the target text.</summary>
    public string? LinkTarget { get; set; }

    /// <summary>For a hard link, the file node that it copies.</summary>
    public PlanNode? Source { get; set; }

    /// <summary>False once a later entry of the same path replaced this node, or the node failed to be written.</summary>
    public bool Alive { get; set; } = true;

    /// <summary>Whether the node is on disk now. Only the unpacking sets it.</summary>
    public bool Written { get; set; }
}
