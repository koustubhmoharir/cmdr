using System.Text;
using Cfgedit.Core.Model;
using Shared.Core;

namespace Cfgedit.Core.Schema;

/// <summary>The schema the user picked for one file. <see cref="Schema"/> null is the pick "None".</summary>
/// <param name="DocumentPath">The file, as the settings wrote it: an absolute path.</param>
/// <param name="Schema">The schema's path or URI, or null for "None".</param>
public sealed record SchemaPick(string DocumentPath, string? Schema);

/// <summary>Whether cfgedit may fetch schemas from a host: <c>"allow"</c> or <c>"deny"</c> in the settings file.</summary>
public enum RemoteHostDecision
{
    /// <summary>Schemas from the host are fetched when a schema needs them.</summary>
    Allow,

    /// <summary>Schemas from the host are never fetched.</summary>
    Deny,
}

/// <summary>
/// cfgedit's settings: <c>&lt;LocalApplicationData&gt;/cfgedit/settings.json</c>, beside <c>recent.json</c>. Reading never fails. A missing file
/// gives the defaults. An unreadable or invalid one gives the defaults and a <see cref="Problem"/> that the user is told about once. The file is
/// read with cfgedit's own JSONC parser, so comments are allowed. Unknown members are ignored, so that a newer file still reads.
/// <para>
/// The writes (<see cref="SetPick"/>, <see cref="RemovePick"/>, <see cref="AddRecentSchema"/>) edit the file's own text as a JSONC document, so its
/// comments and layout survive. Each reads the file again at the time of the write, so a change another instance made is kept. A file that does
/// not parse, or does not have the settings' shape, is never overwritten: the write fails with a message. A write never throws.
/// </para>
/// </summary>
public sealed class CfgeditSettings
{
    /// <summary>The settings schema's <c>$id</c>: the URI a new settings file names, and the one cfgedit embeds.</summary>
    public const string SchemaId = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cfgedit-settings.schema.json";

    /// <summary>The most recently used schemas that are kept, and the most the file may hold.</summary>
    public const int MaxRecentSchemas = 10;

    private const string RecentMember = "recentSchemas";
    private const string RemoteHostsMember = "remoteHosts";
    private const string NewFileText = "{\n  \"$schema\": \"" + SchemaId + "\"\n}\n";

    private static readonly IConfigFormat Jsonc = Formats.FromName("jsonc")
        ?? throw new InvalidOperationException("The JSONC format is not registered.");

    // The root object of a JSON document: the document node holds the root value as its item 0 (NodePath.Empty is the document node itself).
    private static readonly NodePath RootPath = NodePath.Empty.Append(new ItemStep(0));

    private static readonly IReadOnlyDictionary<string, RemoteHostDecision> NoRemoteHosts =
        new Dictionary<string, RemoteHostDecision>(StringComparer.OrdinalIgnoreCase);

    private CfgeditSettings(string? filePath, IReadOnlyList<SchemaPick> picks, IReadOnlyList<string> catalogs, IReadOnlyList<string> recentSchemas, string? problem)
        : this(filePath, picks, catalogs, recentSchemas, NoRemoteHosts, problem)
    {
    }

    private CfgeditSettings(
        string? filePath,
        IReadOnlyList<SchemaPick> picks,
        IReadOnlyList<string> catalogs,
        IReadOnlyList<string> recentSchemas,
        IReadOnlyDictionary<string, RemoteHostDecision> remoteHosts,
        string? problem)
    {
        FilePath = filePath;
        Picks = picks;
        Catalogs = catalogs;
        RecentSchemas = recentSchemas;
        RemoteHosts = remoteHosts;
        Problem = problem;
    }

    /// <summary>The file the settings were read from, or null when there is no settings location.</summary>
    public string? FilePath { get; }

    /// <summary>The picks, in file order.</summary>
    public IReadOnlyList<SchemaPick> Picks { get; }

    /// <summary>The catalogs, in file order: each a path or a URI, as written.</summary>
    public IReadOnlyList<string> Catalogs { get; }

    /// <summary>The schemas recently picked, most recent first, each as the reference text that was picked. At most <see cref="MaxRecentSchemas"/>.</summary>
    public IReadOnlyList<string> RecentSchemas { get; }

    /// <summary>
    /// The decision for each remote host, from the <c>remoteHosts</c> object: the host name (compared without case) to <c>"allow"</c> or <c>"deny"</c>.
    /// A host with no entry is not decided: cfgedit asks before it fetches from that host.
    /// </summary>
    public IReadOnlyDictionary<string, RemoteHostDecision> RemoteHosts { get; }

