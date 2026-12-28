using System.Globalization;
using System.Text;
using Cfgedit.Core;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Shared.Core;

namespace Dbx.Core.Config;

/// <summary>
/// Changes the connections and saved queries of the configuration file, through the same edit operations that cfgedit uses. Every
/// method reads the file as it is on disk at the time of the call, plans the change by name, applies it, checks that the result has no
/// error, saves it through <see cref="AtomicFile"/> and reads the saved bytes back. Bytes that the change does not touch are kept:
/// comments, layout and members that dbx does not know. A file that cannot be loaded after the change is never written.
/// </summary>
/// <remarks>
/// A missing file is created on the first save, with its folder. A file that has an error is refused until it is fixed.
/// Every expected failure is a <see cref="DbxException"/> (or <see cref="DbxConfigException"/>) that names the file; no message
/// contains connection string text.
/// </remarks>
public sealed class DbxConfigEditor
{
    /// <summary>The text of a new file: the schema reference and an empty <c>connections</c> object.</summary>
    private const string NewFileText = "{\n  \"$schema\": \"" + DbxConfig.SchemaUri + "\",\n  \"connections\": {}\n}\n";

    private static readonly NodePath RootPath = NodePath.Empty.Append(new ItemStep(0));
    private static readonly IConfigFormat Jsonc = Formats.FromName("jsonc")
        ?? throw new InvalidOperationException("The JSONC format is not registered.");
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // The formats of the parameter defaults, as the loader reads them: a date as yyyy-MM-dd, a datetime without its fraction.
    private const string DateFormat = "yyyy-MM-dd";
    private const string DateTimeFormat = "yyyy-MM-dd'T'HH:mm:ss";

    private readonly string _path;

    /// <summary>Makes the file's folder, owned by the user also when run with sudo. A test replaces it.</summary>
    internal Action<string> CreateFolder { get; set; } = UnixOwnership.CreateDirectory;

    /// <summary>
    /// Creates an editor for the configuration file at the path. The path is not read until an edit is made.
    /// </summary>
    /// <param name="path">The path of the file; a relative path is resolved against the current directory.</param>
    /// <exception cref="DbxConfigException">The path is invalid.</exception>
    public DbxConfigEditor(string path)
    {
        _path = DbxConfigFile.FullPath(path);
    }

    /// <summary>
    /// Creates the file with the text of a new file (the schema reference and an empty <c>connections</c> object) when it does not exist,
    /// creating its folder first. An existing file is not read or changed.
    /// </summary>
    /// <returns>True when the file was created; false when it already existed.</returns>
    /// <exception cref="DbxException">The path is a folder, or the file cannot be written or read back.</exception>
    public bool CreateIfMissing()
    {
        if (Directory.Exists(_path))
        {
            throw new DbxException($"Configuration file '{_path}': could not create the file: it is a folder");
        }

        if (File.Exists(_path))
        {
            return false;
        }

        Save(Encoding.UTF8.GetBytes(NewFileText));
        return true;
    }

    /// <summary>
    /// Adds a connection at the end of <c>connections</c>, which is created when the file has none.
    /// </summary>
    /// <param name="name">The connection's name, unique in the file. It must not be empty and must not contain control characters.</param>
    /// <param name="provider">The provider name as the file writes it, such as <c>Npgsql</c>.</param>
    /// <param name="connectionString">The connection string, with any secret placeholders as written.</param>
    /// <returns>The configuration as saved.</returns>
    /// <exception cref="DbxException">The name is invalid, the name exists, or the file cannot be read or saved.</exception>
    /// <exception cref="DbxConfigException">The change would leave the file with an error (for example an unknown provider), or the file has one already.</exception>
    public DbxConfig AddConnection(string name, string provider, string connectionString)
    {
        CheckName(name, "connection");
        CheckText(provider, "provider");
        CheckText(connectionString, "connection string");
        return Edit(document => PlanAddConnection(document, name, provider, connectionString));
    }

