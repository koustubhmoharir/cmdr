using System.Globalization;
using System.Text;
using System.Text.Json;
using Logvu.Core.Parsing;
using Logvu.Core.Reading;
using Logvu.Core.Timeline;
using Shared.Core;

namespace Logvu.Core.Store;

/// <summary>A bounded, in-memory journal timeline. Appends are serialized with reads.</summary>
public sealed class JournalSource : ITimelineSource
{
    private sealed record Entry(EventRow Row, LogEvent Event, string Text, string? Cursor);
    private readonly HashSet<string> _cursors = new(StringComparer.Ordinal);
    private readonly LinkedList<Entry> _entries = new();
    private readonly object _gate = new();
    private readonly int _capacity;
    private readonly string _label;
    private readonly CatalogSnapshot _snapshot;
    private long _next;
    private long _previous;

    public JournalSource(string label, int capacity = 10000)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _label = label;
        _capacity = capacity;
        _snapshot = new CatalogSnapshot(0, [new MemberInfo(0, label, label, "journal", RawLinesScheme.Instance, MemberState.UnknownTime, true, 0, null, true, null)]);
    }

    /// <summary>The oldest retained key and cursor, if any.</summary>
    public (RowKey Key, string? Cursor)? Oldest
    {
        get
        {
            lock (_gate)
            {
                Entry? first = _entries.First?.Value;
                return first is null ? null : (first.Row.Key, first.Cursor);
            }
        }
    }

    public IReadOnlyList<EventRow> AppendBatch(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var added = new List<EventRow>();
        lock (_gate)
        {
            foreach (string line in lines)
            {
                Entry? entry = Build(line, _next);
                if (entry is null) continue;
                _next++;
                _entries.AddLast(entry);
                added.Add(entry.Row);
                if (_entries.Count > _capacity)
                {
                    Entry removed = _entries.First!.Value;
                    _entries.RemoveFirst();
                    if (!string.IsNullOrEmpty(removed.Cursor)) _cursors.Remove(removed.Cursor);
                }
            }
        }
        return added;
    }

    /// <summary>Prepends older entries, oldest first, up to the remaining capacity.</summary>
    public IReadOnlyList<EventRow> PrependBatch(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var added = new List<EventRow>();
        lock (_gate)
        {
            for (int i = lines.Count - 1; i >= 0 && _entries.Count < _capacity; i--)
            {
                Entry? entry = Build(lines[i], _previous - 1);
                if (entry is null) continue;
                _previous--;
                _entries.AddFirst(entry);
                added.Add(entry.Row);
            }
        }
        added.Reverse();
        return added;
    }

    private Entry? Build(string line, long id)
    {
        ArgumentNullException.ThrowIfNull(line);
        string text = Clean(line.Length > RowBuilder.TextCap ? line[..RowBuilder.TextCap] : line, false);
        LogEvent ev = Parse(text);
        string? cursor = ev.Json is { } json && json.TryGetProperty("__CURSOR", out JsonElement cursorValue) && cursorValue.ValueKind == JsonValueKind.String
            ? cursorValue.GetString() : null;
        if (!string.IsNullOrEmpty(cursor) && !_cursors.Add(cursor)) return null;
        string preview = Clean(ev.Message.Split('\n')[0], true);
        if (preview.Length > RowBuilder.PreviewCap) preview = preview[..RowBuilder.PreviewCap];
        var extent = new EventExtent(id, id + 1, id + 1, false, false);
        var row = new EventRow(new RowKey(0, id), extent, ev.Time, ev.TimeText, ev.Level, ev.LevelText, preview, ev.IsRaw, false, false);
        return new Entry(row, ev, text, cursor);
    }

    private static LogEvent Parse(string text)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(text);
            JsonElement obj = doc.RootElement;
            if (obj.ValueKind != JsonValueKind.Object) return LogEvent.Raw(text, "Expected a journal object");
            string? Get(string name) => obj.TryGetProperty(name, out JsonElement value) ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString() : null;
            string? stamp = Get("__REALTIME_TIMESTAMP");
            DateTimeOffset? time = null;
            if (long.TryParse(stamp, NumberStyles.Integer, CultureInfo.InvariantCulture, out long us))
            {
                try { time = DateTimeOffset.UnixEpoch.AddTicks(checked(us * 10)); } catch (Exception ex) when (ex is OverflowException or ArgumentOutOfRangeException) { }
            }
            string? priority = Get("PRIORITY");
            LogLevel level = priority switch { "0" or "1" or "2" => LogLevel.Fatal, "3" => LogLevel.Error, "4" => LogLevel.Warn, "5" or "6" => LogLevel.Info, "7" => LogLevel.Debug, _ => LogLevel.Unknown };
            string message = Get("MESSAGE") ?? "";
            if (obj.TryGetProperty("MESSAGE", out JsonElement messageValue) && messageValue.ValueKind == JsonValueKind.Array)
            {
                try
                {
                    message = Encoding.UTF8.GetString(messageValue.EnumerateArray().Select(item => item.GetByte()).ToArray());
                }
                catch (Exception ex) when (ex is FormatException or InvalidOperationException)
                {
                    // A non-byte array is still available in the structured detail.
                }
            }
            message = Clean(message, false);
            return new LogEvent { Time = time, TimeText = time?.ToString("O", CultureInfo.InvariantCulture), Level = level, LevelText = priority, Message = message, Json = SafeJson(obj), Fields = obj.EnumerateObject().Select(p => new LogField(p.Name, Clean(p.Value.ToString(), false))).ToArray() };
        }
        catch (JsonException ex) { return LogEvent.Raw(text, ex.Message); }
    }

    // Journal fields may contain terminal controls even when their JSON encoding is valid.
    private static JsonElement SafeJson(JsonElement element)
    {
        using var bytes = new MemoryStream();
        using (var writer = new Utf8JsonWriter(bytes)) WriteSafe(writer, element);
        using JsonDocument document = JsonDocument.Parse(bytes.ToArray());
        return document.RootElement.Clone();
    }

    private static void WriteSafe(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    writer.WritePropertyName(Clean(property.Name, true));
                    WriteSafe(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement item in element.EnumerateArray()) WriteSafe(writer, item);
                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(Clean(element.GetString()!, false));
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static string Clean(string value, bool singleLine)
    {
        var b = new StringBuilder(value.Length);
        foreach (char c in value) b.Append(char.IsControl(c) && (singleLine || c != '\n') ? ' ' : c);
        return b.ToString();
    }

    private Entry[] Snapshot() { lock (_gate) return _entries.ToArray(); }
    private IRowFilter? Bind(IRowFilter? filter) => filter is IBindableRowFilter bound ? bound.Bind(_snapshot) : filter;
    private static bool Match(Entry e, IRowFilter? f) => f is null || f.Matches(e.Row, e.Event, e.Text);
    public Task<EventDetail> ReadDetailAsync(RowKey key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Entry? e = Snapshot().FirstOrDefault(e => e.Row.Key == key);
        return Task.FromResult<EventDetail>(e is null ? new EventDetail.Unavailable(key, "Journal entry expired") : new EventDetail.Loaded(e.Row, e.Event, e.Text, false, _label, key.Offset, e.Text.Length));
    }
    private Task<RowPage> Page(IEnumerable<Entry> entries, int count, IRowFilter? filter, CancellationToken ct, bool reverse)
    {
        filter = Bind(filter);
        var rows = new List<EventRow>();
        foreach (Entry e in entries)
        {
            ct.ThrowIfCancellationRequested();
            if (Match(e, filter)) rows.Add(e.Row);
            if (rows.Count == count || filter?.Abandoned == true) break;
        }
        if (reverse) rows.Reverse();
        return Task.FromResult(new RowPage(rows, rows.Count < count, [], filter?.Abandoned == true));
    }
    public Task<RowPage> ReadNewestAsync(int count, IRowFilter? filter, IProgress<long>? progress, CancellationToken ct) => Page(Snapshot().Reverse(), count, filter, ct, true);
    public Task<RowPage> ReadOlderAsync(RowKey anchor, int count, IRowFilter? filter, IProgress<long>? progress, CancellationToken ct) => Page(Snapshot().Reverse().Where(e => e.Row.Key.Offset < anchor.Offset), count, filter, ct, true);
    public Task<RowPage> ReadNewerAsync(RowKey anchor, int count, IRowFilter? filter, IProgress<long>? progress, CancellationToken ct, bool inclusive = false) => Page(Snapshot().Where(e => inclusive ? e.Row.Key.Offset >= anchor.Offset : e.Row.Key.Offset > anchor.Offset), count, filter, ct, false);
    public Task<SearchResult> FindAsync(RowKey from, SearchDirection direction, SearchPattern pattern, IRowFilter? filter, IProgress<long>? progress, CancellationToken ct)
    {
        filter = Bind(filter);
        IEnumerable<Entry> entries = Snapshot();
        if (direction == SearchDirection.Older) entries = entries.Reverse();
        foreach (Entry e in entries)
        {
            ct.ThrowIfCancellationRequested();
            if (direction == SearchDirection.Older ? e.Row.Key.Offset >= from.Offset : e.Row.Key.Offset <= from.Offset) continue;
            if (Match(e, filter) && EventSearch.Matches(pattern, e.Event, e.Text)) return Task.FromResult(SearchResult.Found(e.Row));
            if (pattern.TimedOut || filter?.Abandoned == true) return Task.FromResult(SearchResult.TimedOut);
        }
        return Task.FromResult(SearchResult.Boundary);
    }
}
