using System.Globalization;
using System.Text.Json;
using Shared.Core;

namespace Csvedit.Core.Document;

/// <summary>
/// The layout remembered for one file: the delimiter, the skipped lines and the header choice, plus the frozen columns and the
/// column widths set by hand (by column index).
/// </summary>
/// <exception cref="ArgumentOutOfRangeException">SkipLines or FrozenColumns is negative.</exception>
/// <exception cref="ArgumentException">
/// Delimiter is a quote, CR, LF or surrogate, or a column width is below 1 or a column index is negative.
/// </exception>
public sealed record StoredLayout(char Delimiter, int SkipLines, bool HasHeader, int FrozenColumns, IReadOnlyDictionary<int, int> ColumnWidths)
{
    /// <summary>The delimiter; a quote, CR, LF or surrogate is refused.</summary>
    public char Delimiter { get; init; } = CsvLayout.IsDelimiterAllowed(Delimiter)
        ? Delimiter
        : throw new ArgumentException("The delimiter must be a BMP character other than quote, CR or LF.", nameof(Delimiter));

    /// <summary>The lines skipped before the data; never negative.</summary>
    public int SkipLines { get; init; } = SkipLines >= 0 ? SkipLines : throw new ArgumentOutOfRangeException(nameof(SkipLines));

    /// <summary>The number of frozen columns; never negative.</summary>
    public int FrozenColumns { get; init; } = FrozenColumns >= 0 ? FrozenColumns : throw new ArgumentOutOfRangeException(nameof(FrozenColumns));

    /// <summary>The widths by column index: an index is at least 0 and a width at least 1.</summary>
    public IReadOnlyDictionary<int, int> ColumnWidths { get; init; } = CheckWidths(ColumnWidths);

    private static IReadOnlyDictionary<int, int> CheckWidths(IReadOnlyDictionary<int, int> widths)
    {
        ArgumentNullException.ThrowIfNull(widths);
        foreach (var (column, width) in widths)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(column);
            ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        }
        return widths;
    }
}

/// <summary>
/// The per-file memory of layouts, kept in the user's profile beside the recent files (see <see cref="DefaultStorePath"/>),
/// most recent first, at most <see cref="MaxEntries"/> entries. Files are keyed by their full path, compared as
/// <see cref="PathComparison"/> compares paths.
/// </summary>
public sealed class LayoutStore
{
    /// <summary>The maximum number of files remembered.</summary>
    public const int MaxEntries = 200;

    private const string StoreFileName = "layouts.json";

    private readonly string _storePath;
    private readonly List<Entry> _entries;

    // The entries remembered since the last save that worked, oldest first.
    private readonly List<Entry> _unsaved = [];

    private LayoutStore(string storePath, List<Entry> entries)
    {
        _storePath = storePath;
        _entries = entries;
    }

    /// <summary>
    /// The store location: <c>layouts.json</c> in the folder of <see cref="RecentFiles.DefaultStorePathFor"/> for "csvedit".
    /// Null when that folder is unknown.
    /// </summary>
    public static string? DefaultStorePath()
    {
        string? recent = RecentFiles.DefaultStorePathFor("csvedit");
        if (recent is null) return null;
        return Path.Combine(Path.GetDirectoryName(recent)!, StoreFileName);
    }

    /// <summary>
    /// The message of the last failed save, or null when the last save succeeded (or none was attempted). <see cref="Remember"/>
    /// never throws for a failed save; it sets this instead.
    /// </summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// Reads the store. Never throws: a missing, unreadable or malformed file, or a JSON null, gives an empty store. An entry with an
    /// invalid value (a bad path, delimiter, skip count, frozen count or width) is dropped, and so is a later duplicate of a path.
    /// The store keeps at most <see cref="MaxEntries"/> entries.
    /// </summary>
    /// <param name="storePath">The store file. It need not exist.</param>
    public static LayoutStore Load(string storePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(storePath);

        string fullPath = Path.GetFullPath(storePath);
        var entries = new List<Entry>();
        LayoutStoreData? data = ReadData(fullPath);

        if (data?.Layouts is not null)
        {
            StringComparer comparer = PathComparison.Comparer;
            var seen = new HashSet<string>(comparer);
            foreach (LayoutEntryData? item in data.Layouts)
            {
                if (entries.Count >= MaxEntries) break;
                if (item is null || TryReadEntry(item) is not { } entry) continue;
                if (seen.Add(entry.FullPath)) entries.Add(entry);
            }
        }

        return new LayoutStore(fullPath, entries);
    }

