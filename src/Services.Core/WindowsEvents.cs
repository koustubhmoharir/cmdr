using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using System.Xml.Linq;

namespace Services.Core;

/// <summary>Reads verified Service Control Manager records from the local System log.</summary>
public sealed class WindowsEvents : IServiceEvents
{
    private readonly string _unit;
    private readonly IWindowsEventReader _reader;
    private const int PageSize = 500;

    public WindowsEvents(string unit) : this(unit, new NativeWindowsEventReader()) { }
    internal WindowsEvents(string unit, IWindowsEventReader reader)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unit);
        _unit = unit;
        _reader = reader;
    }

    public async Task<ServiceResult> FollowAsync(ChannelWriter<string> output, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(output);
        try
        {
            return await Task.Run(async () =>
            {
                WindowsEventRecord? watermark = _reader.Read(null, null, true, null, ct).FirstOrDefault();
                long last = watermark?.Id ?? 0;
                var initial = Matches(null, last, true, ct).Take(PageSize).Reverse().ToArray();
                foreach (var record in initial) await output.WriteAsync(Format(record), ct).ConfigureAwait(false);
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                    if (watermark is not null)
                    {
                        var check = _reader.Read(last - 1, last, false, null, ct).FirstOrDefault();
                        if (check is null || check.Xml != watermark.Xml)
                            return new ServiceResult(Outcome.Error, "System event log was cleared or records expired; reopen the log to continue.");
                    }
                    var newest = _reader.Read(null, null, true, null, ct).FirstOrDefault();
                    if (newest is null || newest.Id <= last) continue;
                    foreach (var record in Matches(last, newest.Id, false, ct))
                        await output.WriteAsync(Format(record), ct).ConfigureAwait(false);
                    watermark = newest;
                    last = newest.Id;
                }
            }, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (UnauthorizedAccessException ex) { return new(Outcome.Denied, ex.Message); }
        catch (EventLogException ex) when (OperatingSystem.IsWindows()) { return new(Outcome.Error, ex.Message); }
    }

    public Task<IReadOnlyList<string>> OlderAsync(string cursor, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cursor);
        string[] parts = cursor.Split(':');
        if (parts.Length != 3 || parts[0] != "System" || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long id) || id <= 0 || parts[2].Length != 32 || parts[2].Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException("Invalid or expired Windows event cursor.", nameof(cursor));
        return Task.Run<IReadOnlyList<string>>(() =>
        {
            var anchor = _reader.Read(id - 1, id, false, null, ct).FirstOrDefault();
            if (anchor is null || !string.Equals(Fingerprint(anchor.Xml), parts[2], StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("System event log was cleared or the cursor expired; reopen the log.");
            return Matches(null, id - 1, true, ct).Take(PageSize).Reverse().Select(Format).ToArray();
        }, ct);
    }

    private IEnumerable<WindowsEventRecord> Matches(long? after, long? through, bool reverse, CancellationToken ct) =>
        _reader.Read(after, through, reverse, _unit, ct);

    private string Format(WindowsEventRecord record)
    {
        var fields = WindowsEventFields.Parse(record.Xml);
        var timestamp = fields.Time is { } time ? ((time.ToUniversalTime().Ticks - DateTimeOffset.UnixEpoch.Ticks) / 10).ToString(CultureInfo.InvariantCulture) : null;
        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["__CURSOR"] = "System:" + record.Id.ToString(CultureInfo.InvariantCulture) + ":" + Fingerprint(record.Xml),
            ["__REALTIME_TIMESTAMP"] = timestamp,
            ["PRIORITY"] = fields.Level switch { 1 => "2", 2 => "3", 3 => "4", 4 => "6", 5 => "7", _ => null },
            ["MESSAGE"] = record.Message ?? $"Service Control Manager event {fields.EventId} (message unavailable)",
            ["CHANNEL"] = "System", ["PROVIDER"] = "Service Control Manager", ["EVENT_ID"] = fields.EventId,
            ["RECORD_ID"] = record.Id, ["SERVICE"] = _unit, ["EVENT_XML"] = record.Xml
        });
    }

    private static string Fingerprint(string xml) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(xml)).AsSpan(0, 16));
}

