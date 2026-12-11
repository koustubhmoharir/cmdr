namespace Csvedit.Core.Document;

/// <summary>
/// The limits and places a <see cref="CsvDocument"/> uses. The defaults are the design's: a snapshot up to 64 MB is kept in memory and
/// a larger one goes to a folder under the system temp folder; the page cache holds 64 million field characters.
/// </summary>
public sealed record DocumentOptions
{
    /// <summary>The folder under which each document makes its own folder for snapshot files.</summary>
    public string TempRoot { get; init; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "csvedit");

    /// <summary>The largest file, in bytes, whose snapshot is kept in memory. A larger one is copied to a temp file.</summary>
    public long MemorySnapshotLimit { get; init; } = 64L * 1024 * 1024;

    /// <summary>The most cell reads a full formula job can perform. The default is 500 million.</summary>
    public long FormulaWorkLimit { get; init; } = 500_000_000;

    /// <summary>The most estimated bytes of results a full formula job can keep. The default is 64 MB.</summary>
    public long FormulaResultBudgetBytes { get; init; } = 64L * 1024 * 1024;

    /// <summary>The most field characters the page cache holds (the page just read is always kept).</summary>
    public long PageBudgetChars { get; init; } = 64_000_000;

    /// <summary>
    /// The largest file, in bytes, whose content is hashed to tell a touch from a change: a changed stat with the same length is a change only
    /// when the content hash differs. The hash of the base is taken in the background at open, and the save hashes what it writes. A larger file
    /// is compared by its stat alone. The default is 64 MB.
    /// </summary>
    public long ContentCheckLimit { get; init; } = 64L * 1024 * 1024;

    /// <summary>
    /// The estimated size, in bytes, of an overlay above which the document asks for a consolidation (<see cref="CsvDocument.NeedsConsolidation"/>).
    /// The memory of all overlays together is kept within twice this budget. The default is <see cref="Overlay.BudgetBytes"/> (32 MB).
    /// </summary>
    public long OverlayBudgetBytes { get; init; } = Overlay.BudgetBytes;

    /// <summary>
    /// The most bytes of generation files kept for undo across generations. Null means the default, computed when the document is opened:
    /// the smaller of 4 GB and the free space of the temp folder's drive less 1 GB, and at least 0.
    /// </summary>
    public long? DiskBudgetBytes { get; init; }
}
