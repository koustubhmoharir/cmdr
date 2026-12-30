namespace Shared.Core;

/// <summary>
/// The work of one <see cref="FileJob"/>. The sources are handled in the order given. <see cref="Destination"/> is the folder
/// that receives them (created when requested), and is null for a delete or a move to the Trash.
/// </summary>
public sealed record FileJobRequest(FileJobKind Kind, IReadOnlyList<string> Sources, string? Destination)
{
    /// <summary>For a same-parent move, the new leaf name for the single source.</summary>
    public string? RenameTo { get; init; }

    /// <summary>Create a missing destination folder and its missing parents.</summary>
    public bool CreateDestination { get; init; }

    /// <summary>
    /// For a delete on Linux: go by folder handles, so that a folder that another program swaps for a link while the job runs does not lead
    /// the deletion elsewhere. Each source is opened from <c>/</c> without following any link, so it must be a path with no link on the way to
    /// it, and a folder on another device than the source's parent is not entered. Other systems have no such protection and ignore it.
    /// </summary>
    public bool ByFolderHandles { get; init; }

    /// <summary>For an extract, the layout of the archive's entries and, for a new folder, its name. Null for every other kind.</summary>
    public ExtractOptions? Extract { get; init; }
}
