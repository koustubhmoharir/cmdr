using System.Diagnostics;
using Csvedit.Core.Csv;

namespace Csvedit.Core.Document;

/// <summary>
/// A page of data rows: its byte offset, the 0-based number of its first row and its record count. A page is what
/// <see cref="CsvFile.ReadRecords(Stream, CsvFormat, long, int, long)"/> returns with <see cref="RecordIndex.PageRecords"/>
/// and <see cref="RecordIndex.PageChars"/>.
/// </summary>
public readonly record struct IndexPage(long Offset, int FirstRow, int Count);

/// <summary>
/// One batch of pages posted from the background scan to the UI thread, with what the batch adds to the index.
/// </summary>
internal sealed record IndexBatch(IReadOnlyList<IndexPage> Pages, int MaxFieldCount, bool HasMalformed, bool Complete);

/// <summary>
/// The pages of a file's data rows, built by a background scan (<see cref="BuildAsync"/>) or synchronously (<see cref="Build"/>).
/// Rows are 0-based data rows; the header is not a row. The index is not thread-safe by design: only the UI thread reads it
/// and applies the batches the scan posts (through <see cref="Append"/>, internal).
/// </summary>
public sealed class RecordIndex
{
    /// <summary>The most records in one page.</summary>
    public const int PageRecords = 256;

    /// <summary>The most field characters in one page: the page ends after the record that reaches this total.</summary>
    public const long PageChars = 1_000_000;

    /// <summary>The most pages in one batch posted by the scan, before it posts one.</summary>
    private const int MaxBatchPages = 1000;

    /// <summary>The longest time the scan holds pages before it posts them.</summary>
    private static readonly TimeSpan BatchInterval = TimeSpan.FromMilliseconds(50);

    private readonly List<IndexPage> _pages = [];

    /// <summary>An empty index for the data rows of start. The header's field count, when there is a header, starts <see cref="MaxFieldCount"/>.</summary>
    public RecordIndex(DataStart start)
    {
        ArgumentNullException.ThrowIfNull(start);
        DataOffset = start.Offset;
        if (start.Header is { } header) MaxFieldCount = header.Fields.Length + header.HiddenFields;
    }

    /// <summary>The pages appended so far, in row order. A live view: UI thread only.</summary>
    public IReadOnlyList<IndexPage> Pages => _pages;

    /// <summary>The number of rows in the pages appended so far (the sum of their counts).</summary>
    public int RowCount { get; private set; }

    /// <summary>The largest field count of the header and of the records, counting hidden fields.</summary>
    public int MaxFieldCount { get; private set; }

    /// <summary>True when a record appended so far is malformed.</summary>
    public bool HasMalformed { get; private set; }

    /// <summary>True when the scan has finished and every row is in the index.</summary>
    public bool Complete { get; private set; }

    /// <summary>The byte offset where the data rows start.</summary>
    public long DataOffset { get; }

    /// <summary>The exception that stopped the scan (a read error, or more rows than csvedit can show), or null.</summary>
    public Exception? Failure { get; private set; }

