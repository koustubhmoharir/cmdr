namespace Shared.Core;

/// <summary>
/// What a running <see cref="FileJob"/> is doing, for a UI to poll from another thread. Each property is read under one lock, so it is
/// never torn, but the properties are not read together.
/// </summary>
/// <remarks>
/// For a copy or a move, <see cref="ItemsDone"/> counts the files and links finished, whatever the outcome, and the totals count the same
/// things with their bytes. For a delete, every entry removed is counted and the totals stay null. The totals also stay null for a move
/// that is done by renames alone, because nothing is scanned.
/// </remarks>
public sealed class FileJobProgress
{
    private readonly object _lock = new();
    private string? _current;
    private int _itemsDone;
    private int? _itemsTotal;
    private long _bytesDone;
    private long? _bytesTotal;

    /// <summary>The path of the entry the job is handling now, or null before it starts and after it ends.</summary>
    public string? Current
    {
        get
        {
            lock (_lock)
            {
                return _current;
            }
        }
    }

    /// <summary>The entries finished so far.</summary>
    public int ItemsDone
    {
        get
        {
            lock (_lock)
            {
                return _itemsDone;
            }
        }
    }

    /// <summary>The entries to do, once they have been counted. Null while counting and when the job does not count.</summary>
    public int? ItemsTotal
    {
        get
        {
            lock (_lock)
            {
                return _itemsTotal;
            }
        }
    }

    /// <summary>The bytes of file content copied so far.</summary>
    public long BytesDone
    {
        get
        {
            lock (_lock)
            {
                return _bytesDone;
            }
        }
    }

    /// <summary>The bytes to copy, once they have been counted. Null while counting and when the job does not count.</summary>
    public long? BytesTotal
    {
        get
        {
            lock (_lock)
            {
                return _bytesTotal;
            }
        }
    }

    /// <summary>Called on the job's thread after each change, so that a test can stop a job at a known point. Not used by the UI.</summary>
    internal Action<string?>? OnCurrent { get; set; }

    /// <summary>Called on a delete's thread for a folder, after it was seen to be one and before it is opened and listed. For tests.</summary>
    internal Action<string>? OnEntering { get; set; }

    /// <summary>Gives the device that a delete by folder handles sees for a folder, from the real one. For tests, which cannot mount.</summary>
    internal Func<string, ulong, ulong>? DeviceSeen { get; set; }

    /// <summary>Called on the job's thread after each chunk of content is copied, with the bytes done so far.</summary>
    internal Action<long>? OnBytes { get; set; }

    internal void SetCurrent(string? path)
    {
        lock (_lock)
        {
            _current = path;
        }

        OnCurrent?.Invoke(path);
    }

    internal void ItemDone()
    {
        lock (_lock)
        {
            _itemsDone++;
        }
    }

    internal void AddTotals(int items, long bytes)
    {
        lock (_lock)
        {
            _itemsTotal = (_itemsTotal ?? 0) + items;
            _bytesTotal = (_bytesTotal ?? 0) + bytes;
        }
    }

    internal void AddBytes(long bytes)
    {
        long done;
        lock (_lock)
        {
            _bytesDone += bytes;
            done = _bytesDone;
        }

        OnBytes?.Invoke(done);
    }
}
