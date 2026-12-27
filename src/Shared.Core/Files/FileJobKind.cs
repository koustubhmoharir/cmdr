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

    /// <summary>
    /// Moves each source to the Trash (the Recycle Bin on Windows) as a whole. A source that cannot go there is set aside, and the host is
    /// asked at the end whether to delete those permanently.
    /// </summary>
    Trash,

    /// <summary>
    /// Unpacks the archive (the one source) into the destination folder, in the layout that <see cref="FileJobRequest.Extract"/> asks for.
    /// The entries are unpacked into a temporary folder first and moved in as a move does, so a failure before the move places nothing.
    /// </summary>
    Extract,
}
