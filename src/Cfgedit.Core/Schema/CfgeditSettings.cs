using Cfgedit.Core.Model;
using Shared.Core;

namespace Cfgedit.Core.Schema;

/// <summary>The schema the user picked for one file. <see cref="Schema"/> null is the pick "None".</summary>
/// <param name="DocumentPath">The file, as the settings wrote it: an absolute path.</param>
/// <param name="Schema">The schema's path or URI, or null for "None".</param>
public sealed record SchemaPick(string DocumentPath, string? Schema);

/// <summary>
/// cfgedit's settings: <c>&lt;LocalApplicationData&gt;/cfgedit/settings.json</c>, beside <c>recent.json</c>. Reading never fails. A missing file
/// gives the defaults. An unreadable or invalid one gives the defaults and a <see cref="Problem"/> that the user is told about once. The file is
/// read with cfgedit's own JSONC parser, so comments are allowed. Unknown members are ignored, so that a newer file still reads.
/// </summary>
public sealed class CfgeditSettings
{
    private static readonly IConfigFormat Jsonc = Formats.FromName("jsonc")
        ?? throw new InvalidOperationException("The JSONC format is not registered.");

    private CfgeditSettings(string? filePath, IReadOnlyList<SchemaPick> picks, IReadOnlyList<string> catalogs, string? problem)
    {
        FilePath = filePath;
        Picks = picks;
        Catalogs = catalogs;
        Problem = problem;
    }

    /// <summary>The file the settings were read from, or null when there is no settings location.</summary>
    public string? FilePath { get; }

    /// <summary>The picks, in file order.</summary>
    public IReadOnlyList<SchemaPick> Picks { get; }

    /// <summary>The catalogs, in file order: each a path or a URI, as written.</summary>
    public IReadOnlyList<string> Catalogs { get; }

    /// <summary>
    /// Why the file was not used (it is unreadable, is not JSON or does not have the settings' shape), as a message that starts with the file's
    /// path and position. Null when the file was read, or is missing.
    /// </summary>
    public string? Problem { get; }

    /// <summary>The settings with nothing set. <paramref name="filePath"/> is where they would be read from, or null.</summary>
    public static CfgeditSettings Defaults(string? filePath = null) => new(filePath, [], [], null);