    /// <summary>
    /// Changes a connection's name, provider and connection string. The change is refused when the connection's provider or connection
    /// string in the file is not the expected one, because the file was changed since it was loaded. Only the members whose values change
    /// are written; <c>variables</c>, <c>queries</c> and everything else are untouched.
    /// </summary>
    /// <param name="name">The connection's current name.</param>
    /// <param name="expectedProvider">The provider the connection had when it was loaded.</param>
    /// <param name="expectedConnectionString">The connection string the connection had when it was loaded.</param>
    /// <param name="newName">The new name; the same as <paramref name="name"/> to keep it.</param>
    /// <param name="newProvider">The new provider.</param>
    /// <param name="newConnectionString">The new connection string.</param>
    /// <returns>The configuration as saved.</returns>
    /// <exception cref="DbxException">A name is invalid, the connection is gone or changed, the new name exists, or the file cannot be read or saved.</exception>
    /// <exception cref="DbxConfigException">The change would leave the file with an error.</exception>
    public DbxConfig UpdateConnection(
        string name,
        string expectedProvider,
        string expectedConnectionString,
        string newName,
        string newProvider,
        string newConnectionString)
    {
        CheckName(name, "connection");
        CheckText(expectedProvider, "provider");
        CheckText(expectedConnectionString, "connection string");
        CheckName(newName, "connection");
        CheckText(newProvider, "provider");
        CheckText(newConnectionString, "connection string");
        return Edit(document => PlanUpdateConnection(
            document, name, expectedProvider, expectedConnectionString, newName, newProvider, newConnectionString));
    }

    /// <summary>
    /// Removes a connection with its variables and queries.
    /// </summary>
    /// <param name="name">The connection's name.</param>
    /// <returns>The configuration as saved.</returns>
    /// <exception cref="DbxException">The name is invalid, the connection is missing, or the file cannot be read or saved.</exception>
    /// <exception cref="DbxConfigException">The file has an error.</exception>
    public DbxConfig RemoveConnection(string name)
    {
        CheckName(name, "connection");
        return Edit(document => DeleteMember(RequireConnection(document, name)));
    }

    /// <summary>
    /// Saves a query of a connection. With <paramref name="expectedSql"/> null the query is new and is added at the end of the
    /// connection's <c>queries</c>, which is created when missing. Otherwise the query must exist and its SQL must still be
    /// <paramref name="expectedSql"/>; only its <c>sql</c> value is replaced, and its parameters are untouched.
    /// </summary>
    /// <param name="connection">The connection's name.</param>
    /// <param name="query">The query's name.</param>
    /// <param name="sql">The SQL template text.</param>
    /// <param name="expectedSql">The SQL the query had when it was loaded, or null for a new query.</param>
    /// <param name="parameters">
    /// The declarations of a new query, written in the given order as its <c>parameters</c>; each writes only what differs from the defaults
    /// (text type, no default, not nullable). Null or empty writes no parameters. Must be null for an existing query.
    /// </param>
    /// <returns>The configuration as saved.</returns>
    /// <exception cref="ArgumentException">Parameters are given for an existing query, a parameter name repeats, or a default does not match the parameter's type.</exception>
    /// <exception cref="DbxException">A name is invalid, the connection is missing, a new query's name exists, the query is missing or changed, or the file cannot be read or saved.</exception>
    /// <exception cref="DbxConfigException">The change would leave the file with an error (for example a template error in the SQL, or a null default that is not nullable).</exception>
    public DbxConfig SaveQuery(string connection, string query, string sql, string? expectedSql, IReadOnlyList<ParameterSpec>? parameters = null)
    {
        CheckName(connection, "connection");
        CheckName(query, "query");
        CheckText(sql, "SQL");
        if (expectedSql is not null && parameters is not null)
        {
            throw new ArgumentException("parameters can be given only for a new query", nameof(parameters));
        }

        if (parameters is not null)
        {
            CheckParameters(parameters);
        }

        return Edit(document => PlanSaveQuery(document, connection, query, sql, expectedSql, parameters));
    }

    /// <summary>
    /// Renames a query of a connection.
    /// </summary>
    /// <param name="connection">The connection's name.</param>
    /// <param name="oldName">The query's current name.</param>
    /// <param name="newName">The new name, unique among the connection's queries.</param>
    /// <returns>The configuration as saved.</returns>
    /// <exception cref="DbxException">A name is invalid, the connection or query is missing, the new name exists, or the file cannot be read or saved.</exception>
    /// <exception cref="DbxConfigException">The file has an error.</exception>
    public DbxConfig RenameQuery(string connection, string oldName, string newName)
    {
        CheckName(connection, "connection");
        CheckName(oldName, "query");
        CheckName(newName, "query");
        return Edit(document => PlanRenameQuery(document, connection, oldName, newName));
    }

