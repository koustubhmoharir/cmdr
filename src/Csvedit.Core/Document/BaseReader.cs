using Csvedit.Core.Csv;

namespace Csvedit.Core.Document;

/// <summary>
/// Reads the records of a complete index from its own stream, for the save on a background thread. It caches the last page it read.
/// The index must be complete: a complete index is not changed, so reading its pages from another thread is safe, while the UI thread
/// keeps its own page cache and stream. Not thread-safe: one reader per thread.
/// </summary>
internal sealed class BaseReader : IDisposable
{
    private readonly Stream _stream;
    private readonly CsvFormat _format;
    private readonly RecordIndex _index;
    private int _page = -1;
    private CsvRecord[] _records = [];

    /// <summary>Opens a stream over source for the reader.</summary>
    /// <exception cref="InvalidOperationException">The index is not complete.</exception>
    public BaseReader(IByteSource source, CsvFormat format, RecordIndex index)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(index);
        if (!index.Complete) throw new InvalidOperationException("The index is not complete.");
        _format = format;
        _index = index;
        _stream = source.OpenRead();
    }

    /// <summary>The record of a base row, read through its page.</summary>
    /// <exception cref="IOException">The page cannot be read in full: the bytes changed after they were indexed.</exception>
    public CsvRecord Record(int row)
    {
        int page = _index.PageOf(row);
        if (page != _page)
        {
            _records = ReadPage(page);
            _page = page;
        }

        return _records[row - _index.Pages[page].FirstRow];
    }

    private CsvRecord[] ReadPage(int page)
    {
        IndexPage info = _index.Pages[page];
        if (info.Offset > _stream.Length) throw new IOException("The file changed while it was read.");
        CsvPage read = CsvFile.ReadRecords(_stream, _format, info.Offset, info.Count, long.MaxValue);
        if (read.Records.Count != info.Count) throw new IOException("The file changed while it was read.");
        return read.Records.ToArray();
    }

    /// <summary>Closes the stream.</summary>
    public void Dispose() => _stream.Dispose();
}
