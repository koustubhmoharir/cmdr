namespace Shared.Core;

/// <summary>What a <see cref="FileJob"/> does with each of its sources.</summary>
public enum FileJobKind
{
    /// <summary>Copies each source into the destination folder. The sources stay.</summary>
    Copy,

    /// <summary>Moves each source into the destination folder. A source is removed only once its copy is complete in place.</summary>
    Move,

    /// <summary>Deletes each source with everything in it. A link is removed without touching what it points to.</summary>
    Delete,
}