    /// <summary>
    /// Removes a query of a connection.
    /// </summary>
    /// <param name="connection">The connection's name.</param>
    /// <param name="name">The query's name.</param>
    /// <returns>The configuration as saved.</returns>
    /// <exception cref="DbxException">A name is invalid, the connection or query is missing, or the file cannot be read or saved.</exception>
    /// <exception cref="DbxConfigException">The file has an error.</exception>
    public DbxConfig RemoveQuery(string connection, string name)
    {
        CheckName(connection, "connection");
        CheckName(name, "query");
        return Edit(document => DeleteMember(RequireQuery(document, connection, name)));
    }

    // ----- Plans: each returns the edit for the document as it is now, or null when nothing needs to change -----

    private static EditOp? PlanAddConnection(ConfigDocument document, string name, string provider, string connectionString)
    {
        InstanceMember? connections = Member(RootOf(document), "connections");
        var ops = new List<EditOp>();
        NodePath connectionsPath;
        int index = 0;
        if (connections is null)
        {
            // The new object is empty, so the connection is its first child; its path exists only after the insert above.
            connectionsPath = RootPath.Append(new MemberStep("connections", 0));
            ops.Add(new InsertNode(RootPath, ChildCount(document, RootPath), new NewJsonValue("connections", JsonValueKind.Object, null)));
        }
        else
        {
            if (Member(connections.Value, name) is not null)
            {
                throw new DbxException($"connection '{name}' already exists");
            }

            connectionsPath = NodeOf(connections);
            index = ChildCount(document, connectionsPath);
        }

        ops.Add(new InsertNode(connectionsPath, index, new NewJsonValue(name, JsonValueKind.Object, null)));
        NodePath connectionPath = connectionsPath.Append(new MemberStep(name, 0));
        ops.Add(new InsertNode(connectionPath, 0, new NewJsonValue("provider", JsonValueKind.String, provider)));
        ops.Add(new InsertNode(connectionPath, 1, new NewJsonValue("connectionString", JsonValueKind.String, connectionString)));
        return Combine(ops);
    }

    private static EditOp? PlanUpdateConnection(
        ConfigDocument document,
        string name,
        string expectedProvider,
        string expectedConnectionString,
        string newName,
        string newProvider,
        string newConnectionString)
    {
        InstanceMember connection = RequireConnection(document, name);
        InstanceMember provider = Member(connection.Value, "provider") ?? throw Internal("a connection has no provider");
        InstanceMember connectionString = Member(connection.Value, "connectionString") ?? throw Internal("a connection has no connection string");
        if (provider.Value.String != expectedProvider || connectionString.Value.String != expectedConnectionString)
        {
            throw Changed("connection", name);
        }

        if (newName != name && FindConnection(document, newName) is not null)
        {
            throw new DbxException($"connection '{newName}' already exists");
        }

        var ops = new List<EditOp>();
        if (newProvider != provider.Value.String)
        {
            ops.Add(new ChangeJsonType(NodeOf(provider), JsonValueKind.String, newProvider));
        }

        if (newConnectionString != connectionString.Value.String)
        {
            ops.Add(new ChangeJsonType(NodeOf(connectionString), JsonValueKind.String, newConnectionString));
        }

        // The rename comes last: the paths above name the connection by its current key.
        if (newName != name)
        {
            ops.Add(new SetPart(NodeOf(connection), PartKind.Key, -1, newName));
        }

        return Combine(ops);
    }

