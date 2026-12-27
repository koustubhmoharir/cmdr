namespace Shared.Core;

/// <summary>The layout of an extract, and the name of the new folder when the layout is <see cref="ArchiveLayout.NewFolder"/>.</summary>
public sealed record ExtractOptions(ArchiveLayout Layout, string? NewName);