    /// <summary>The page holding row: the last page whose first row is at or before it.</summary>
    /// <exception cref="ArgumentOutOfRangeException">row is not in 0..RowCount-1.</exception>
    public int PageOf(int row)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, RowCount);
        int low = 0;
        int high = _pages.Count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (_pages[middle].FirstRow <= row) low = middle;
            else high = middle - 1;
        }
        return low;
    }

    /// <summary>Applies a batch from the scan. UI thread only.</summary>
    internal void Append(IndexBatch batch)
    {
        foreach (IndexPage page in batch.Pages)
        {
            _pages.Add(page);
            RowCount += page.Count;
        }
        MaxFieldCount = Math.Max(MaxFieldCount, batch.MaxFieldCount);
        HasMalformed |= batch.HasMalformed;
        Complete |= batch.Complete;
    }

    /// <summary>Records the exception that stopped the scan. UI thread only.</summary>
    internal void Fail(Exception exception)
    {
        Failure = exception;
    }

    /// <summary>
    /// Scans the data rows on a thread-pool task. The scan opens its own stream from source, reads pages from start.Offset to the end,
    /// and posts batches with <c>post(() => index.Append(batch))</c>: the first page at once, then whenever 50 ms have passed or 1,000
    /// pages have accumulated, and a last batch with <see cref="Complete"/> set. A failure (a read error, access denied, …) is posted
    /// as <c>post(() => index.Fail(exception))</c> and ends the scan. Cancellation is checked between pages: a cancelled scan posts
    /// nothing more and the task is cancelled.
    /// </summary>
    /// <param name="source">The bytes to scan.</param>
    /// <param name="format">The reading format.</param>
    /// <param name="start">Where the data rows start.</param>
    /// <param name="index">The index the batches are applied to.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    /// <param name="cancellation">Stops the scan between pages.</param>
    public static Task BuildAsync(IByteSource source, CsvFormat format, DataStart start, RecordIndex index, Action<Action> post, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(post);
        return Task.Run(() =>
        {
            try
            {
                using Stream stream = source.OpenRead();
                ReadPages(stream, format, start, index, post, cancellation);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Any failure (a read error, access denied, a file replaced by something unreadable) is the document's to show; nothing is
                // thrown into an unobserved task.
                post(() => index.Fail(exception));
            }
        }, cancellation);
    }

    /// <summary>
    /// Builds the index of the data rows of a stream on the calling thread, for tests and small files. A read error is recorded in
    /// <see cref="Failure"/>, as for <see cref="BuildAsync"/>.
    /// </summary>
    public static RecordIndex Build(Stream stream, CsvFormat format, DataStart start)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var index = new RecordIndex(start);
        try
        {
            ReadPages(stream, format, start, index, action => action(), CancellationToken.None);
        }
        catch (IOException exception)
        {
            index.Fail(exception);
        }
        return index;
    }

    /// <summary>The page loop shared by the background and the synchronous builds.</summary>
    private static void ReadPages(Stream stream, CsvFormat format, DataStart start, RecordIndex index, Action<Action> post, CancellationToken cancellation)
    {
        var pending = new List<IndexPage>();
        int pendingMaxFields = 0;
        bool pendingMalformed = false;
        bool anyPagePosted = false;
        int rows = 0;
        long offset = start.Offset;
        long lastPost = Stopwatch.GetTimestamp();

        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            CsvPage page = CsvFile.ReadRecords(stream, format, offset, PageRecords, PageChars);
            if (page.Records.Count == 0) break;

            if (rows > int.MaxValue - page.Records.Count)
                throw new IOException("The file has more rows than csvedit can show (2,147,483,647).");

            pending.Add(new IndexPage(page.Start, rows, page.Records.Count));
            rows += page.Records.Count;
            foreach (CsvRecord record in page.Records)
            {
                pendingMaxFields = Math.Max(pendingMaxFields, record.Fields.Length + record.HiddenFields);
                pendingMalformed |= record.Error is not null;
            }
            offset = page.End;

            bool due = Stopwatch.GetElapsedTime(lastPost) >= BatchInterval;
            if (!anyPagePosted || pending.Count >= MaxBatchPages || due)
            {
                PostBatch(pending, pendingMaxFields, pendingMalformed, complete: false, index, post);
                anyPagePosted = true;
                pending = [];
                pendingMaxFields = 0;
                pendingMalformed = false;
                lastPost = Stopwatch.GetTimestamp();
            }
            if (page.AtEnd) break;
        }

        PostBatch(pending, pendingMaxFields, pendingMalformed, complete: true, index, post);
    }

    private static void PostBatch(List<IndexPage> pages, int maxFields, bool malformed, bool complete, RecordIndex index, Action<Action> post)
    {
        var batch = new IndexBatch(pages, maxFields, malformed, complete);
        post(() => index.Append(batch));
    }
}