    /// <summary>
    /// Why the file was not used (it is unreadable, is not JSON or does not have the settings' shape), as a message that starts with the file's
    /// path and position. Null when the file was read, or is missing.
    /// </summary>
    public string? Problem { get; }

    /// <summary>The settings with nothing set. <paramref name="filePath"/> is where they would be read from, or null.</summary>
    public static CfgeditSettings Defaults(string? filePath = null) => new(filePath, [], [], [], null);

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
            return new CfgeditSettings(path, [], [], [], "settings " + Location(path, ex.Line, ex.Column) + ex.Message);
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

    /// <summary>
    /// Sets the schema picked for a file in the settings file: the entry for that file is replaced, or added at the end of <c>schemas</c>.
    /// <paramref name="schema"/> null picks "None". Only the in-memory copy changes; see <see cref="WithPick"/> for that.
    /// </summary>
    /// <param name="documentPath">The file. It is stored as its full path.</param>
    /// <param name="schema">The schema's path or URI, or null for "None".</param>
    /// <returns>Null when the file was written, or the message of why it was not (nothing was changed then).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="documentPath"/> is null.</exception>
    public string? SetPick(string documentPath, string? schema) => SetPick(documentPath, schema, beforeReadBack: null);

    /// <summary>
    /// <see cref="SetPick(string, string?)"/>, with a hook that runs after the file is written and before it is read back. A test uses it to change
    /// the file, so that the read-back check is shown to fail.
    /// </summary>
    internal string? SetPick(string documentPath, string? schema, Action<string>? beforeReadBack)
    {
        ArgumentNullException.ThrowIfNull(documentPath);
        if (schema is { Length: 0 })
        {
            return "the schema is empty";
        }

        if (FullPath(documentPath) is not { } file)
        {
            return $"'{documentPath}' is not a valid path";
        }

        return Update((existing, document) => PlanSetPick(document, file, schema), beforeReadBack);
    }

    /// <summary>
    /// Removes the pick of a file from the settings file (the file then follows its own reference, or the catalogs). Nothing is written when the file
    /// has no pick.
    /// </summary>
    /// <param name="documentPath">The file.</param>
    /// <returns>Null when the settings are as wanted, or the message of why they could not be written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="documentPath"/> is null.</exception>
    public string? RemovePick(string documentPath)
    {
        ArgumentNullException.ThrowIfNull(documentPath);
        if (FullPath(documentPath) is not { } file)
        {
            return $"'{documentPath}' is not a valid path";
        }

        return Update((existing, document) => PlanRemovePick(document, file), beforeReadBack: null);
    }

    /// <summary>
    /// Sets the decision for a remote host in the settings file: <c>"allow"</c> or <c>"deny"</c>, or null to remove the host's entry. The host is matched by
    /// its name without case, and an existing entry keeps its spelling. <c>remoteHosts</c> is created when the file has none. The file's text is kept
    /// (see <see cref="SetPick(string, string?)"/>).
    /// </summary>
    /// <param name="host">The host name, as in the schema's address (such as <c>www.schemastore.org</c>).</param>
    /// <param name="decision">The decision, or null to remove the entry.</param>
    /// <returns>Null when the settings are as wanted, or the message of why they could not be written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public string? SetRemoteHost(string host, RemoteHostDecision? decision)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.Length == 0)
        {
            return "the host is empty";
        }

