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

    /// <summary>The most field characters the page cache holds (the page just read is always kept).</summary>
    public long PageBudgetChars { get; init; } = 64_000_000;
}
