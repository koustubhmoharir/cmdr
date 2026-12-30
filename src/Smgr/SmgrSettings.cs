using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Processes.Core;
using Shared.Core;

namespace Smgr;

/// <summary>
/// smgr's settings: <c>settings.json</c>, with the columns of the processes tab that the user turned on or off, as
/// <c>{ "processes": { "columns": { "read": true } } }</c>. A missing member is the default. Reading never fails: a missing, unreadable or
/// malformed file, a member of the wrong type and a value that is not known give the default for that member.
/// </summary>
/// <remarks>
/// A save reads the file again and changes only the member of the column, so a change another instance made to another member is kept.
/// Members and objects that are not known are kept too. A file that is not a JSON object is never overwritten.
/// </remarks>
internal sealed class SmgrSettings
{
    private const string ProcessesMember = "processes";
    private const string ColumnsMember = "columns";
    private const string FileName = "settings.json";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly string? _path;
    private readonly Dictionary<ProcessSort, bool> _columns = [];

    private SmgrSettings(string? path) => _path = path;

    /// <summary>The settings file, in the folder of the application's data, or null when there is no such folder.</summary>
    public static string? DefaultPath() =>
        RecentFiles.DefaultStorePathFor("smgr") is { } store && Path.GetDirectoryName(store) is { } folder ? Path.Combine(folder, FileName) : null;

    /// <summary>Reads the settings. A null or missing file gives the defaults. Never throws.</summary>
    /// <param name="path">The settings file, or null.</param>
    public static SmgrSettings Load(string? path)
    {
        var settings = new SmgrSettings(path);
        if (path is not null && File.Exists(path)) settings.ReadColumns(path);
        return settings;
    }

    /// <summary>The columns of the processes tab that the user turned on or off, with whether each is on.</summary>
    public IReadOnlyDictionary<ProcessSort, bool> ProcessColumns => _columns;

    /// <summary>
    /// Turns a column on or off, and writes that one member into the file as it is now. The choice is kept by this instance also when it
    /// cannot be written.
    /// </summary>
    /// <returns>True when saved, or when there is no file. False, without throwing, when the file could not be written, or when it is not a settings object.</returns>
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
            // A file that cannot be read or parsed gives the defaults, as a missing one does.
        }
    }

    // The names of the columns in the file, after their headings.
    private static string ColumnText(ProcessSort column) => column == ProcessSort.Memory ? "private" : column.ToString().ToLowerInvariant();
}
