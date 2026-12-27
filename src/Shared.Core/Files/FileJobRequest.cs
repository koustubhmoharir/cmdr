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

    /// <summary>For an extract, the layout of the archive's entries and, for a new folder, its name. Null for every other kind.</summary>
    public ExtractOptions? Extract { get; init; }
}