    private static EditOp? PlanSaveQuery(
        ConfigDocument document,
        string connection,
        string query,
        string sql,
        string? expectedSql,
        IReadOnlyList<ParameterSpec>? parameters)
    {
        InstanceMember conn = RequireConnection(document, connection);
        InstanceMember? queries = Member(conn.Value, "queries");
        InstanceMember? existing = queries is null ? null : Member(queries.Value, query);
        var ops = new List<EditOp>();
        if (expectedSql is null)
        {
            if (existing is not null)
            {
                throw new DbxException($"query '{query}' already exists in connection '{connection}'");
            }

            NodePath queriesPath;
            int index = 0;
            if (queries is null)
            {
                // The new object is empty, so the query is its first child; its path exists only after the insert above.
                NodePath connectionPath = NodeOf(conn);
                ops.Add(new InsertNode(connectionPath, ChildCount(document, connectionPath), new NewJsonValue("queries", JsonValueKind.Object, null)));
                queriesPath = connectionPath.Append(new MemberStep("queries", 0));
            }
            else
            {
                queriesPath = NodeOf(queries);
                index = ChildCount(document, queriesPath);
            }

            ops.Add(new InsertNode(queriesPath, index, new NewJsonValue(query, JsonValueKind.Object, null)));
            NodePath queryPath = queriesPath.Append(new MemberStep(query, 0));
            ops.Add(new InsertNode(queryPath, 0, new NewJsonValue("sql", JsonValueKind.String, sql)));
            if (parameters is { Count: > 0 })
            {
                AddParameters(ops, queryPath, parameters);
            }

            return Combine(ops);
        }

        InstanceMember current = existing ?? throw Missing("query", query, connection);
        InstanceMember sqlMember = Member(current.Value, "sql") ?? throw Internal("a query has no sql");
        if (sqlMember.Value.String != expectedSql)
        {
            throw Changed("query", query, connection);
        }

        return sql == expectedSql ? null : new ChangeJsonType(NodeOf(sqlMember), JsonValueKind.String, sql);
    }

    private static EditOp? PlanRenameQuery(ConfigDocument document, string connection, string oldName, string newName)
    {
        InstanceMember query = RequireQuery(document, connection, oldName);
        if (newName == oldName)
        {
            return null;
        }

        InstanceMember conn = RequireConnection(document, connection);
        InstanceMember? queries = Member(conn.Value, "queries");
        if (queries is not null && Member(queries.Value, newName) is not null)
        {
            throw new DbxException($"query '{newName}' already exists in connection '{connection}'");
        }

        return new SetPart(NodeOf(query), PartKind.Key, -1, newName);
    }

    // The parameters of a new query: the query's sql is its first member, so parameters is the second. The new objects are empty, so each
    // child is the first of its path once the insert before it is applied.
    private static void AddParameters(List<EditOp> ops, NodePath queryPath, IReadOnlyList<ParameterSpec> parameters)
    {
        ops.Add(new InsertNode(queryPath, 1, new NewJsonValue("parameters", JsonValueKind.Object, null)));
        NodePath parametersPath = queryPath.Append(new MemberStep("parameters", 0));
        for (int index = 0; index < parameters.Count; index++)
        {
            ParameterSpec parameter = parameters[index];
            ops.Add(new InsertNode(parametersPath, index, new NewJsonValue(parameter.Name, JsonValueKind.Object, null)));
            NodePath declarationPath = parametersPath.Append(new MemberStep(parameter.Name, 0));
            List<NewJsonValue> members = DeclarationMembers(parameter);
            for (int member = 0; member < members.Count; member++)
            {
                ops.Add(new InsertNode(declarationPath, member, members[member]));
            }
        }
    }

    // The members of a declaration in the order the file writes them. Only what differs from the defaults is written: the type unless text,
    // the default when there is one, and nullable when true. A declaration with nothing to write is an empty object.
    private static List<NewJsonValue> DeclarationMembers(ParameterSpec parameter)
    {
        var members = new List<NewJsonValue>();
        if (parameter.Type != ParameterType.Text)
        {
            members.Add(new NewJsonValue("type", JsonValueKind.String, TypeName(parameter.Type)));
        }

        if (parameter.HasDefault)
        {
            members.Add(DefaultMember(parameter));
        }

        if (parameter.Nullable)
        {
            members.Add(new NewJsonValue("nullable", JsonValueKind.True, null));
        }

        return members;
    }

