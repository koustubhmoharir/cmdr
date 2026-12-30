using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Processes.Core;
using Shared.Core;
using Shared.Tui.Files;

namespace Termex;

/// <summary>
/// termex's settings: <c>settings.json</c> beside the recent-files store, with the formats the browser's columns show. The file is
/// <c>{ "browser": { "size": "automatic", "modified": "yyyy-MM-dd HH:mm", "mode": "text" } }</c>, and the columns of the processes tab that the user turned
/// on or off, as <c>{ "processes": { "columns": { "read": true } } }</c>. A missing member is the default, and an Automatic
/// date is stored by leaving the member out. Reading never fails: a missing, unreadable or malformed file, a member of the wrong type and a value
/// that is not known give the default for that member.
/// </summary>
/// <remarks>
/// A save reads the file again and changes only the members whose format differs from what was loaded or last saved, so a change another instance
/// made to another member is kept. Members and objects that are not known are kept too. A file that is not a JSON object is never overwritten.
/// </remarks>
internal sealed class TermexSettings
{
    private const string BrowserMember = "browser";
    private const string SizeMember = "size";
    private const string ModifiedMember = "modified";
    private const string ModeMember = "mode";
    private const string ProcessesMember = "processes";
    private const string ColumnsMember = "columns";
    private const string FileName = "settings.json";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly string? _path;
    private FileListFormats _saved;
    private readonly Dictionary<ProcessSort, bool> _columns = [];

    private TermexSettings(string? path, FileListFormats formats)
    {
        _path = path;
        _saved = formats;
    }

    /// <summary>The formats the settings give, as they were loaded or last saved.</summary>
    public FileListFormats Formats => _saved;