    /// <summary>
    /// The settings file's path: <c>settings.json</c> in the folder of the recent-files store (see <see cref="RecentFiles.DefaultStorePathFor"/>).
    /// Null when there is no local application data folder.
    /// </summary>
    public static string? DefaultPath()
    {
        string? store = RecentFiles.DefaultStorePathFor("cfgedit");
        string? folder = store is null ? null : Path.GetDirectoryName(store);
        return string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, "settings.json");
    }

    /// <summary>The settings at <see cref="DefaultPath"/>, or the defaults when there is no such location.</summary>
    public static CfgeditSettings LoadDefault()
    {
        string? path = DefaultPath();
        return path is null ? Defaults() : Load(path);
    }

    /// <summary>
    /// Reads the settings file. Never throws: a missing file gives the defaults, and any other failure gives the defaults with
    /// <see cref="Problem"/> set.
    /// </summary>
    /// <param name="path">The settings file. It need not exist.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    public static CfgeditSettings Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!File.Exists(path))
        {
            return Defaults(path);
        }

        try
        {
            return Read(path);
        }
        catch (CfgeditException ex)
        {
            return new CfgeditSettings(path, [], [], "settings " + Location(path, ex.Line, ex.Column) + ex.Message);
        }
    }

    /// <summary>
    /// The pick for a file: the first pick whose file is the same full path as <paramref name="documentPath"/>, compared with
    /// <see cref="PathComparison"/>. Null when the file has no pick.
    /// </summary>
    /// <param name="documentPath">The file's path.</param>
    public SchemaPick? PickFor(string documentPath)
    {
        ArgumentNullException.ThrowIfNull(documentPath);
        string? full = FullPath(documentPath);
        if (full is null)
        {
            return null;
        }

        StringComparer comparer = PathComparison.Comparer;
        foreach (SchemaPick pick in Picks)
        {
            if (FullPath(pick.DocumentPath) is { } picked && comparer.Equals(picked, full))
            {
                return pick;
            }
        }

        return null;
    }

    // Reads the file, or throws a CfgeditException with the position of the offending member or item. A member's problem is at its key, which
    // is the span the instance view gives it; an array item's is at the item.
    private static CfgeditSettings Read(string path)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new CfgeditSettings(path, [], [], $"settings {path}: cannot read the file: {ex.Message}");
        }

        ConfigDocument document = ConfigDocument.Load(bytes, path, Jsonc);
        Instance root = InstanceView.FromDocument(document)
            ?? throw new CfgeditException("the settings must be a JSON object");
        if (root.Kind != InstanceKind.Object)
        {
            throw At(document, root.Start, "the settings must be a JSON object");
        }

        if (Member(root, "$schema") is { } declared && declared.Value.Kind != InstanceKind.String)
        {
            throw At(document, declared.KeyStart, "$schema must be a string");
        }

        var picks = new List<SchemaPick>();
        if (Member(root, "schemas") is { } schemas)
        {
            if (schemas.Value.Kind != InstanceKind.Array)
            {
                throw At(document, schemas.KeyStart, "schemas must be an array");
            }

            for (int index = 0; index < schemas.Value.Items.Count; index++)
            {
                picks.Add(ReadPick(document, schemas.Value.Items[index], index));
            }
        }

        var catalogs = new List<string>();
        if (Member(root, "catalogs") is { } catalogArray)
        {
            if (catalogArray.Value.Kind != InstanceKind.Array)
            {
                throw At(document, catalogArray.KeyStart, "catalogs must be an array");
            }

            for (int index = 0; index < catalogArray.Value.Items.Count; index++)
            {
                Instance catalog = catalogArray.Value.Items[index];
                if (catalog.Kind != InstanceKind.String || catalog.String is not { Length: > 0 } text)
                {
                    throw At(document, catalog.Start, $"catalogs[{index}] must be a non-empty string");
                }

                catalogs.Add(text);
            }
        }

        return new CfgeditSettings(path, picks, catalogs, null);
    }

    private static SchemaPick ReadPick(ConfigDocument document, Instance item, int index)
    {
        string label = $"schemas[{index}]";
        if (item.Kind != InstanceKind.Object)
        {
            throw At(document, item.Start, $"{label} must be an object");
        }

        if (Member(item, "file") is not { } file)
        {
            throw At(document, item.Start, $"{label} needs a file");
        }

        if (file.Value.Kind != InstanceKind.String || file.Value.String is not { Length: > 0 } filePath)
        {
            throw At(document, file.KeyStart, $"{label}.file must be a non-empty string");
        }

        if (!Path.IsPathFullyQualified(filePath))
        {
            throw At(document, file.KeyStart, $"{label}.file must be an absolute path");
        }

        if (Member(item, "schema") is not { } schema)
        {
            throw At(document, item.Start, $"{label} needs a schema (a path, or null)");
        }

        if (schema.Value.Kind == InstanceKind.Null)
        {
            return new SchemaPick(filePath, null);
        }

        if (schema.Value.Kind != InstanceKind.String || schema.Value.String is not { Length: > 0 } schemaText)
        {
            throw At(document, schema.KeyStart, $"{label}.schema must be a non-empty string or null");
        }

        return new SchemaPick(filePath, schemaText);
    }

    // The last member with the key, as validation reads a repeated key; null when there is none.
    private static InstanceMember? Member(Instance obj, string key)
    {
        InstanceMember? found = null;
        foreach (InstanceMember member in obj.Members)
        {
            if (member.Key == key)
            {
                found = member;
            }
        }

        return found;
    }

    private static CfgeditException At(ConfigDocument document, int offset, string message)
    {
        LinePosition position = document.Source.GetPosition(offset);
        return new CfgeditException(message) { Line = position.Line, Column = position.Column };
    }

    private static string Location(string path, int? line, int? column) =>
        line is int known ? $"{path}:{known}:{column ?? 1}: " : $"{path}: ";

    private static string? FullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}
