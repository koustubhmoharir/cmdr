using Csvedit.Core.Csv;

namespace Csvedit.Core.Document;

/// <summary>
/// Reads the base records of a <see cref="DocumentSnapshot"/> from its own stream, one per thread: a search opens one, and the stream and
/// the one-page cache are not shared. Pages are read by their offsets in the snapshot's copy of the index, so the reader works while the
/// index is still growing. Not thread-safe; dispose it when the work is done.
/// </summary>
public sealed class SnapshotReader : IDisposable
{
    private readonly Stream _stream;
    private readonly CsvFormat _format;
    private readonly IReadOnlyList<IndexPage> _pages;
    private int _page = -1;
    private CsvRecord[] _records = [];

    /// <summary>Opens a stream over the snapshot's source for the reader.</summary>
    internal SnapshotReader(IByteSource source, CsvFormat format, IReadOnlyList<IndexPage> pages)
    {
        _format = format;
        _pages = pages;
        _stream = source.OpenRead();
    }

    /// <summary>The record of a base row of the snapshot, read through its page.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The row is not in the pages the snapshot copied.</exception>
    /// <exception cref="IOException">The page cannot be read in full: the bytes changed after they were indexed.</exception>
    internal CsvRecord Record(int row)
    {
        int page = PageOf(row);
        if (page != _page)
        {
            _records = ReadPage(page);
            _page = page;
        }

        return _records[row - _pages[page].FirstRow];
    }

    // The last page whose first row is at or before the row.
    private int PageOf(int row)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        int low = 0;
        int high = _pages.Count - 1;
        if (high < 0 || row >= _pages[high].FirstRow + _pages[high].Count)
        {
            throw new ArgumentOutOfRangeException(nameof(row));
        }

        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (_pages[middle].FirstRow <= row) low = middle;
            else high = middle - 1;
        }

        return low;
    }

    private CsvRecord[] ReadPage(int page)
    {
        IndexPage info = _pages[page];
        if (info.Offset > _stream.Length) throw new IOException("The file changed while it was read.");
        CsvPage read = CsvFile.ReadRecords(_stream, _format, info.Offset, info.Count, long.MaxValue);
        if (read.Records.Count != info.Count) throw new IOException("The file changed while it was read.");
        return read.Records.ToArray();
    }

    /// <summary>Closes the stream.</summary>
    public void Dispose() => _stream.Dispose();
}