    /// <summary>
    /// The settings file beside the recent-files store (its folder), or null when there is no store. Without a store the choices last only for the
    /// process.
    /// </summary>
    /// <param name="store">The recent-files store, or null.</param>
    public static string? PathFor(RecentFiles? store)
    {
        string? folder = store is null ? null : Path.GetDirectoryName(store.StorePath);
        return string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, FileName);
    }

    /// <summary>Reads the settings. A null or missing file gives the defaults. Never throws.</summary>
    /// <param name="path">The settings file, or null.</param>
    public static TermexSettings Load(string? path)
    {
        if (path is null || !File.Exists(path))
        {
            return new TermexSettings(path, FileListFormats.Default);
        }

        var settings = new TermexSettings(path, ReadFormats(path));
        settings.ReadColumns(path);
        return settings;
    }

    /// <summary>
    /// Saves the formats: only the members that differ from <see cref="Formats"/> are written, into the file as it is now. With no file the formats
    /// are only kept by this instance, and nothing fails.
    /// </summary>
    /// <returns>True when saved. False, without throwing, when the file could not be written, or when it is not a settings object.</returns>
    public bool Save(FileListFormats formats)
    {
        ArgumentNullException.ThrowIfNull(formats);
        if (_path is null)
        {
            _saved = formats;
            return true;
        }

        try
        {
            JsonNode? root = File.Exists(_path) ? JsonNode.Parse(File.ReadAllText(_path)) : new JsonObject();
            if (root is not JsonObject document)
            {
                return false;
            }

            var edits = new List<(string Member, string? Value)>();
            if (formats.Size != _saved.Size) edits.Add((SizeMember, SizeText(formats.Size)));
            if (formats.Modified != _saved.Modified) edits.Add((ModifiedMember, formats.Modified));
            if (formats.Mode != _saved.Mode) edits.Add((ModeMember, ModeText(formats.Mode)));
            if (edits.Count > 0)
            {
                if (document[BrowserMember] is not null and not JsonObject)
                {
                    return false;
                }

                if (document[BrowserMember] is not JsonObject browser)
                {
                    browser = new JsonObject();
                    document[BrowserMember] = browser;
                }

                foreach ((string member, string? value) in edits)
                {
                    if (value is null) browser.Remove(member);
                    else browser[member] = JsonValue.Create(value);
                }

                AtomicFile.Write(_path, Encoding.UTF8.GetBytes(document.ToJsonString(Indented)));
            }

            _saved = formats;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>The columns of the processes tab that the user turned on or off, with whether each is on.</summary>
    public IReadOnlyDictionary<ProcessSort, bool> ProcessColumns => _columns;

    /// <summary>
    /// Turns a column on or off, and writes that one member into the file as it is now. The choice is kept by this instance also when it
    /// cannot be written.
    /// </summary>
    /// <returns>As <see cref="Save"/>.</returns>
    public bool SaveProcessColumn(ProcessSort column, bool on)
    {
        _columns[column] = on;
        if (_path is null) return true;

        try
        {
            JsonNode? root = File.Exists(_path) ? JsonNode.Parse(File.ReadAllText(_path)) : new JsonObject();
            if (root is not JsonObject document || document[ProcessesMember] is not null and not JsonObject) return false;
            if (document[ProcessesMember] is not JsonObject processes) document[ProcessesMember] = processes = new JsonObject();
            if (processes[ColumnsMember] is not null and not JsonObject) return false;
            if (processes[ColumnsMember] is not JsonObject columns) processes[ColumnsMember] = columns = new JsonObject();
            columns[ColumnText(column)] = JsonValue.Create(on);
            AtomicFile.Write(_path, Encoding.UTF8.GetBytes(document.ToJsonString(Indented)));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    // Members that are not known, and values that are not true or false, are left alone.
    private void ReadColumns(string path)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject document
                || document[ProcessesMember] is not JsonObject processes || processes[ColumnsMember] is not JsonObject columns)
            {
                return;
            }

            foreach (ProcessSort column in Enum.GetValues<ProcessSort>())
            {
                if (column != ProcessSort.Name && columns[ColumnText(column)] is { } node
                    && node.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
                {
                    _columns[column] = node.GetValue<bool>();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            // As for the formats: the defaults.
        }
    }

    // The names of the columns in the file, after their headings.
    private static string ColumnText(ProcessSort column) => column == ProcessSort.Memory ? "private" : column.ToString().ToLowerInvariant();

    // The formats of a settings file. Anything that cannot be read is the default of its member.
    private static FileListFormats ReadFormats(string path)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path)) is JsonObject { } document && document[BrowserMember] is JsonObject browser)
            {
                return new FileListFormats(
                    Size: SizeOf(TextOf(browser, SizeMember)),
                    Modified: ModifiedOf(TextOf(browser, ModifiedMember)),
                    Mode: ModeOf(TextOf(browser, ModeMember)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            // A file that cannot be read or parsed gives the defaults, as a missing one does.
        }

        return FileListFormats.Default;
    }

    // The text of a member, or null when it is missing or not a string.
    private static string? TextOf(JsonObject browser, string member) =>
        browser[member] is { } node && node.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : null;

    private static SizeFormat SizeOf(string? text) => text?.ToLowerInvariant() switch
    {
        "b" => SizeFormat.Bytes,
        "kb" => SizeFormat.Kilobytes,
        "mb" => SizeFormat.Megabytes,
        "gb" => SizeFormat.Gigabytes,
        _ => SizeFormat.Automatic,
    };

    private static ModeFormat ModeOf(string? text) =>
        string.Equals(text, "numeric", StringComparison.OrdinalIgnoreCase) ? ModeFormat.Numeric : ModeFormat.Text;

    // A date format that is not usable is the default, as the Modified column would show it (see ModifiedText.Problem).
    private static string? ModifiedOf(string? text) =>
        text is not null && ModifiedText.Problem(text, CultureInfo.CurrentCulture) is null ? text : null;

    private static string SizeText(SizeFormat format) => format switch
    {
        SizeFormat.Bytes => "b",
        SizeFormat.Kilobytes => "kb",
        SizeFormat.Megabytes => "mb",
        SizeFormat.Gigabytes => "gb",
        _ => "automatic",
    };

    private static string ModeText(ModeFormat format) => format == ModeFormat.Numeric ? "numeric" : "text";
}
