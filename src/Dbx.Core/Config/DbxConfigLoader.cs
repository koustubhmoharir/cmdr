using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Dbx.Core.Providers;
using Dbx.Core.Secrets;
using Dbx.Core.Templates;
using Shared.Core;

namespace Dbx.Core.Config;

/// <summary>
/// Reads and validates a dbx configuration file. The document is walked as a <see cref="JsonDocument"/>, not deserialized, so that
/// every value has its pointer, members keep their file order and a duplicate member name can be found. Every problem is collected
/// in the order the file gives it; the file loads only when there is no error. Nothing is run and nothing is contacted.
/// </summary>
internal static class DbxConfigLoader
{
    /// <summary>The nesting cap of the parser. Deeper input is a malformed document, never a stack overflow.</summary>
    private const int MaxDepth = 256;

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = MaxDepth,
    };

    /// <summary>The problems of a file and, when it has no error, the configuration it describes.</summary>
    /// <param name="Config">The configuration, or null when the file has an error.</param>
    /// <param name="Problems">Every error and warning, in the order the file gives them.</param>
    internal sealed record Analysis(DbxConfig? Config, IReadOnlyList<ConfigCheckProblem> Problems);

    /// <summary>Analyzes the file's bytes. A UTF-8 byte-order mark is skipped; any other byte-order mark or invalid UTF-8 is an error.</summary>
    /// <param name="fullPath">The full path of the file, named in the configuration.</param>
    /// <param name="bytes">The file's bytes.</param>
    internal static Analysis Analyze(string fullPath, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (HasOtherByteOrderMark(bytes) || !IsValidUtf8(bytes, out int skip))
        {
            return NotUtf8();
        }

        byte[] body = skip == 0 ? bytes : bytes[skip..];
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body, JsonOptions);
        }
        catch (JsonException ex)
        {
            return Malformed(body, ex);
        }

        using (document)
        {
            return new Walker(fullPath).Run(document.RootElement);
        }
    }

    /// <summary>Analyzes a text. The text is encoded as UTF-8; one that cannot be encoded (an unpaired surrogate) is not UTF-8 text.</summary>
    /// <param name="fullPath">The full path of the file, named in the configuration.</param>
    /// <param name="text">The file's text.</param>
    internal static Analysis AnalyzeText(string fullPath, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        byte[] bytes;
        try
        {
            bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            return NotUtf8();
        }

        return Analyze(fullPath, bytes);
    }

    private static Analysis NotUtf8() =>
        new(null, [new ConfigCheckProblem(ConfigCheckSeverity.Error, "must be UTF-8 encoded", null)]);

    /// <summary>True for a UTF-16 or UTF-32 byte-order mark, which dbx does not read.</summary>
    private static bool HasOtherByteOrderMark(byte[] bytes) =>
        bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE, 0x00, 0x00 })
        || bytes.AsSpan().StartsWith(new byte[] { 0x00, 0x00, 0xFE, 0xFF })
        || bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE })
        || bytes.AsSpan().StartsWith(new byte[] { 0xFE, 0xFF });

    /// <summary>True when the bytes are valid UTF-8 once a UTF-8 byte-order mark, if any, is skipped; <paramref name="skip"/> is its length.</summary>
    private static bool IsValidUtf8(byte[] bytes, out int skip)
    {
        skip = bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? 3 : 0;
        try
        {
            _ = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetCharCount(bytes, skip, bytes.Length - skip);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>The malformed-JSON problem: one problem with the line and column of the parser's position, and no pointer.</summary>
    private static Analysis Malformed(byte[] body, JsonException ex)
    {
        long line = ex.LineNumber ?? 0;
        long bytePosition = ex.BytePositionInLine ?? 0;
        int column = ColumnInUtf16Units(body, line, bytePosition) + 1;
        string detail = $"malformed JSON at line {line + 1}, column {column}: {ParserDetail(ex.Message)}";
        return new Analysis(null, [new ConfigCheckProblem(ConfigCheckSeverity.Error, detail, null)]);
    }

    /// <summary>The column of a position in a line, in UTF-16 units (as cfgedit counts them), from the position in bytes.</summary>
    private static int ColumnInUtf16Units(byte[] body, long line, long bytePosition)
    {
        int start = 0;
        for (long seen = 0; seen < line && start < body.Length; start++)
        {
            if (body[start] == (byte)'\n')
            {
                seen++;
            }
        }

        int end = (int)Math.Min(body.Length, start + bytePosition);
        return Encoding.UTF8.GetCharCount(body, start, end - start);
    }

    /// <summary>The parser's message without the trailing position fields, which dbx reports on its own.</summary>
    private static string ParserDetail(string message)
    {
        int end = message.Length;
        foreach (string marker in new[] { " LineNumber: ", " Path: " })
        {
            int index = message.IndexOf(marker, StringComparison.Ordinal);
            if (index >= 0 && index < end)
            {
                end = index;
            }
        }

        return message[..end];
    }

    /// <summary>Shows a name in a message with its control characters written as <c>\uXXXX</c>. Names are never shown raw.</summary>
    internal static string Show(string text)
    {
        if (!HasControl(text))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length + 8);
        foreach (char c in text)
        {
            if (char.IsControl(c))
            {
                builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private static bool HasControl(string text) => text.Any(char.IsControl);

    /// <summary>True for a name that is not empty and has no control characters.</summary>
    private static bool IsValidName(string name) => name.Length > 0 && !HasControl(name);

    private static string Found(JsonValueKind kind) => kind switch
    {
        JsonValueKind.Object => "an object",
        JsonValueKind.Array => "an array",
        JsonValueKind.String => "a string",
        JsonValueKind.Number => "a number",
        JsonValueKind.True or JsonValueKind.False => "a boolean",
        JsonValueKind.Null => "null",
        _ => "an unknown value",
    };

    /// <summary>Where a value is: the context (connection and query), the member path inside it, and its pointer.</summary>
    private readonly record struct Site(string Context, string Member, string Pointer)
    {
        public Site Child(string name) =>
            new(Context, Member.Length == 0 ? name : Member + "." + name, JsonPointers.Append(Pointer, name));
    }

    /// <summary>A member of an object, with the site of its value.</summary>
    private readonly record struct Field(string Name, JsonElement Value, Site Site);

    /// <summary>An entry of a map (a name → value object), with the pointer of its key.</summary>
    private readonly record struct MapEntry(string Name, JsonElement Value, string Pointer);

    /// <summary>A parameter that was read, with its site, for the warning about parameters the sql does not use.</summary>
    private readonly record struct ParameterEntry(ParameterSpec Spec, Site Site);

    private static readonly HashSet<string> RootMembers = new(StringComparer.Ordinal) { "$schema", "secrets", "connections" };
    private static readonly HashSet<string> SecretsMembers = new(StringComparer.Ordinal) { "aws" };
    private static readonly HashSet<string> AwsMembers = new(StringComparer.Ordinal) { "region" };
    private static readonly HashSet<string> ConnectionMembers = new(StringComparer.Ordinal) { "provider", "connectionString", "variables", "queries" };
    private static readonly HashSet<string> QueryMembers = new(StringComparer.Ordinal) { "sql", "parameters" };
    private static readonly HashSet<string> ParameterMembers = new(StringComparer.Ordinal) { "type", "default", "nullable" };

    /// <summary>The names of the parameter types, as the file writes them (case-sensitive).</summary>
    private static readonly Dictionary<string, ParameterType> ParameterTypes = new(StringComparer.Ordinal)
    {
        ["text"] = ParameterType.Text,
        ["int"] = ParameterType.Int,
        ["decimal"] = ParameterType.Decimal,
        ["bool"] = ParameterType.Bool,
        ["date"] = ParameterType.Date,
        ["datetime"] = ParameterType.DateTime,
    };

    /// <summary>The formats a datetime default accepts: the base form and an optional fraction of 1 to 7 digits.</summary>
    private static readonly string[] DateTimeFormats = Enumerable.Range(0, 8)
        .Select(digits => digits == 0 ? "yyyy-MM-dd'T'HH:mm:ss" : "yyyy-MM-dd'T'HH:mm:ss." + new string('f', digits))
        .ToArray();

    /// <summary>
    /// Walks one document. It collects the problems in file order. The region of <c>secrets.aws</c> is read before the walk, so that
    /// a connection string that names a secret can be checked wherever the secrets member stands in the file.
    /// </summary>
    private sealed class Walker(string configPath)
    {
        private readonly string _configPath = configPath;
        private readonly List<ConfigCheckProblem> _problems = [];
        private string? _awsRegion;

        /// <summary>Walks the document's root and returns its analysis.</summary>
        internal Analysis Run(JsonElement root)
        {
            var rootSite = new Site(string.Empty, string.Empty, string.Empty);
            if (root.ValueKind != JsonValueKind.Object)
            {
                Error(rootSite, $"expected an object, found {Found(root.ValueKind)}");
                return Finish(null);
            }

            _awsRegion = PreScanRegion(root);

            var connections = new List<ConnectionSpec>();
            foreach (Field field in Members(root, rootSite, RootMembers))
            {
                switch (field.Name)
                {
                    case "$schema":
                        _ = StringOrError(field.Value, field.Site);
                        break;
                    case "secrets":
                        ReadSecrets(field.Value, field.Site);
                        break;
                    case "connections":
                        connections = ReadConnections(field.Value, field.Site);
                        break;
                }
            }

            if (_problems.Any(problem => problem.Severity == ConfigCheckSeverity.Error))
            {
                return Finish(null);
            }

            var warnings = _problems.Where(problem => problem.Severity == ConfigCheckSeverity.Warning).ToList();
            var config = new DbxConfig(_configPath, _awsRegion, connections, warnings);
            return new Analysis(config, _problems);
        }

        private Analysis Finish(DbxConfig? config) => new(config, _problems);

        private void Error(Site site, string message, string? pointer = null, bool onKey = false) =>
            _problems.Add(new ConfigCheckProblem(ConfigCheckSeverity.Error, Compose(site, message), pointer ?? site.Pointer, onKey));

        private void Warn(Site site, string message, string? pointer = null) =>
            _problems.Add(new ConfigCheckProblem(ConfigCheckSeverity.Warning, Compose(site, message), pointer ?? site.Pointer));

        /// <summary>The detail: the context, the member path and the message, each present one joined by a colon.</summary>
        private static string Compose(Site site, string message) =>
            string.Join(": ", new[] { site.Context, site.Member, message }.Where(part => part.Length > 0));

        /// <summary>The members of an object in file order. A duplicate or unknown member is reported and not yielded.</summary>
        private IEnumerable<Field> Members(JsonElement obj, Site site, ISet<string> known)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in obj.EnumerateObject())
            {
                Site child = site.Child(property.Name);
                if (!seen.Add(property.Name))
                {
                    Error(site, $"duplicate member '{Show(property.Name)}'", child.Pointer, onKey: true);
                    continue;
                }

                if (!known.Contains(property.Name))
                {
                    Error(child, "unknown member", child.Pointer, onKey: true);
                    continue;
                }

                yield return new Field(property.Name, property.Value, child);
            }
        }

        /// <summary>The entries of a map in file order. An empty or control-character name is reported; the entry is still yielded.</summary>
        private IEnumerable<MapEntry> Entries(JsonElement obj, Site site, string kind)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in obj.EnumerateObject())
            {
                string pointer = JsonPointers.Append(site.Pointer, property.Name);
                if (!seen.Add(property.Name))
                {
                    Error(site, $"duplicate {kind} name '{Show(property.Name)}'", pointer, onKey: true);
                    continue;
                }

                if (property.Name.Length == 0)
                {
                    Error(site, $"{kind} name must not be empty", pointer, onKey: true);
                }
                else if (HasControl(property.Name))
                {
                    Error(site, $"{kind} name must not contain control characters", pointer, onKey: true);
                }

                yield return new MapEntry(property.Name, property.Value, pointer);
            }
        }

        /// <summary>The first member with the name, looked up without reporting anything. Used before the walk of an object.</summary>
        private static JsonElement? First(JsonElement obj, string name)
        {
            if (obj.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (JsonProperty property in obj.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.Ordinal))
                {
                    return property.Value;
                }
            }

            return null;
        }

        private static string? PreScanRegion(JsonElement root)
        {
            if (First(root, "secrets") is not { } secrets || First(secrets, "aws") is not { } aws)
            {
                return null;
            }

            return First(aws, "region") is { ValueKind: JsonValueKind.String } region
                && region.GetString() is { } text && text.Trim().Length > 0
                ? text
                : null;
        }

        private bool RequireObject(JsonElement value, Site site)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                return true;
            }

            Error(site, $"expected an object, found {Found(value.ValueKind)}");
            return false;
        }

        /// <summary>The string of the value, or null after an error when it is not a string.</summary>
        private string? StringOrError(JsonElement value, Site site)
        {
            if (value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }

            Error(site, $"expected a string, found {Found(value.ValueKind)}");
            return null;
        }

        private void ReadSecrets(JsonElement value, Site site)
        {
            if (!RequireObject(value, site))
            {
                return;
            }

            foreach (Field field in Members(value, site, SecretsMembers))
            {
                if (RequireObject(field.Value, field.Site))
                {
                    foreach (Field aws in Members(field.Value, field.Site, AwsMembers))
                    {
                        _ = StringOrError(aws.Value, aws.Site);
                    }
                }
            }
        }

        private List<ConnectionSpec> ReadConnections(JsonElement value, Site site)
        {
            var connections = new List<ConnectionSpec>();
            if (!RequireObject(value, site))
            {
                return connections;
            }

            foreach (MapEntry entry in Entries(value, site, "connection"))
            {
                var connectionSite = new Site($"connection '{Show(entry.Name)}'", string.Empty, entry.Pointer);
                ConnectionSpec? connection = ReadConnection(entry.Name, entry.Value, connectionSite);
                if (connection is not null && IsValidName(entry.Name))
                {
                    connections.Add(connection);
                }
            }

            return connections;
        }

        private ConnectionSpec? ReadConnection(string name, JsonElement value, Site site)
        {
            if (!RequireObject(value, site))
            {
                return null;
            }

            // The provider and the variables are looked up first: the connection string's password keywords depend on the
            // provider, and the queries' variable checks on the variables, wherever those members stand in the file.
            ProviderInfo? provider = PreScanProvider(value);
            HashSet<string> variableNames = PreScanVariableNames(value);

            var present = new HashSet<string>(StringComparer.Ordinal);
            string? providerName = null;
            string? connectionString = null;
            var variables = new List<KeyValuePair<string, string>>();
            var queries = new List<QuerySpec>();
            foreach (Field field in Members(value, site, ConnectionMembers))
            {
                present.Add(field.Name);
                switch (field.Name)
                {
                    case "provider":
                        providerName = ReadProvider(field.Value, field.Site);
                        break;
                    case "connectionString":
                        connectionString = ReadConnectionString(field.Value, field.Site, provider);
                        break;
                    case "variables":
                        variables = ReadVariables(field.Value, field.Site);
                        break;
                    case "queries":
                        queries = ReadQueries(field.Value, field.Site, name, provider, variableNames);
                        break;
                }
            }

            foreach (string required in new[] { "provider", "connectionString" })
            {
                if (!present.Contains(required))
                {
                    Error(site.Child(required), "is required", site.Pointer);
                }
            }

            if (providerName is null || connectionString is null || provider is null)
            {
                return null;
            }

            return new ConnectionSpec(name, providerName, provider, connectionString, variables, queries);
        }

        private static ProviderInfo? PreScanProvider(JsonElement connection)
        {
            if (First(connection, "provider") is { ValueKind: JsonValueKind.String } provider && provider.GetString() is { } name)
            {
                return KnownProviders.Find(name);
            }

            return null;
        }

        private static HashSet<string> PreScanVariableNames(JsonElement connection)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            if (First(connection, "variables") is { ValueKind: JsonValueKind.Object } variables)
            {
                foreach (JsonProperty property in variables.EnumerateObject())
                {
                    names.Add(property.Name);
                }
            }

            return names;
        }

        /// <summary>Checks the provider name against the known providers. Returns the name as written, or null after an error.</summary>
        private string? ReadProvider(JsonElement value, Site site)
        {
            string? name = StringOrError(value, site);
            if (name is null)
            {
                return null;
            }

            if (KnownProviders.Find(name) is null)
            {
                string known = string.Join(", ", KnownProviders.All.Select(provider => provider.InvariantName));
                Error(site, $"unknown provider '{Show(name)}'; known providers are {known}");
            }

            return name;
        }

        /// <summary>
        /// Checks a connection string: that it parses, that no keyword holds a placeholder, that every placeholder is valid and that
        /// all of them name one secret, that a secret given by name has a region, and warns about plain-text passwords. Returns the
        /// string as written, or null when it is not a string.
        /// </summary>
        private string? ReadConnectionString(JsonElement value, Site site, ProviderInfo? provider)
        {
            string? text = StringOrError(value, site);
            if (text is null)
            {
                return null;
            }

            DbConnectionStringBuilder builder;
            try
            {
                builder = new DbConnectionStringBuilder { ConnectionString = text };
            }
            catch (ArgumentException ex)
            {
                // The builder's message names a position or a keyword, never a value.
                Error(site, $"is not a valid connection string: {ex.Message}");
                return text;
            }

            var keys = builder.Keys.Cast<string>().ToList();
            if (keys.Count == 0)
            {
                Error(site, "must not be empty");
                return text;
            }

            foreach (string key in keys)
            {
                if (key.Contains(AwsSecretPlaceholders.Prefix, StringComparison.Ordinal))
                {
                    Error(site, $"keyword '{Show(key)}' contains a secret placeholder; placeholders are allowed only in values");
                }
            }

            var secretIds = new List<string>();
            foreach (string key in keys)
            {
                string valueText = ValueOf(builder, key);
                string context = $"keyword '{Show(key)}'";
                try
                {
                    AwsSecretPlaceholders.Validate(valueText, context);
                    foreach (string id in AwsSecretPlaceholders.SecretIds(valueText, context))
                    {
                        if (!secretIds.Contains(id, StringComparer.Ordinal))
                        {
                            secretIds.Add(id);
                        }
                    }
                }
                catch (AwsSecretException ex)
                {
                    Error(site, ex.Message);
                }
            }

            if (secretIds.Count > 1)
            {
                string names = string.Join(", ", secretIds.Select(id => $"'{Show(id)}'"));
                Error(site, $"refers to more than one secret ({names}); all placeholders of a connection string must name the same secret");
            }

            string? byName = secretIds.FirstOrDefault(id => !id.StartsWith("arn:", StringComparison.Ordinal));
            if (byName is not null && _awsRegion is null)
            {
                Error(site, $"secret '{Show(byName)}' is given by name, so secrets.aws.region must be set (or the secret's ARN used)");
            }

            IReadOnlyList<string> plainText = ConnectionStringMask.PlainTextPasswordKeywords(provider, text);
            if (plainText.Count > 0)
            {
                string names = string.Join(", ", plainText.Select(key => $"'{Show(key)}'"));
                string noun = plainText.Count == 1 ? "keyword" : "keywords";
                string verb = plainText.Count == 1 ? "has" : "have";
                Warn(site, $"{noun} {names} {verb} a plain-text value; a secret placeholder keeps it out of the file");
            }

            return text;
        }

        /// <summary>The value of a keyword as a string. The generic builder holds strings only.</summary>
        private static string ValueOf(DbConnectionStringBuilder builder, string key) =>
            builder.TryGetValue(key, out object? value) ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty : string.Empty;

        private List<KeyValuePair<string, string>> ReadVariables(JsonElement value, Site site)
        {
            var variables = new List<KeyValuePair<string, string>>();
            if (!RequireObject(value, site))
            {
                return variables;
            }

            foreach (MapEntry entry in Entries(value, site, "variable"))
            {
                string? text = StringOrError(entry.Value, site.Child(entry.Name));
                if (text is not null && IsValidName(entry.Name))
                {
                    variables.Add(new KeyValuePair<string, string>(entry.Name, text));
                }
            }

            return variables;
        }

        private List<QuerySpec> ReadQueries(JsonElement value, Site site, string connectionName, ProviderInfo? provider, HashSet<string> variableNames)
        {
            var queries = new List<QuerySpec>();
            if (!RequireObject(value, site))
            {
                return queries;
            }

            foreach (MapEntry entry in Entries(value, site, "query"))
            {
                var querySite = new Site(
                    $"connection '{Show(connectionName)}', query '{Show(entry.Name)}'",
                    string.Empty,
                    entry.Pointer);
                QuerySpec? query = ReadQuery(entry.Name, entry.Value, querySite, connectionName, provider, variableNames);
                if (query is not null && IsValidName(entry.Name))
                {
                    queries.Add(query);
                }
            }

            return queries;
        }

        /// <summary>
        /// Checks one saved query: its sql (parsed, and rendered for the provider's dialect with the connection's variables) and its
        /// parameters. A declared parameter the sql does not use is a warning.
        /// </summary>
        private QuerySpec? ReadQuery(
            string name,
            JsonElement value,
            Site site,
            string connectionName,
            ProviderInfo? provider,
            HashSet<string> variableNames)
        {
            if (!RequireObject(value, site))
            {
                return null;
            }

            var present = new HashSet<string>(StringComparer.Ordinal);
            string? sql = null;
            SqlRender? render = null;
            var parameters = new List<ParameterEntry>();
            foreach (Field field in Members(value, site, QueryMembers))
            {
                present.Add(field.Name);
                if (field.Name == "sql")
                {
                    sql = StringOrError(field.Value, field.Site);
                    if (sql is not null)
                    {
                        render = Compile(sql, field.Site, connectionName, provider, variableNames);
                    }
                }
                else
                {
                    parameters = ReadParameters(field.Value, field.Site);
                }
            }

            if (!present.Contains("sql"))
            {
                Error(site.Child("sql"), "is required", site.Pointer);
            }

            if (render is not null)
            {
                foreach (ParameterEntry parameter in parameters)
                {
                    if (!render.Parameters.Names.Contains(parameter.Spec.Name, StringComparer.Ordinal))
                    {
                        Warn(parameter.Site, "is declared but the sql does not use it");
                    }
                }
            }

            if (sql is null)
            {
                return null;
            }

            return new QuerySpec(name, sql, parameters.Select(parameter => parameter.Spec).ToList());
        }

        /// <summary>
        /// Parses the template and, when the provider has a dialect, renders it with the connection's variable names to find the
        /// variables the connection does not define. Returns the rendering, or null when it is not available.
        /// </summary>
        private SqlRender? Compile(string sql, Site site, string connectionName, ProviderInfo? provider, HashSet<string> variableNames)
        {
            SqlTemplate template;
            try
            {
                template = SqlTemplate.Parse(sql);
            }
            catch (SqlTemplateException ex)
            {
                Error(site, ex.Message);
                return null;
            }

            if (provider?.Dialect is not { } dialect)
            {
                return null;
            }

            // Only the names matter here: the rendered text is not kept.
            var variables = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string variableName in variableNames)
            {
                variables[variableName] = string.Empty;
            }

            SqlRender render = template.Render(dialect, variables);
            foreach (string missing in render.MissingVariables.Distinct(StringComparer.Ordinal))
            {
                Error(site, $"uses variable '{Show(missing)}', which connection '{Show(connectionName)}' does not define in variables");
            }

            return render;
        }

        private List<ParameterEntry> ReadParameters(JsonElement value, Site site)
        {
            var parameters = new List<ParameterEntry>();
            if (!RequireObject(value, site))
            {
                return parameters;
            }

            foreach (MapEntry entry in Entries(value, site, "parameter"))
            {
                var parameterSite = site.Child(entry.Name);
                ParameterSpec? spec = ReadParameter(entry.Name, entry.Value, parameterSite);
                if (spec is not null && IsValidName(entry.Name))
                {
                    parameters.Add(new ParameterEntry(spec, parameterSite));
                }
            }

            return parameters;
        }

        /// <summary>
        /// Reads one parameter declaration. The type is text unless declared; the default is checked against the type, and a null
        /// default only for a nullable parameter. A default is not checked when the declared type is itself invalid.
        /// </summary>
        private ParameterSpec? ReadParameter(string name, JsonElement value, Site site)
        {
            if (!RequireObject(value, site))
            {
                return null;
            }

            ParameterType? type = PreScanType(value);
            bool nullable = First(value, "nullable") is { ValueKind: JsonValueKind.True };

            var present = new HashSet<string>(StringComparer.Ordinal);
            bool hasDefault = false;
            object? defaultValue = null;
            foreach (Field field in Members(value, site, ParameterMembers))
            {
                present.Add(field.Name);
                switch (field.Name)
                {
                    case "type":
                        if (StringOrError(field.Value, field.Site) is { } typeName && !ParameterTypes.ContainsKey(typeName))
                        {
                            Error(field.Site, "must be one of text, int, decimal, bool, date, datetime");
                        }

                        break;
                    case "nullable":
                        if (field.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        {
                            Error(field.Site, $"expected a boolean, found {Found(field.Value.ValueKind)}");
                        }

                        break;
                    case "default":
                        hasDefault = true;
                        if (type is { } declared)
                        {
                            defaultValue = ReadDefault(field.Value, field.Site, declared, nullable);
                        }

                        break;
                }
            }

            if (type is not { } resolved)
            {
                return null;
            }

            return new ParameterSpec(name, resolved, hasDefault, defaultValue, nullable);
        }

        /// <summary>The declared type, read before the walk: text when absent, null when it is not one of the known names.</summary>
        private static ParameterType? PreScanType(JsonElement parameter)
        {
            if (First(parameter, "type") is not { } type)
            {
                return ParameterType.Text;
            }

            return type.ValueKind == JsonValueKind.String && type.GetString() is { } name && ParameterTypes.TryGetValue(name, out ParameterType known)
                ? known
                : null;
        }

        /// <summary>
        /// Converts a default to the value of its type. A null default is allowed only for a nullable parameter. Returns null for an
        /// error, which is reported at the default.
        /// </summary>
        private object? ReadDefault(JsonElement value, Site site, ParameterType type, bool nullable)
        {
            if (value.ValueKind == JsonValueKind.Null)
            {
                if (!nullable)
                {
                    Error(site, "is null; only a nullable parameter may have a null default");
                }

                return null;
            }

            switch (type)
            {
                case ParameterType.Text:
                    return StringOrError(value, site);

                case ParameterType.Int:
                    if (value.ValueKind == JsonValueKind.Number)
                    {
                        if (value.TryGetInt64(out long integer))
                        {
                            return integer;
                        }

                        Error(site, "expected a whole number in the range of a 64-bit signed integer");
                        return null;
                    }

                    Error(site, $"expected an integer, found {Found(value.ValueKind)}");
                    return null;

                case ParameterType.Decimal:
                    if (value.ValueKind == JsonValueKind.Number)
                    {
                        if (decimal.TryParse(value.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number))
                        {
                            return number;
                        }

                        Error(site, "expected a number in the range of the decimal type");
                        return null;
                    }

                    Error(site, $"expected a number, found {Found(value.ValueKind)}");
                    return null;

                case ParameterType.Bool:
                    if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        return value.ValueKind == JsonValueKind.True;
                    }

                    Error(site, $"expected a boolean, found {Found(value.ValueKind)}");
                    return null;

                case ParameterType.Date:
                    if (value.ValueKind != JsonValueKind.String)
                    {
                        Error(site, $"expected a date as a string in yyyy-MM-dd form, found {Found(value.ValueKind)}");
                        return null;
                    }

                    if (DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
                    {
                        return date;
                    }

                    Error(site, "expected a date in yyyy-MM-dd form");
                    return null;

                case ParameterType.DateTime:
                    if (value.ValueKind != JsonValueKind.String)
                    {
                        Error(site, $"expected a date and time as a string in yyyy-MM-ddTHH:mm:ss form, found {Found(value.ValueKind)}");
                        return null;
                    }

                    if (DateTime.TryParseExact(value.GetString(), DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime moment))
                    {
                        return moment;
                    }

                    Error(site, "expected a date and time in yyyy-MM-ddTHH:mm:ss form, with an optional fraction of 1 to 7 digits");
                    return null;

                default:
                    return null;
            }
        }
    }
}