    /// <summary>The layout remembered for a file, or null when none is. The path is compared as its full path.</summary>
    public StoredLayout? Find(string fullPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(fullPath);

        string path = Path.GetFullPath(fullPath);
        StringComparer comparer = PathComparison.Comparer;
        return _entries.FirstOrDefault(entry => comparer.Equals(entry.FullPath, path))?.Layout;
    }

    /// <summary>
    /// Remembers the layout of a file as the most recent entry (replacing any earlier entry for it), keeps the
    /// <see cref="MaxEntries"/> most recent, and saves the store through <see cref="AtomicFile"/>. The store is read again first, so
    /// that what another instance saved is kept; one that is missing or cannot be read is written from memory. A failed save is not thrown:
    /// <see cref="LastError"/> says why. The layout is remembered in memory either way.
    /// </summary>
    /// <param name="fullPath">The file's path, which is stored as its full path.</param>
    /// <param name="layout">The layout to remember.</param>
    public void Remember(string fullPath, StoredLayout layout)
    {
        ArgumentException.ThrowIfNullOrEmpty(fullPath);
        ArgumentNullException.ThrowIfNull(layout);

        var remembered = new Entry(Path.GetFullPath(fullPath), layout);
        _unsaved.Add(remembered);
        if (ReadData(_storePath) is null)
        {
            Put(remembered);
        }
        else
        {
            List<Entry> stored = Load(_storePath)._entries;
            _entries.Clear();
            _entries.AddRange(stored);
            foreach (Entry entry in _unsaved) Put(entry);
        }

        LastError = Save();
        if (LastError is null) _unsaved.Clear();
    }

    // Puts an entry at the front, in place of any earlier one for its file.
    private void Put(Entry added)
    {
        StringComparer comparer = PathComparison.Comparer;
        _entries.RemoveAll(entry => comparer.Equals(entry.FullPath, added.FullPath));
        _entries.Insert(0, added);
        if (_entries.Count > MaxEntries) _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
    }

    // Returns null when the save failed, with the reason in the message.
    private string? Save()
    {
        try
        {
            var data = new LayoutStoreData { Layouts = _entries.Select<Entry, LayoutEntryData?>(ToData).ToList() };
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(data, LayoutStoreJsonContext.Default.LayoutStoreData);
            AtomicFile.WriteExact(_storePath, json);
            return null;
        }
        catch (IOException ex)
        {
            return $"Could not save the layouts to {_storePath}: {ex.Message}";
        }
        catch (UnauthorizedAccessException ex)
        {
            return $"Could not save the layouts to {_storePath}: {ex.Message}";
        }
    }

    private static LayoutEntryData ToData(Entry entry) => new()
    {
        Path = entry.FullPath,
        Delimiter = entry.Layout.Delimiter.ToString(),
        SkipLines = entry.Layout.SkipLines,
        HasHeader = entry.Layout.HasHeader,
        FrozenColumns = entry.Layout.FrozenColumns,
        ColumnWidths = entry.Layout.ColumnWidths.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value),
    };

    // Returns null for an entry with an invalid value; the entry is dropped.
    private static Entry? TryReadEntry(LayoutEntryData item)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(item.Path) || !Path.IsPathFullyQualified(item.Path)) return null;
            if (item.Delimiter is not { Length: 1 } delimiter) return null;

            var widths = new Dictionary<int, int>();
            foreach (var (key, width) in item.ColumnWidths ?? new Dictionary<string, int>())
            {
                if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int column))
                    return null;
                widths[column] = width;
            }

            var layout = new StoredLayout(delimiter[0], item.SkipLines, item.HasHeader, item.FrozenColumns, widths);
            return new Entry(Path.GetFullPath(item.Path), layout);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    // Returns null for a missing or unreadable file, malformed JSON, or a JSON null document.
    private static LayoutStoreData? ReadData(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;

            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) bytes = bytes[3..];
            return JsonSerializer.Deserialize(bytes, LayoutStoreJsonContext.Default.LayoutStoreData);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record Entry(string FullPath, StoredLayout Layout);
}

// The on-disk shape: { "layouts": [ { "path": ..., "delimiter": ",", ... } ] }. Entries are nullable so that a null entry can be read and dropped.
internal sealed class LayoutStoreData
{
    public List<LayoutEntryData?>? Layouts { get; set; }
}

// One file's layout. The delimiter is a JSON string of one char; the widths are keyed by column index as strings.
internal sealed class LayoutEntryData
{
    public string? Path { get; set; }

    public string? Delimiter { get; set; }

    public int SkipLines { get; set; }

    public bool HasHeader { get; set; }

    public int FrozenColumns { get; set; }

    public Dictionary<string, int>? ColumnWidths { get; set; }
}
