namespace Shared.Core;

/// <summary>
/// A source whose target name is already taken. <see cref="SourceSize"/> and <see cref="TargetSize"/> are null for a folder and for a link;
/// the modified times are null for a link and for a path that cannot be read. <see cref="CanOverwrite"/> is false when the target is the
/// source itself (the same path, through linked parents, or a hard link), or when a folder is involved.
/// </summary>
public sealed record FileConflict(
    string Source,
    string Target,
    bool IsFolderInvolved,
    bool CanOverwrite,
    long? SourceSize,
    DateTime? SourceModified,
    long? TargetSize,
    DateTime? TargetModified)
{
    /// <summary>Whether the source is a folder and not a symbolic link.</summary>
    public bool SourceIsFolder { get; init; }
    /// <summary>Whether the existing entry may be renamed.</summary>
    public bool CanRenameExisting { get; init; } = true;
    /// <summary>Whether another source reserves the same destination name.</summary>
    public bool IncomingCollision { get; init; }

    /// <summary>Whether the existing destination is a folder, independently of the source.</summary>
    public bool TargetIsFolder { get; init; }
}