        return Update((existing, document) => PlanSetRemoteHost(document, host, decision), beforeReadBack: null);
    }

    /// <summary>
    /// Records a schema as the most recently used: it moves to the front of <c>recentSchemas</c> (or is added there), and the list is cut to
    /// <see cref="MaxRecentSchemas"/>. Two schemas are the same when their texts are equal.
    /// </summary>
    /// <param name="schema">The schema's reference text, as picked. A file path is stored as its full path by the caller.</param>
    /// <returns>Null when the settings are as wanted, or the message of why they could not be written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="schema"/> is null.</exception>
    public string? AddRecentSchema(string schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        if (schema.Length == 0)
        {
            return "the schema is empty";
        }

        return Update((existing, document) => PlanRecent(document, schema), beforeReadBack: null);
    }

    /// <summary>
    /// A copy of these settings with the pick of a file set in memory, as <see cref="SetPick(string, string?)"/> would set it in the file. Nothing is
    /// written. The window uses it when the settings file cannot be written, so the choice still applies to the session.
    /// </summary>
    /// <param name="documentPath">The file.</param>
    /// <param name="schema">The schema, or null for "None".</param>
    public CfgeditSettings WithPick(string documentPath, string? schema)
    {
        ArgumentNullException.ThrowIfNull(documentPath);
        var picks = new List<SchemaPick>(Picks);
        var pick = new SchemaPick(FullPath(documentPath) ?? documentPath, schema);
        int first = picks.FindIndex(item => SameFile(item.DocumentPath, documentPath));
        if (first < 0)
        {
            picks.Add(pick);
        }
        else
        {
            picks[first] = pick;
            for (int index = picks.Count - 1; index > first; index--)
            {
                if (SameFile(picks[index].DocumentPath, documentPath))
                {
                    picks.RemoveAt(index);
                }
            }
        }

        return new CfgeditSettings(FilePath, picks, Catalogs, RecentSchemas, RemoteHosts, Problem);
    }

    /// <summary>A copy of these settings with the pick of a file removed in memory. Nothing is written.</summary>
    /// <param name="documentPath">The file.</param>
    public CfgeditSettings WithoutPick(string documentPath)
    {
        ArgumentNullException.ThrowIfNull(documentPath);
        return new CfgeditSettings(FilePath, Picks.Where(item => !SameFile(item.DocumentPath, documentPath)).ToList(), Catalogs, RecentSchemas, RemoteHosts, Problem);
    }

    /// <summary>A copy of these settings with a schema recorded as the most recent, in memory. Nothing is written.</summary>
    /// <param name="schema">The schema's reference text.</param>
    public CfgeditSettings WithRecentSchema(string schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        return new CfgeditSettings(FilePath, Picks, Catalogs, FrontOf(RecentSchemas, schema), RemoteHosts, Problem);
    }

    // The list with the schema first, the other entries equal to it removed, and the rest in order, cut to the maximum. The file's
    // recentSchemas gets the same list (see PlanRecent).
    private static IReadOnlyList<string> FrontOf(IEnumerable<string> items, string schema) =>
        new[] { schema }.Concat(items.Where(item => item != schema)).Take(MaxRecentSchemas).ToList();

    // Reads the file, or throws a CfgeditException with the position of the offending member or item.
    private static CfgeditSettings Read(string path)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new CfgeditSettings(path, [], [], [], $"settings {path}: cannot read the file: {ex.Message}");
        }

        return FromDocument(ConfigDocument.Load(bytes, path, Jsonc), path);
    }

    // The settings of a parsed settings file. Throws a CfgeditException with the position of the offending member or item when the file does not
    // have the settings' shape. Writes use it too, so a file that does not have the shape is never overwritten.
    private static CfgeditSettings FromDocument(ConfigDocument document, string path)
    {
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

        var recent = new List<string>();
        if (Member(root, RecentMember) is { } recentArray)
        {
            if (recentArray.Value.Kind != InstanceKind.Array)
            {
                throw At(document, recentArray.KeyStart, "recentSchemas must be an array");
            }

            if (recentArray.Value.Items.Count > MaxRecentSchemas)
            {
                throw At(document, recentArray.KeyStart, $"recentSchemas has more than {MaxRecentSchemas} items");
            }

            for (int index = 0; index < recentArray.Value.Items.Count; index++)
            {
                Instance item = recentArray.Value.Items[index];
                if (item.Kind != InstanceKind.String || item.String is not { Length: > 0 } text)
                {
                    throw At(document, item.Start, $"recentSchemas[{index}] must be a non-empty string");
                }

                recent.Add(text);
            }
        }

        var remoteHosts = new Dictionary<string, RemoteHostDecision>(StringComparer.OrdinalIgnoreCase);
        if (Member(root, RemoteHostsMember) is { } hosts)
        {
            if (hosts.Value.Kind != InstanceKind.Object)
            {
                throw At(document, hosts.KeyStart, "remoteHosts must be an object");
            }

            foreach (InstanceMember host in hosts.Value.Members)
            {
                if (host.Key.Length == 0)
                {
                    throw At(document, host.KeyStart, "remoteHosts has a host with an empty name");
                }

                remoteHosts[host.Key] = DecisionOf(document, host);
            }
        }

        return new CfgeditSettings(path, picks, catalogs, recent, remoteHosts, null);
    }

    // The decision of a remoteHosts member: "allow" or "deny". Anything else is a problem at the value.
    private static RemoteHostDecision DecisionOf(ConfigDocument document, InstanceMember host)
    {
        if (host.Value.Kind == InstanceKind.String && host.Value.String == "allow")
        {
            return RemoteHostDecision.Allow;
        }

        if (host.Value.Kind == InstanceKind.String && host.Value.String == "deny")
        {
            return RemoteHostDecision.Deny;
        }

        throw At(document, host.Value.Start, $"remoteHosts.{host.Key} must be \"allow\" or \"deny\"");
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

    // ----- Writes -----

    // Reads the file as it is now, lets the plan say what to change, and saves the result through AtomicFile. The saved bytes are read back and
    // must equal what was written. A missing file is created only when there is something to write into it. Every expected failure is returned as
    // a message; nothing is thrown.
    private string? Update(Func<CfgeditSettings, ConfigDocument, EditOp?> plan, Action<string>? beforeReadBack)
    {
        if (FilePath is not { } path)
        {
            return "there is no settings location, so the settings cannot be saved";
        }

        try
        {
            byte[]? current = File.Exists(path) ? File.ReadAllBytes(path) : null;
            ConfigDocument document = ConfigDocument.Load(current ?? Encoding.UTF8.GetBytes(NewFileText), path, Jsonc);
            CfgeditSettings existing = FromDocument(document, path);
            EditOp? op = plan(existing, document);
            if (op is null)
            {
                return null;
            }

            document = document.Apply(op).Document;
            byte[] bytes = document.Source.Encode();
            if (current is not null && bytes.AsSpan().SequenceEqual(current))
            {
                return null;
            }

            AtomicFile.WriteExact(path, bytes);
            beforeReadBack?.Invoke(path);
            return File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)
                ? null
                : "settings not saved: the saved settings file does not match what was written";
        }
        catch (CfgeditException ex)
        {
            return "settings not saved: " + Location(path, ex.Line, ex.Column) + ex.Message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return $"settings not saved: {path}: {ex.Message}";
        }
    }

    private static EditOp? PlanSetPick(ConfigDocument document, string file, string? schema)
    {
        Instance root = RootOf(document);
        InstanceMember? list = Member(root, "schemas");
        List<int> matches = Matches(list, file);
        var ops = new List<EditOp>();
        if (matches.Count > 0)
        {
            InstanceMember entrySchema = Member(list!.Value.Items[matches[0]], "schema")
                ?? throw Internal("a pick has no schema");
            ops.Add(new ChangeJsonType(NodeOf(entrySchema), schema is null ? JsonValueKind.Null : JsonValueKind.String, schema));
            for (int index = matches.Count - 1; index >= 1; index--)
            {
                ops.Add(new DeleteNode(NodeOf(list!).Append(new ItemStep(matches[index]))));
            }
        }
        else
        {
            NodePath entry = AppendEntry(document, list, ops);
            ops.Add(new InsertNode(entry, 0, new NewJsonValue("file", JsonValueKind.String, file)));
            ops.Add(new InsertNode(entry, 1, new NewJsonValue("schema", schema is null ? JsonValueKind.Null : JsonValueKind.String, schema)));
        }

        return Combine(ops);
    }

    private static EditOp? PlanRemovePick(ConfigDocument document, string file)
    {
        InstanceMember? list = Member(RootOf(document), "schemas");
        var ops = new List<EditOp>();
        foreach (int index in Matches(list, file).OrderByDescending(item => item))
        {
            ops.Add(new DeleteNode(NodeOf(list!).Append(new ItemStep(index))));
        }

        return Combine(ops);
    }

    private static EditOp? PlanRecent(ConfigDocument document, string schema)
    {
        Instance root = RootOf(document);
        InstanceMember? list = Member(root, RecentMember);
        var ops = new List<EditOp>();
        if (list is null)
        {
            NodePath array = RootPath.Append(new MemberStep(RecentMember, 0));
            ops.Add(new InsertNode(RootPath, ChildCount(document, RootPath), new NewJsonValue(RecentMember, JsonValueKind.Array, null)));
            ops.Add(new InsertNode(array, 0, new NewJsonValue(null, JsonValueKind.String, schema)));
            return Combine(ops);
        }

        NodePath arrayPath = NodeOf(list);
        List<string> items = list.Value.Items.Select(item => item.String ?? string.Empty).ToList();
        List<int> duplicates = [.. Enumerable.Range(0, items.Count).Where(index => items[index] == schema)];
        int count = items.Count;
        if (!(duplicates.Count == 1 && duplicates[0] == 0))
        {
            foreach (int index in duplicates.OrderByDescending(item => item))
            {
                ops.Add(new DeleteNode(arrayPath.Append(new ItemStep(index))));
            }

            ops.Add(new InsertNode(arrayPath, 0, new NewJsonValue(null, JsonValueKind.String, schema)));
            count = items.Count - duplicates.Count + 1;
        }

        for (int index = count - 1; index >= MaxRecentSchemas; index--)
        {
            ops.Add(new DeleteNode(arrayPath.Append(new ItemStep(index))));
        }

        return Combine(ops);
    }

    // The edit for a host's decision: the entry's value is changed (a later duplicate is removed), or the entry is added at the end of remoteHosts
    // (the object is created when there is none). A removal deletes every entry of the host. Null when nothing needs to change.
    private static EditOp? PlanSetRemoteHost(ConfigDocument document, string host, RemoteHostDecision? decision)
    {
        Instance root = RootOf(document);
        InstanceMember? hosts = Member(root, RemoteHostsMember);
        var ops = new List<EditOp>();
        if (hosts is null)
        {
            if (decision is null)
            {
                return null;
            }

            NodePath objectPath = RootPath.Append(new MemberStep(RemoteHostsMember, 0));
            ops.Add(new InsertNode(RootPath, ChildCount(document, RootPath), new NewJsonValue(RemoteHostsMember, JsonValueKind.Object, null)));
            ops.Add(new InsertNode(objectPath, 0, new NewJsonValue(host, JsonValueKind.String, TextOf(decision.Value))));
            return Combine(ops);
        }

        List<InstanceMember> matches = hosts.Value.Members
            .Where(member => string.Equals(member.Key, host, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (decision is null)
        {
            foreach (InstanceMember match in Enumerable.Reverse(matches))
            {
                ops.Add(new DeleteNode(NodeOf(match)));
            }

            return Combine(ops);
        }

        if (matches.Count == 0)
        {
            NodePath members = NodeOf(hosts);
            ops.Add(new InsertNode(members, ChildCount(document, members), new NewJsonValue(host, JsonValueKind.String, TextOf(decision.Value))));
            return Combine(ops);
        }

        ops.Add(new ChangeJsonType(NodeOf(matches[0]), JsonValueKind.String, TextOf(decision.Value)));
        for (int index = matches.Count - 1; index >= 1; index--)
        {
            ops.Add(new DeleteNode(NodeOf(matches[index])));
        }

        return Combine(ops);
    }

    private static string TextOf(RemoteHostDecision decision) => decision == RemoteHostDecision.Allow ? "allow" : "deny";

    // Adds an empty entry at the end of schemas (creating the array when there is none), and returns the entry's path.
    private static NodePath AppendEntry(ConfigDocument document, InstanceMember? list, List<EditOp> ops)
    {
        if (list is null)
        {
            NodePath array = RootPath.Append(new MemberStep("schemas", 0));
            ops.Add(new InsertNode(RootPath, ChildCount(document, RootPath), new NewJsonValue("schemas", JsonValueKind.Array, null)));
            ops.Add(new InsertNode(array, 0, new NewJsonValue(null, JsonValueKind.Object, null)));
            return array.Append(new ItemStep(0));
        }

        NodePath arrayPath = NodeOf(list);
        int items = list.Value.Items.Count;
        ops.Add(new InsertNode(arrayPath, ChildCount(document, arrayPath), new NewJsonValue(null, JsonValueKind.Object, null)));
        return arrayPath.Append(new ItemStep(items));
    }

    // The indexes of the picks in a schemas array that name the file (compared as PickFor compares them).
    private static List<int> Matches(InstanceMember? list, string file)
    {
        var matches = new List<int>();
        if (list is null)
        {
            return matches;
        }

        for (int index = 0; index < list.Value.Items.Count; index++)
        {
            InstanceMember? named = Member(list.Value.Items[index], "file");
            if (named?.Value.String is { } text && SameFile(text, file))
            {
                matches.Add(index);
            }
        }

        return matches;
    }

    private static EditOp? Combine(List<EditOp> ops) => ops.Count switch
    {
        0 => null,
        1 => ops[0],
        _ => new CompositeEdit(ops),
    };

    private static Instance RootOf(ConfigDocument document) =>
        InstanceView.FromDocument(document) ?? throw Internal("the settings have no root");

    private static NodePath NodeOf(InstanceMember member) => member.Node ?? throw Internal($"{member.Key} has no place in the file");


    private static int ChildCount(ConfigDocument document, NodePath path) =>
        document.Resolve(path)?.Children.Count ?? throw Internal("a node is missing");

    private static CfgeditException Internal(string detail) => new($"internal settings error: {detail} (please report this)");

    // ----- Shared helpers -----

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

    // Whether a stored file path names the same file as another path, compared as PickFor compares them.
    private static bool SameFile(string stored, string documentPath) =>
        FullPath(stored) is { } picked && FullPath(documentPath) is { } full && PathComparison.Comparer.Equals(picked, full);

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
