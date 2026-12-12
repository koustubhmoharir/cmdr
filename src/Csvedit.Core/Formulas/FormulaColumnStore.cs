using System.Runtime.InteropServices;

namespace Csvedit.Core.Formulas;

/// <summary>
/// Holds one column by row position. A single worker appends and seals it before publication.
/// Sealed values are immutable and can be read by the UI and later jobs. The owner releases the store after its readers finish.
/// </summary>
/// <param name="memoryBudget">The estimated in-memory value bytes available to this column.</param>
/// <param name="openSpill">Opens a new private read/write stream configured to delete its file on close.</param>
/// <param name="changeDiskBytes">Reserves a positive byte count before writing or releases it on disposal.</param>
/// <param name="cache">The bounded cache shared with other column stores.</param>
internal sealed class FormulaColumnStore(long memoryBudget, Func<FileStream> openSpill, Action<long> changeDiskBytes,
    FormulaColumnStore.PageCache cache) : IDisposable
{
    private const int PageSize = FormulaPageJobs.PageSize;
    private readonly object _gate = new();
    private List<FormulaValue>? _memory = [];
    private readonly List<(long Offset, long Bytes)> _pages = [];
    private FileStream? _file;
    private BinaryWriter? _writer;
    private BinaryReader? _reader;
    private long _diskBytes;
    private long _end;
    private FormulaValue _last;
    private bool _sealed;
    private bool _disposed;

    /// <summary>Gets the number of appended rows.</summary>
    internal int Count { get; private set; }

    /// <summary>Gets the estimated bytes of the values retained in memory.</summary>
    internal long MemoryBytes { get; private set; }

    /// <summary>Appends one value, switching to a paged spill file when the column exceeds its memory allowance.</summary>
    internal void Append(FormulaValue value)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_sealed) throw new InvalidOperationException("The formula column is sealed.");
        long bytes = ValueBytes(value);
        if (_memory is not null && Count < Array.MaxLength && bytes <= memoryBudget - MemoryBytes)
        {
            _memory.Add(value);
            MemoryBytes += bytes;
        }
        else
        {
            if (_memory is { } buffered)
            {
                _file = openSpill();
                _writer = new BinaryWriter(_file);
                _reader = new BinaryReader(_file);
                for (int row = 0; row < buffered.Count; row++) Write(row, buffered[row]);
                _memory = null;
                MemoryBytes = 0;
            }

            Write(Count, value);
        }

        _last = value;
        Count++;
    }

    /// <summary>Flushes the final page and prevents further appends.</summary>
    internal void Seal()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _writer?.Flush();
        _last = default;
        _sealed = true;
    }

    /// <summary>Reads an appended row. Positions past the stored extent are blank.</summary>
    internal FormulaValue Read(int row)
    {
        if ((uint)row >= (uint)Count) return FormulaValue.Blank;
        if (_memory is { } values) return values[row];
        if (!_sealed && row == Count - 1) return _last;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            int page = row / PageSize;
            int offset = row % PageSize;
            if (cache.Find(this, page) is { } cached) return cached[offset];

            (long start, long bytes) = _pages[page];
            _file!.Position = start;
            if ((_sealed || page < Count / PageSize) && cache.CanKeep(bytes))
            {
                var loaded = new FormulaValue[Math.Min(PageSize, Count - page * PageSize)];
                for (int index = 0; index < loaded.Length; index++) loaded[index] = ReadValue(_reader!);
                cache.Add(this, page, loaded, bytes);
                return loaded[offset];
            }

            // Large pages are scanned without retaining other rows' text.
            for (int index = 0; index < offset; index++) SkipValue(_reader!);
            return ReadValue(_reader!);
        }
    }

    /// <summary>Releases cached values, closes and deletes the spill file, and returns its disk reservation.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        cache.Remove(this);
        _memory = null;
        try
        {
            _file?.Dispose();
        }
        finally
        {
            changeDiskBytes(-_diskBytes);
        }
    }

    /// <summary>Estimates a value's memory usage in a result column.</summary>
    private static long ValueBytes(FormulaValue value) => FormulaJobs.BytesPerValue +
        (value.Kind == FormulaValueKind.Text ? 2L * value.ToText().Length : 0);

    /// <summary>Appends a binary value and updates the page offset and size.</summary>
    private void Write(int row, FormulaValue value)
    {
        long size = value.Kind switch
        {
            FormulaValueKind.Text => 3L + 2L * value.ToText().Length,
            FormulaValueKind.Integer or FormulaValueKind.Number or FormulaValueKind.Date => 9,
            FormulaValueKind.Decimal => 17,
            FormulaValueKind.Boolean => 2,
            FormulaValueKind.DateTime => 18,
            _ => 1,
        };
        changeDiskBytes(size);
        _diskBytes += size;

        if (row % PageSize == 0) _pages.Add((_end, 0));
        (long offset, long bytes) = _pages[^1];
        _pages[^1] = (offset, bytes + ValueBytes(value));
        if (_file!.Position != _end) _file.Position = _end;
        WriteValue(_writer!, value);
        _end += size;
    }

    /// <summary>Writes values without losing their types or UTF-16 code units.</summary>
    private static void WriteValue(BinaryWriter writer, FormulaValue value)
    {
        byte tag = value.Kind == FormulaValueKind.Error ? (byte)(value.ToText() switch
        {
            "#VALUE!" => 8, "#DIV/0!" => 9, "#REF!" => 10, "#NUM!" => 11,
            "…" => 12, "#N/A" => 13, _ => throw new InvalidDataException("Unknown formula error."),
        }) : (byte)value.Kind;
        writer.Write(tag);
        switch (value.Kind)
        {
            case FormulaValueKind.Text:
                string content = value.ToText();
                writer.Write((ushort)content.Length);
                writer.Write(MemoryMarshal.AsBytes(content.AsSpan()));
                break;
            case FormulaValueKind.Integer: writer.Write(value.Integer); break;
            case FormulaValueKind.Decimal: writer.Write(value.Decimal); break;
            case FormulaValueKind.Number: writer.Write(value.Number); break;
            case FormulaValueKind.Boolean: writer.Write(value.Boolean); break;
            case FormulaValueKind.Date: writer.Write(value.Temporal.Ticks); break;
            case FormulaValueKind.DateTime:
                writer.Write(value.Temporal.Ticks); writer.Write(value.Offset.HasValue);
                writer.Write(value.Offset?.Ticks ?? 0); break;
        }
    }

    private static FormulaValue ReadValue(BinaryReader reader) => reader.ReadByte() switch
    {
        0 => FormulaValue.FromText(string.Create(reader.ReadUInt16(), reader.BaseStream,
            static (chars, stream) => stream.ReadExactly(MemoryMarshal.AsBytes(chars)))),
        1 => FormulaValue.FromInteger(reader.ReadInt64()),
        2 => FormulaValue.FromDecimal(reader.ReadDecimal()),
        3 => FormulaValue.FromNumber(reader.ReadDouble()),
        4 => FormulaValue.FromBoolean(reader.ReadBoolean()),
        5 => FormulaValue.FromDate(new DateTime(reader.ReadInt64())),
        6 => ReadDateTime(reader),
        8 => FormulaValue.ValueError, 9 => FormulaValue.DivideByZero,
        10 => FormulaValue.ReferenceError, 11 => FormulaValue.NumberError,
        12 => FormulaValue.Unavailable, 13 => FormulaValue.NotAvailable,
        _ => throw new InvalidDataException("Invalid formula value tag."),
    };

    private static FormulaValue ReadDateTime(BinaryReader reader)
    {
        var date = new DateTime(reader.ReadInt64());
        bool hasOffset = reader.ReadBoolean();
        long ticks = reader.ReadInt64();
        return FormulaValue.FromDateTime(date, hasOffset ? TimeSpan.FromTicks(ticks) : null);
    }

    private static void SkipValue(BinaryReader reader)
    {
        int bytes = reader.ReadByte() switch
        {
            0 => 2 * reader.ReadUInt16(), 1 or 3 or 5 => 8, 2 => 16,
            4 => 1, 6 => 17, _ => 0,
        };
        if (bytes > 0) reader.BaseStream.Seek(bytes, SeekOrigin.Current);
    }

    /// <summary>Shares a small, byte-limited page cache across all spilled columns of one engine.</summary>
    internal sealed class PageCache(long budget)
    {
        private readonly LinkedList<(FormulaColumnStore Store, int Page, FormulaValue[] Values, long Bytes)> _pages = [];
        private long _bytes;

        /// <summary>Gets whether an entire page fits in the cache.</summary>
        internal bool CanKeep(long bytes) => bytes <= budget;

        /// <summary>Finds a page and moves it to the most recently used position.</summary>
        internal FormulaValue[]? Find(FormulaColumnStore store, int page)
        {
            lock (_pages)
            {
                for (var node = _pages.First; node is not null; node = node.Next)
                {
                    if (node.Value.Store != store || node.Value.Page != page) continue;
                    _pages.Remove(node);
                    _pages.AddFirst(node);
                    return node.Value.Values;
                }
                return null;
            }
        }

        /// <summary>Keeps a page and evicts old pages to stay within both limits.</summary>
        internal void Add(FormulaColumnStore store, int page, FormulaValue[] values, long bytes)
        {
            lock (_pages)
            {
                _pages.AddFirst((store, page, values, bytes));
                _bytes += bytes;
                while (_bytes > budget || _pages.Count > 4)
                {
                    _bytes -= _pages.Last!.Value.Bytes;
                    _pages.RemoveLast();
                }
            }
        }

        /// <summary>Releases all cached pages of a disposed column.</summary>
        internal void Remove(FormulaColumnStore store)
        {
            lock (_pages)
            {
                for (var node = _pages.First; node is not null;)
                {
                    var next = node.Next;
                    if (node.Value.Store == store)
                    {
                        _bytes -= node.Value.Bytes;
                        _pages.Remove(node);
                    }
                    node = next;
                }
            }
        }
    }
}
