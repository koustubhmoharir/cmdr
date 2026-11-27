using System.Text;
using Cfgedit.Core.Model;
using Shared.Core;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The schema state of the file being edited, or checked by <c>--check</c>: it owns the options, the settings and one resolver, chooses the schema on
/// each update, and reloads the schema only when the chosen URI changes. Pure (no Terminal.Gui). It never throws for a user's input: a problem with
/// the settings, a reference or a catalog is listed in <see cref="Problems"/>.
/// </summary>
public sealed class SchemaSession
{
    private const string ErrorMark = "✗";
    private const string WarningMark = "!";

    private readonly SchemaOptions _options;
    private readonly CfgeditSettings _settings;
    private readonly SchemaResolver _resolver;
    private readonly Dictionary<Uri, SchemaCatalog> _catalogs = [];
    private readonly List<string> _problems = [];

    private SchemaChoice? _choice;
    private DocumentSchema? _current;
    private ConfigDocument? _validatedDocument;
    private string? _validatedPath;
    private SchemaValidation? _validation;

    /// <summary>Creates the session.</summary>
    /// <param name="options">The command line's <c>--schema</c> and <c>--no-schema</c>.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="sources">
    /// Where schema documents come from, asked in order. Null gives the embedded documents, then the local files.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> or <paramref name="settings"/> is null.</exception>
    public SchemaSession(SchemaOptions options, CfgeditSettings settings, IReadOnlyList<ISchemaSource>? sources = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(settings);
        _options = options;
        _settings = settings;
        _resolver = new SchemaResolver(sources ?? [new EmbeddedSchemaSource(), new FileSchemaSource()]);
        if (settings.Problem is { } settingsProblem)
        {
            AddProblem(settingsProblem);
        }
    }

    /// <summary>
    /// The problems that are not a schema's own failure, in the order found: the settings, a reference that is not a URI, a catalog that does not load,
    /// and a malformed catalog entry. Each is a message for the user.
    /// </summary>
    public IReadOnlyList<string> Problems => _problems.AsReadOnly();

    /// <summary>The state of the current schema. None before the first update, and for a file with no schema.</summary>
    public DocumentSchemaState State => _current?.State ?? DocumentSchemaState.None;

    /// <summary>The URI of the current schema, or null when there is none.</summary>
    public Uri? SchemaUri => _choice?.Uri;

    /// <summary>For Failed and Unavailable, why. Null otherwise.</summary>
    public string? SchemaMessage => _current?.Message;

    /// <summary>
    /// The title fragment: empty for no schema; <c>schema: name</c> with <c>" ✗ n"</c> when there are errors and <c>" ! n"</c> when there are warnings;
    /// <c>schema: failed</c>; or <c>schema: unavailable</c>.
    /// </summary>
    public string Title
    {
        get
        {
            if (_choice?.Uri is null || _current is null)
            {
                return string.Empty;
            }

            switch (_current.State)
            {
                case DocumentSchemaState.Failed:
                    return "schema: failed";
                case DocumentSchemaState.Unavailable:
                    return "schema: unavailable";
            }

            if (_validation?.Failure is not null)
            {
                return "schema: failed";
            }

            var title = new StringBuilder("schema: ").Append(_choice.Name);
            if (_validation is not null)
            {
                int errors = _validation.Diagnostics.Count(item => item.Severity == SchemaSeverity.Error);
                int warnings = _validation.Diagnostics.Count(item => item.Severity == SchemaSeverity.Warning);
                if (errors > 0)
                {
                    title.Append(' ').Append(ErrorMark).Append(' ').Append(errors);
                }

                if (warnings > 0)
                {
                    title.Append(' ').Append(WarningMark).Append(' ').Append(warnings);
                }
            }

            return title.ToString();
        }
    }

    /// <summary>
    /// What the current schema says about the places of <paramref name="document"/>, or null unless the schema is Ready and the format has an
    /// instance view. Call <see cref="Update"/> for the document first, so the schema is the one chosen for it.
    /// </summary>
    /// <param name="document">The document the answers are for.</param>
    public SchemaGuide? Guide(ConfigDocument document) => _current?.Guide(document);

    /// <summary>
    /// Chooses the file's schema, loads it when the URI changed, and checks the document. The result for the same document instance and the same path is
    /// the one given before: nothing is done twice.
    /// </summary>
    /// <param name="path">The file's path. A relative path is taken from the current folder.</param>
    /// <param name="document">The parsed document (the file's current text).</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public SchemaValidation Update(string path, ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(document);
        if (_validation is not null && ReferenceEquals(document, _validatedDocument) && string.Equals(path, _validatedPath, StringComparison.Ordinal))
        {
            return _validation;
        }

        string fullPath = FullPath(path);
        SchemaChoice choice = SchemaAssociation.Choose(fullPath, document, _options, _settings, LoadCatalog);
        if (choice.Problem is { } problem)
        {
            AddProblem(problem);
        }

        if (_current is null || !SameUri(_choice?.Uri, choice.Uri))
        {
            _current = DocumentSchema.Load(choice, _resolver);
        }

        _choice = choice;
        SchemaValidation validation = _current.Validate(document);
        _validatedDocument = document;
        _validatedPath = path;
        _validation = validation;
        return validation;
    }

    // Loads a catalog once per session. A failure is thrown to the association, which records it and goes on to the next rule.
    private SchemaCatalog? LoadCatalog(Uri uri)
    {
        if (_catalogs.TryGetValue(uri, out SchemaCatalog? known))
        {
            return known;
        }

        if (uri.IsFile && !File.Exists(uri.LocalPath))
        {
            throw new CfgeditException("the file does not exist") { Path = uri.AbsoluteUri };
        }

        SchemaCatalog catalog = SchemaCatalog.Parse(_resolver.Load(uri));
        foreach (SchemaWarning warning in catalog.Warnings)
        {
            string position = warning.Line is int line ? $":{line}:{warning.Column ?? 1}" : string.Empty;
            AddProblem($"catalog {uri.AbsoluteUri}{position}: {warning.Message}");
        }

        _catalogs.Add(uri, catalog);
        return catalog;
    }

    private void AddProblem(string problem)
    {
        if (!_problems.Contains(problem, StringComparer.Ordinal))
        {
            _problems.Add(problem);
        }
    }

    private static string FullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private static bool SameUri(Uri? left, Uri? right) => left is null ? right is null : right is not null && left.Equals(right);
}
