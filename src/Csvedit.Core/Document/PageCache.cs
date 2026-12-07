using Csvedit.Core.Csv;

namespace Csvedit.Core.Document;

/// <summary>
/// Decoded pages of a document's rows, read on a miss through one stream from the source and kept least recently used first.
/// The cache evicts the least recently used pages while the field characters it holds exceed the budget; the page just read is
/// never evicted. UI thread only: the index it reads is UI-thread state, and the stream is not shared.
/// </summary>
public sealed class PageCache : IDisposable
{
    private sealed class Held
    {
        public required CsvRecord[] Records { get; init; }
        public required long Chars { get; init; }
        public required LinkedListNode<int> Node { get; init; }
    }

    private readonly CsvFormat _format;
    private readonly RecordIndex _index;
    private readonly long _budgetChars;
    private readonly Stream _stream;
    private readonly Dictionary<int, Held> _held = [];

    /// <summary>The held pages, most recently used first.</summary>
    private readonly LinkedList<int> _recency = new();

    /// <summary>Creates an empty cache over source, opening one stream from it. The source is not disposed by the cache.</summary>
    /// <param name="source">The bytes the index was built from.</param>
    /// <param name="format">The reading format.</param>
    /// <param name="index">The index whose pages are read.</param>
    /// <param name="budgetChars">The most field characters held, except for the page just read.</param>
    public PageCache(IByteSource source, CsvFormat format, RecordIndex index, long budgetChars = 64_000_000)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(index);
        ArgumentOutOfRangeException.ThrowIfNegative(budgetChars);
        _format = format;
        _index = index;
        _budgetChars = budgetChars;
        _stream = source.OpenRead();
    }

    /// <summary>The field characters of the pages held.</summary>
    public long HeldChars { get; private set; }

    /// <summary>The records of a page, read on a miss.</summary>
    /// <exception cref="ArgumentOutOfRangeException">page is not an index of <see cref="RecordIndex.Pages"/>.</exception>
    /// <exception cref="IOException">The page's records cannot all be read: the file changed after it was indexed.</exception>
    public IReadOnlyList<CsvRecord> Page(int page)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(page);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(page, _index.Pages.Count);

        if (_held.TryGetValue(page, out Held? hit))
        {
            _recency.Remove(hit.Node);
            _recency.AddFirst(hit.Node);
            return hit.Records;
        }

        IndexPage info = _index.Pages[page];
        if (info.Offset > _stream.Length) throw new IOException("The file changed while it was read.");
        CsvPage read = CsvFile.ReadRecords(_stream, _format, info.Offset, info.Count, long.MaxValue);
        if (read.Records.Count != info.Count) throw new IOException("The file changed while it was read.");

        long chars = 0;
        foreach (CsvRecord record in read.Records)
            foreach (string field in record.Fields) chars += field.Length;

        var node = new LinkedListNode<int>(page);
        _recency.AddFirst(node);
        _held[page] = new Held { Records = read.Records.ToArray(), Chars = chars, Node = node };
        HeldChars += chars;
        EvictOverBudget(page);
        return _held[page].Records;
    }

    /// <summary>The record of a row, read through its page.</summary>
    /// <exception cref="ArgumentOutOfRangeException">row is not in 0..RowCount-1.</exception>
    /// <exception cref="IOException">The row's page cannot be read: the file changed after it was indexed.</exception>
    public CsvRecord Record(int row)
    {
        int page = _index.PageOf(row);
        return Page(page)[row - _index.Pages[page].FirstRow];
    }

    /// <summary>Drops every held page. The stream stays open.</summary>
    public void Clear()
    {
        _held.Clear();
        _recency.Clear();
        HeldChars = 0;
    }

    /// <summary>Closes the stream and drops the pages.</summary>
    public void Dispose()
    {
        Clear();
        _stream.Dispose();
    }

    /// <summary>Evicts least recently used pages while over the budget. The page just read is at the front and is kept.</summary>
    private void EvictOverBudget(int justRead)
    {
        while (HeldChars > _budgetChars && _recency.Count > 1)
        {
            LinkedListNode<int>? last = _recency.Last;
            if (last is null || last.Value == justRead) break;
            _recency.RemoveLast();
            HeldChars -= _held[last.Value].Chars;
            _held.Remove(last.Value);
        }
    }
}