    // The default as its JSON value. The CLR type must be the one the parameter's type reads back as; a null default is written as null (the loader
    // refuses it unless the parameter is nullable).
    private static NewJsonValue DefaultMember(ParameterSpec parameter) =>
        (parameter.Type, parameter.Default) switch
        {
            (_, null) => new NewJsonValue("default", JsonValueKind.Null, null),
            (ParameterType.Text, string text) => new NewJsonValue("default", JsonValueKind.String, text),
            (ParameterType.Int, long whole) => new NewJsonValue("default", JsonValueKind.Number, whole.ToString(CultureInfo.InvariantCulture)),
            (ParameterType.Decimal, decimal number) => new NewJsonValue("default", JsonValueKind.Number, number.ToString(CultureInfo.InvariantCulture)),
            (ParameterType.Bool, bool flag) => new NewJsonValue("default", flag ? JsonValueKind.True : JsonValueKind.False, null),
            (ParameterType.Date, DateOnly date) => new NewJsonValue("default", JsonValueKind.String, date.ToString(DateFormat, CultureInfo.InvariantCulture)),
            (ParameterType.DateTime, DateTime moment) => new NewJsonValue("default", JsonValueKind.String, DateTimeText(moment)),
            _ => throw new ArgumentException($"the default of parameter '{parameter.Name}' is not a value of its {TypeName(parameter.Type)} type"),
        };

    // A datetime as the file writes it: yyyy-MM-ddTHH:mm:ss, and the fraction of a second (up to seven digits, trailing zeros trimmed) when it is not zero.
    private static string DateTimeText(DateTime moment)
    {
        string text = moment.ToString(DateTimeFormat, CultureInfo.InvariantCulture);
        long fraction = moment.Ticks % TimeSpan.TicksPerSecond;
        return fraction == 0 ? text : text + "." + fraction.ToString("D7", CultureInfo.InvariantCulture).TrimEnd('0');
    }

    private static string TypeName(ParameterType type) => type switch
    {
        ParameterType.Text => "text",
        ParameterType.Int => "int",
        ParameterType.Decimal => "decimal",
        ParameterType.Bool => "bool",
        ParameterType.Date => "date",
        ParameterType.DateTime => "datetime",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    // The declarations of a new query: each is present, has a valid name, and the names are unique.
    private static void CheckParameters(IReadOnlyList<ParameterSpec> parameters)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (ParameterSpec parameter in parameters)
        {
            ArgumentNullException.ThrowIfNull(parameter);
            CheckName(parameter.Name, "parameter");
            if (!names.Add(parameter.Name))
            {
                throw new ArgumentException($"the parameter '{parameter.Name}' is declared twice", nameof(parameters));
            }
        }
    }

    // ----- Lookups by name, on the document as it is now -----

    private static InstanceMember? FindConnection(ConfigDocument document, string name)
    {
        InstanceMember? connections = Member(RootOf(document), "connections");
        return connections is null ? null : Member(connections.Value, name);
    }

    private static InstanceMember RequireConnection(ConfigDocument document, string name) =>
        FindConnection(document, name) ?? throw Missing("connection", name);

    private static InstanceMember RequireQuery(ConfigDocument document, string connection, string name)
    {
        InstanceMember conn = RequireConnection(document, connection);
        InstanceMember? queries = Member(conn.Value, "queries");
        return (queries is null ? null : Member(queries.Value, name)) ?? throw Missing("query", name, connection);
    }

    private static EditOp DeleteMember(InstanceMember member) => new DeleteNode(NodeOf(member));

    private static EditOp? Combine(List<EditOp> ops) => ops.Count switch
    {
        0 => null,
        1 => ops[0],
        _ => new CompositeEdit(ops),
    };

    // ----- The edit cycle -----

    // Reads the file, plans, applies, checks, saves and reads back. Returns the configuration as it is on disk afterwards.
    private DbxConfig Edit(Func<ConfigDocument, EditOp?> plan)
    {
        byte[]? current = ReadCurrent();
        byte[] source = current ?? Encoding.UTF8.GetBytes(NewFileText);
        DbxConfigLoader.Analysis before = DbxConfigLoader.Analyze(_path, source);
        if (before.Config is null)
        {
            throw Refused(before.Problems, "has an error, so it cannot be changed; fix it first (F4 edits the file)");
        }

        try
        {
            ConfigDocument document = ConfigDocument.Load(source, _path, Jsonc);
            EditOp? op = plan(document);
            if (op is null)
            {
                return before.Config;
            }

            byte[] bytes = document.Apply(op).Document.Source.Encode();
            DbxConfigLoader.Analysis after = DbxConfigLoader.Analyze(_path, bytes);
            if (after.Config is null)
            {
                throw Refused(after.Problems, "would have an error after this change, so it was not saved");
            }

            if (current is not null && bytes.AsSpan().SequenceEqual(current))
            {
                return before.Config;
            }

            Save(bytes);
            return DbxConfigFile.Load(_path);
        }
        catch (CfgeditException ex)
        {
            throw new DbxException($"Configuration file '{_path}': {ex.Message}", ex);
        }
        catch (TextFileException ex)
        {
            throw new DbxException($"Configuration file '{_path}': {ex.Message}", ex);
        }
    }

