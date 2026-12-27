namespace Shared.Core;

/// <summary>
/// What the attributes of a rar entry say. The attributes are a unix mode when their type bits are a regular file, a folder or a link, and
/// Windows attributes otherwise. Pure functions, so that they are tested with values, since no fixture holds a link.
/// </summary>
internal static class RarAttributes
{
    private const uint TypeMask = 0xF000;
    private const uint TypeDirectory = 0x4000;
    private const uint TypeFile = 0x8000;
    private const uint TypeLink = 0xA000;
    private const uint WindowsReparsePoint = 0x400;
    private const uint PermissionMask = 0xFFF;

    /// <summary>Whether the attributes are a unix mode, rather than Windows attributes.</summary>
    internal static bool IsUnixMode(uint attributes) => (attributes & TypeMask) is TypeFile or TypeDirectory or TypeLink;

    /// <summary>The permission bits of the mode, or null when the attributes are not a unix mode, or the bits are all zero.</summary>
    internal static UnixFileMode? Mode(uint attributes) =>
        IsUnixMode(attributes) && (attributes & PermissionMask) != 0 ? (UnixFileMode)(attributes & PermissionMask) : null;

    /// <summary>
    /// The kind of an entry that is not a redirection: a symbolic link whose target is its content, a folder, or a file. Windows attributes
    /// are always a file here, since a folder is marked by the library.
    /// </summary>
    internal static ArchiveEntryKind KindOf(uint attributes)
    {
        if (!IsUnixMode(attributes))
        {
            return ArchiveEntryKind.File;
        }

        return (attributes & TypeMask) switch
        {
            TypeLink => ArchiveEntryKind.SymbolicLink,
            TypeDirectory => ArchiveEntryKind.Directory,
            _ => ArchiveEntryKind.File,
        };
    }

    /// <summary>
    /// The kind of a redirection (rar 5 names a target instead of storing one). It is a symbolic link when the mode is a link, or when the
    /// attributes are Windows ones with the reparse-point bit. Otherwise it is a hard link, which is a copy of the file it names.
    /// </summary>
    /// <remarks>
    /// The reparse bit has the value of a unix setgid bit, so it counts only in Windows attributes, where it means what it says.
    /// </remarks>
    internal static ArchiveEntryKind RedirectKind(uint attributes)
    {
        bool link = IsUnixMode(attributes) ? (attributes & TypeMask) == TypeLink : (attributes & WindowsReparsePoint) != 0;
        return link ? ArchiveEntryKind.SymbolicLink : ArchiveEntryKind.HardLink;
    }

    /// <summary>Whether the attributes are a link whose target is stored as the content of the entry, as rar 4 and 7z store them.</summary>
    internal static bool IsLinkMode(uint attributes) => IsUnixMode(attributes) && (attributes & TypeMask) == TypeLink;
}
