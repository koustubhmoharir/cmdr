using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Processes.Core;
using Shared.Core;

namespace Smgr;

/// <summary>
/// smgr's settings: <c>settings.json</c>, with the columns of the processes tab that the user turned on or off, as
/// <c>{ "processes": { "columns": { "read": true } } }</c>, and the configs of the cleanup tab, as
/// <c>{ "cleanup": { "configs": ["/a/cleanup.json"], "last": "/a/cleanup.json" } }</c>. A missing member is the default. Reading never fails: a
/// missing, unreadable or malformed file, a member of the wrong type and a value that is not known give the default for that member.
/// </summary>
/// <remarks>
/// A save reads the file again and changes only its own member, so a change another instance made to another member is kept.
/// Members and objects that are not known are kept too. A file that is not a JSON object is never overwritten.
/// </remarks>
internal sealed class SmgrSettings
{
    private const string ProcessesMember = "processes";
    private const string ColumnsMember = "columns";
    private const string CleanupMember = "cleanup";
    private const string ConfigsMember = "configs";
    private const string LastMember = "last";
    private const string FileName = "settings.json";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly string? _path;
    private readonly Dictionary<ProcessSort, bool> _columns = [];
    private readonly List<string> _configs = [];

    private SmgrSettings(string? path) => _path = path;

    /// <summary>The settings file, in the folder of the application's data, or null when there is no such folder.</summary>
    public static string? DefaultPath() =>
        RecentFiles.DefaultStorePathFor("smgr") is { } store && Path.GetDirectoryName(store) is { } folder ? Path.Combine(folder, FileName) : null;

    /// <summary>Reads the settings. A null or missing file gives the defaults. Never throws.</summary>
    /// <param name="path">The settings file, or null.</param>
    public static SmgrSettings Load(string? path)
    {
        var settings = new SmgrSettings(path);
        if (path is not null && File.Exists(path)) settings.Read(path);
        return settings;
    }

    /// <summary>The columns of the processes tab that the user turned on or off, with whether each is on.</summary>
    public IReadOnlyDictionary<ProcessSort, bool> ProcessColumns => _columns;

    /// <summary>The configs of the cleanup tab, as full paths in the order added, without the default config.</summary>
    public IReadOnlyList<string> CleanupConfigs => _configs;

    /// <summary>The config the cleanup tab loaded last, or null for the default config.</summary>
    public string? LastCleanupConfig { get; private set; }

    /// <summary>
    /// Turns a column on or off, and writes that one member into the file as it is now. The choice is kept by this instance also when it
    /// cannot be written.
    /// </summary>
    /// <returns>True when saved, or when there is no file. False, without throwing, when the file could not be written, or when it is not a settings object.</returns>
    public bool SaveProcessColumn(ProcessSort column, bool on)
    {
        _columns[column] = on;
        return Save(ProcessesMember, processes =>
        {
            if (processes[ColumnsMember] is not null and not JsonObject) return null;
            if (processes[ColumnsMember] is not JsonObject columns) processes[ColumnsMember] = columns = new JsonObject();
            columns[ColumnText(column)] = JsonValue.Create(on);
            return true;
        });
    }

    /// <summary>
    /// Makes a config the last one loaded, and adds it to the list unless it is there. Null stands for the default config, which is not listed.
    /// The choice is kept by this instance also when it cannot be written.
    /// </summary>
    /// <param name="config">The full path of the config, or null.</param>
    /// <returns>As <see cref="SaveProcessColumn"/>.</returns>
    public bool SaveCleanupChoice(string? config)
    {
        LastCleanupConfig = config;
        if (config is not null && !_configs.Contains(config, PathComparison.Comparer)) _configs.Add(config);
        return Save(CleanupMember, cleanup =>
        {
            if (config is null) return cleanup.Remove(LastMember);
            if (cleanup[ConfigsMember] is not null and not JsonArray) return null;
            if (cleanup[ConfigsMember] is not JsonArray configs) cleanup[ConfigsMember] = configs = new JsonArray();
            if (!configs.Any(node => Same(node, config))) configs.Add((JsonNode?)JsonValue.Create(config));
            cleanup[LastMember] = JsonValue.Create(config);
            return true;
        });
    }

    /// <summary>Takes a config out of the list, and forgets that it was the last one when it was.</summary>
    /// <param name="config">The full path of the config.</param>
    /// <returns>As <see cref="SaveProcessColumn"/>.</returns>
    public bool RemoveCleanupConfig(string config)
    {
        _configs.RemoveAll(listed => PathComparison.Comparer.Equals(listed, config));
        if (PathComparison.Comparer.Equals(LastCleanupConfig, config)) LastCleanupConfig = null;
        return Save(CleanupMember, cleanup =>
        {
            if (cleanup[ConfigsMember] is not null and not JsonArray) return null;
            bool changed = Same(cleanup[LastMember], config) && cleanup.Remove(LastMember);
            if (cleanup[ConfigsMember] is not JsonArray configs) return changed;
            for (int index = configs.Count - 1; index >= 0; index--)
            {
                if (!Same(configs[index], config)) continue;
                configs.RemoveAt(index);
                changed = true;
            }

            return changed;
        });
    }

    // Reads the file again, lets the change edit one object at its top, and writes it. The change answers false when there is nothing to write,
    // and null when the file cannot take it.
    private bool Save(string member, Func<JsonObject, bool?> change)
    {
        if (_path is null) return true;

        try
        {
            JsonNode? root = File.Exists(_path) ? JsonNode.Parse(File.ReadAllText(_path)) : new JsonObject();
            if (root is not JsonObject document || document[member] is not null and not JsonObject) return false;
            if (document[member] is not JsonObject section) document[member] = section = new JsonObject();
            if (change(section) is not { } changed) return false;
            if (changed) AtomicFile.Write(_path, Encoding.UTF8.GetBytes(document.ToJsonString(Indented)));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private void Read(string path)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject document) return;
            ReadColumns(document);
            ReadCleanup(document);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            // A file that cannot be read or parsed gives the defaults, as a missing one does.
        }
    }

    // Members that are not known, and values that are not true or false, are left alone.
    private void ReadColumns(JsonObject document)
    {
        if (document[ProcessesMember] is not JsonObject processes || processes[ColumnsMember] is not JsonObject columns) return;
        foreach (ProcessSort column in Enum.GetValues<ProcessSort>())
        {
            if (column != ProcessSort.Name && columns[ColumnText(column)] is { } node
                && node.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
            {
                _columns[column] = node.GetValue<bool>();
            }
        }
    }

    // An entry that is not a full path is left out.
    private void ReadCleanup(JsonObject document)
    {
        if (document[CleanupMember] is not JsonObject cleanup) return;
        LastCleanupConfig = FullPathOf(cleanup[LastMember]);
        if (cleanup[ConfigsMember] is not JsonArray configs) return;
        foreach (JsonNode? node in configs)
        {
            if (FullPathOf(node) is { } config && !_configs.Contains(config, PathComparison.Comparer)) _configs.Add(config);
        }
    }

    private static string? FullPathOf(JsonNode? node)
    {
        if (node is not JsonValue value || !value.TryGetValue(out string? text) || !Path.IsPathFullyQualified(text)) return null;
        try
        {
            return Path.GetFullPath(text);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool Same(JsonNode? node, string config) => PathComparison.Comparer.Equals(FullPathOf(node), config);

    // The names of the columns in the file, after their headings.
    private static string ColumnText(ProcessSort column) => column == ProcessSort.Memory ? "private" : column.ToString().ToLowerInvariant();
}
