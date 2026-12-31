namespace Shared.Core;

/// <summary>
/// One entry of a folder as a file browser shows it. <see cref="Size"/> is null for a folder, and <see cref="Size"/> and
/// <see cref="Modified"/> are null when they cannot be read. A link to a folder is a folder, and <see cref="IsReparsePoint"/> is
/// true for every link, so that a walk does not follow a link into a loop.
/// </summary>
public sealed record FolderEntry(string Name, string FullPath, bool IsFolder, bool IsReparsePoint, long? Size, DateTime? Modified)
{
    /// <summary>The extension of the name with its dot, as <see cref="Path.GetExtension(string)"/> gives it. Empty for a folder.</summary>
    public string Extension => IsFolder ? "" : Path.GetExtension(Name);

    /// <summary>
    /// Whether the entry is a symbolic link, and whether it leads anywhere. <see cref="IsReparsePoint"/> is also true for entries that are not links,
    /// so this is what a user is shown.
    /// </summary>
    public EntryLink Link { get; init; }

    /// <summary>The platform details, or null until they are read (see <see cref="FileDetailsReader"/>). Not part of the listing itself.</summary>
    public FileDetails? Details { get; init; }
}