internal sealed record WindowsEventRecord(long Id, string Xml, string? Message);
internal interface IWindowsEventReader
{
    IEnumerable<WindowsEventRecord> Read(long? after, long? through, bool reverse, string? unit, CancellationToken ct);
}

internal static class WindowsEventFields
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/win/2004/08/events/event";
    internal sealed record Fields(int EventId, int Level, DateTimeOffset? Time);
    internal static Fields Parse(string xml)
    {
        var system = XDocument.Parse(xml).Root?.Element(Ns + "System");
        int.TryParse((string?)system?.Element(Ns + "EventID"), out int id);
        int.TryParse((string?)system?.Element(Ns + "Level"), out int level);
        DateTimeOffset? time = DateTimeOffset.TryParse((string?)system?.Element(Ns + "TimeCreated")?.Attribute("SystemTime"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;
        return new(id, level, time);
    }
    internal static bool Matches(string xml, string unit)
    {
        var root = XDocument.Parse(xml).Root;
        var system = root?.Element(Ns + "System");
        if ((string?)system?.Element(Ns + "Channel") != "System" || (string?)system?.Element(Ns + "Provider")?.Attribute("Name") != "Service Control Manager") return false;
        int.TryParse((string?)system?.Element(Ns + "EventID"), out int id);
        var data = root?.Element(Ns + "EventData");
        string? identity = null;
        // 7011 reports the timeout in param1 and the service key in param2.
        // 7040 puts the display name in param1 and the service key in param4.
        if (id is 7011 or 7040)
        {
            string field = id == 7011 ? "param2" : "param4";
            identity = data?.Elements(Ns + "Data").FirstOrDefault(x => (string?)x.Attribute("Name") == field)?.Value;
        }
        if (id is 7031 or 7023)
        {
            string? binary = (string?)data?.Element(Ns + "Binary");
            try { if (binary is not null) identity = Encoding.Unicode.GetString(Convert.FromHexString(binary)).TrimEnd('\0'); }
            catch (FormatException) { }
        }
        return string.Equals(identity, unit, StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed class NativeWindowsEventReader : IWindowsEventReader
{
    public IEnumerable<WindowsEventRecord> Read(long? after, long? through, bool reverse, string? unit, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows Event Log is only available on Windows.");
        return ReadWindows(after, through, reverse, unit, ct);
    }

    [SupportedOSPlatform("windows")]
    private static IEnumerable<WindowsEventRecord> ReadWindows(long? after, long? through, bool reverse, string? unit, CancellationToken ct)
    {
        var predicates = new List<string>();
        if (after.HasValue) predicates.Add($"EventRecordID > {after.Value.ToString(CultureInfo.InvariantCulture)}");
        if (through.HasValue) predicates.Add($"EventRecordID <= {through.Value.ToString(CultureInfo.InvariantCulture)}");
        if (unit is not null)
            predicates.Add("Provider[@Name='Service Control Manager'] and (EventID=7011 or EventID=7023 or EventID=7031 or EventID=7040)");
        string query = predicates.Count == 0 ? "*" : "*[System[" + string.Join(" and ", predicates) + "]]";
        using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, query) { ReverseDirection = reverse });
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            using EventRecord? record = reader.ReadEvent();
            if (record is null) yield break;
            if (record.RecordId is not long id) continue;
            string xml = record.ToXml();
            if (unit is not null && !WindowsEventFields.Matches(xml, unit)) continue;
            string? message = null;
            if (unit is not null) { try { message = record.FormatDescription(); } catch (EventLogException) { } }
            yield return new WindowsEventRecord(id, xml, message);
        }
    }
}
