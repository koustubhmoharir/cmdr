namespace Shared.Core;

/// <summary>
/// What an archive holds, from one forward pass over its entries: its format, the name of its single top-level folder when it has one,
/// the items that would land directly in the folder that holds them, the file entries and the bytes of their content, and the entries that
/// an extraction would leave out.
/// </summary>
/// <remarks>
/// Directories that exist only as a part of a path count too. Refused entries do not count for the layout, so the counts describe what an
/// extraction would place. A tar.gz must be decompressed to its end to be read, so this takes as long as the archive does to decompress.
/// </remarks>
public sealed record ArchiveContents(
    ArchiveFormat Format,
    string? TopLevelDirectory,
    int DirectItems,
    int FileCount,
    long TotalSize,
    IReadOnlyList<ArchiveRefusal> Refused)
{
    /// <summary>The entries that an extraction writes: files, links and hard links. It is the total that progress counts.</summary>
    internal int ItemCount { get; init; }

    /// <summary>
    /// Reads the archive at <paramref name="path"/>. The format is found from its content.
    /// </summary>
    /// <param name="path">The archive's file.</param>
    /// <param name="cancellation">Stops the read. It is checked for each entry, and at least every 64 KiB of a tar.gz.</param>
    /// <exception cref="ArchiveException">The file is not an archive that termex reads, it is damaged, or it is protected by a password.</exception>
    /// <exception cref="OperationCanceledException">The read was cancelled.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static ArchiveContents Read(string path, CancellationToken cancellation) =>
        Read(path, cancellation, ArchivePlanner.DefaultCaseInsensitive);

    /// <summary>The scan with the case rule given, so that a test can make the rule for a case-insensitive system on Linux.</summary>
    internal static ArchiveContents Read(string path, CancellationToken cancellation, bool caseInsensitive)
    {
        ArgumentNullException.ThrowIfNull(path);
        using OpenedArchive opened = ArchiveOpener.Open(path, cancellation, forward: false);
        ArchivePlanner planner = ArchivePlanner.ForScan(opened.Format, caseInsensitive);
        ArchiveEntry? entry;
        while ((entry = opened.Reader.Next()) is not null)
        {
            cancellation.ThrowIfCancellationRequested();
            planner.Plan(entry);
        }

        return planner.Summarize(opened.Format);
    }
}
