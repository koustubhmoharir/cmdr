namespace Shared.Core;

/// <summary>The formats that <see cref="ArchiveContents"/> recognises. The format is found from the content of the file, not its name.</summary>
public enum ArchiveFormat
{
    /// <summary>A zip archive, including an empty one.</summary>
    Zip,

    /// <summary>A plain tar archive.</summary>
    Tar,

    /// <summary>A tar archive compressed with gzip, as in a .tar.gz or .tgz file.</summary>
    TarGzip,

    /// <summary>A 7-Zip archive.</summary>
    SevenZip,

    /// <summary>A rar archive, a single file or the parts of a split one.</summary>
    Rar,

    /// <summary>A tar archive compressed with xz, as in a .tar.xz or .txz file.</summary>
    TarXz,

    /// <summary>A tar archive compressed with bzip2, as in a .tar.bz2 or .tbz2 file.</summary>
    TarBzip2,

    /// <summary>A tar archive compressed with zstandard, as in a .tar.zst or .tzst file.</summary>
    TarZstd,
}

/// <summary>Facts about the formats that the readers and the planner share.</summary>
internal static class ArchiveFormats
{
    /// <summary>
    /// Whether a backslash separates the parts of an entry's name. Zip tools on Windows write it, and the library reads 7z and rar names with
    /// the backslash as well, so these formats are read the way zip is.
    /// </summary>
    internal static bool BackslashSeparates(this ArchiveFormat format) =>
        format is ArchiveFormat.Zip or ArchiveFormat.SevenZip or ArchiveFormat.Rar;
}
