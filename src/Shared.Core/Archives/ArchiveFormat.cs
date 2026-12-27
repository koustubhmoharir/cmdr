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
}