    // The bytes of the file, or null when it is missing. A folder or an unreadable file is a DbxException.
    private byte[]? ReadCurrent()
    {
        if (Directory.Exists(_path))
        {
            throw new DbxException($"Configuration file '{_path}': could not read the file: it is a folder");
        }

        if (!File.Exists(_path))
        {
            return null;
        }

        try
        {
            return File.ReadAllBytes(_path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new DbxException($"Configuration file '{_path}': could not read the file: {ex.Message}", ex);
        }
    }

    // Writes the bytes, creating the folder first, and reads them back. Nothing is written by a refused change: Save runs only after the check.
    private void Save(byte[] bytes)
    {
        try
        {
            string? folder = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(folder))
            {
                CreateFolder(folder);
            }

            AtomicFile.WriteExact(_path, bytes);
            byte[] saved = File.ReadAllBytes(_path);
            if (!saved.AsSpan().SequenceEqual(bytes))
            {
                throw new DbxException(
                    $"Configuration file '{_path}': the configuration file was not saved: the saved file does not match what was written");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new DbxException($"Configuration file '{_path}': the configuration file was not saved: {ex.Message}", ex);
        }
    }

    // The refusal for a file with errors: the first error and how many more, as the loader words them, with the reason given.
    private DbxConfigException Refused(IReadOnlyList<ConfigCheckProblem> problems, string reason)
    {
        List<ConfigCheckProblem> errors = problems.Where(problem => problem.Severity == ConfigCheckSeverity.Error).ToList();
        ConfigCheckProblem first = errors[0];
        int more = errors.Count - 1;
        string suffix = more == 0 ? string.Empty : more == 1 ? " (and 1 more problem)" : $" (and {more} more problems)";
        string detail = first.Message + suffix;
        string message = $"Configuration file '{_path}' {reason}: {detail}";
        return new DbxConfigException(message, detail, first.Pointer, first.OnKey, errors);
    }

    // ----- Shared helpers -----

    private static void CheckName(string name, string what)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length == 0)
        {
            throw new DbxException($"the {what} name is empty");
        }

        if (name.Any(char.IsControl))
        {
            throw new DbxException($"the {what} name has a control character");
        }

        CheckText(name, what + " name");
    }

    private static void CheckText(string text, string what)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            _ = StrictUtf8.GetByteCount(text);
        }
        catch (EncoderFallbackException)
        {
            throw new DbxException($"the {what} is not valid text (it has an unpaired surrogate)");
        }
    }

    private static Instance RootOf(ConfigDocument document) =>
        InstanceView.FromDocument(document) ?? throw Internal("the configuration has no root object");

    // The last member with the key; the file has no duplicate keys by the time an edit is planned.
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

    private static NodePath NodeOf(InstanceMember member) => member.Node ?? throw Internal($"'{member.Key}' has no place in the file");

    private static int ChildCount(ConfigDocument document, NodePath path) =>
        document.Resolve(path)?.Children.Count ?? throw Internal("a node is missing");

    private static DbxException Missing(string what, string name) =>
        new($"{what} '{name}' no longer exists in the file");

    private static DbxException Missing(string what, string name, string connection) =>
        what == "connection" ? Missing(what, name) : new($"{what} '{name}' of connection '{connection}' no longer exists in the file");

    private static DbxException Changed(string what, string name) =>
        new($"{what} '{name}' was changed in the file since it was loaded; reload and try again");

    private static DbxException Changed(string what, string name, string connection) =>
        new($"{what} '{name}' of connection '{connection}' was changed in the file since it was loaded; reload and try again");

    private static DbxException Internal(string detail) => new($"internal configuration error: {detail} (please report this)");
}
