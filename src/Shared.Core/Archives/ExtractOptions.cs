namespace Shared.Core;

/// <summary>
/// The layout of an extract, and the name of the new folder when the layout is <see cref="ArchiveLayout.NewFolder"/>. With a
/// <see cref="Selection"/>, only what the selection holds is extracted, and it is always placed as it is, so the layout is ignored. The run
/// disposes the selection when it ends.
/// </summary>
public sealed record ExtractOptions(ArchiveLayout Layout, string? NewName)
{
    /// <summary>The entries to copy out of an archive that is open, instead of the whole archive.</summary>
    public ArchiveSelection? Selection { get; init; }
}
