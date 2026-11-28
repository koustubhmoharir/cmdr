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
    private CfgeditSettings _settings;
    private readonly IReadOnlyList<ISchemaSource> _sources;
    private SchemaResolver _resolver;
    private readonly Dictionary<Uri, SchemaCatalog> _catalogs = [];
    private readonly List<string> _problems = [];
    private readonly IReadOnlyList<IConfigCheck> _checks;

    private SchemaChoice? _choice;
    private DocumentSchema? _current;
    private string? _loadedFormat;
    private ConfigDocument? _validatedDocument;
    private string? _validatedPath;
    private SchemaValidation? _validation;

    /// <summary>Creates the session.</summary>
    /// <param name="options">The command line's <c>--schema</c> and <c>--no-schema</c>.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="sources">
    /// Where schema documents come from, asked in order. Null gives <see cref="DefaultSources"/> over the default cache. There is no fetching here:
    /// a remote document that no source has is missing (see <see cref="MissingRemote"/>).
    /// </param>
    /// <param name="checks">
    /// The application checks. Those whose <see cref="IConfigCheck.SchemaId"/> is the chosen schema's URI run on a JSON document, and their problems are
    /// part of the validation (see <see cref="Update"/>). Null gives none.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> or <paramref name="settings"/> is null.</exception>
    public SchemaSession(SchemaOptions options, CfgeditSettings settings, IReadOnlyList<ISchemaSource>? sources = null, IReadOnlyList<IConfigCheck>? checks = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(settings);
        _options = options;
        _settings = settings;
        _checks = checks ?? [];
        _sources = sources ?? DefaultSources(DefaultCache());
        _resolver = new SchemaResolver(_sources);
        if (settings.Problem is { } settingsProblem)
        {
            AddProblem(settingsProblem);
        }
    }

    /// <summary>
    /// The sources of a session with no sources given: the embedded documents, the local files, then the cache (<paramref name="cache"/>, which serves
    /// the remote documents already fetched; null serves none). No source fetches. <c>--check</c> uses these.
    /// </summary>
    /// <param name="cache">The cache, or null.</param>
    public static IReadOnlyList<ISchemaSource> DefaultSources(SchemaCache? cache) =>
        [new EmbeddedSchemaSource(), new FileSchemaSource(), new CachedSchemaSource(cache)];

    /// <summary>The cache at <see cref="SchemaCache.DefaultFolder"/>, or null when there is no local application data folder.</summary>
    public static SchemaCache? DefaultCache() => SchemaCache.DefaultFolder() is { } folder ? new SchemaCache(folder) : null;

    /// <summary>
    /// The remote documents (http or https) that were asked for and that no source had, in the order first asked, since the session started or was last
    /// reloaded. A caller that fetches them into the cache calls <see cref="Reload"/> and then <see cref="Update"/>.
    /// </summary>
    public IReadOnlyList<Uri> MissingRemote => _resolver.MissingRemote;

    /// <summary>
    /// The problems that are not a schema's own failure, in the order found: the settings, a reference that is not a URI, a catalog that does not load,
    /// and a malformed catalog entry. Each is a message for the user.
    /// </summary>
    public IReadOnlyList<string> Problems => _problems.AsReadOnly();

    /// <summary>The state of the current schema. None before the first update, and for a file with no schema.</summary>
    public DocumentSchemaState State => _current?.State ?? DocumentSchemaState.None;

    /// <summary>The URI of the current schema, or null when there is none.</summary>
    public Uri? SchemaUri => _choice?.Uri;

    /// <summary>
    /// The target namespace of the current XSD (see <see cref="DocumentSchema.TargetNamespace"/>): null for no namespace, for a JSON Schema, and for
    /// no current schema. Call <see cref="Update"/> for the document first.
    /// </summary>
    public string? SchemaTargetNamespace => _current?.TargetNamespace;

    /// <summary>
    /// The target namespace of a schema the user picked, read without changing the session: the schema is loaded for this call only, so the
    /// current schema, the cache and the state stay as they are. Null when the schema has no namespace, is not an XSD for the format, or does not load.
    /// </summary>
    /// <param name="schema">The picked schema's URI.</param>
    /// <param name="format">The format of the document the schema is picked for.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public string? PickedSchemaTargetNamespace(Uri schema, IConfigFormat format)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(format);
        var choice = new SchemaChoice(schema, SchemaOrigin.UserPick, null, null, [(null, schema)]);
        return DocumentSchema.Load(choice, _resolver, format).TargetNamespace;
    }

    /// <summary>The name of the current schema (see <see cref="SchemaChoice.Name"/>), or null when there is none.</summary>
    public string? SchemaName => _choice?.Name;

    /// <summary>The settings the choices are made with: the ones given to the constructor, or the last given to <see cref="UseSettings"/>.</summary>
    public CfgeditSettings Settings => _settings;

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
    /// The XSD guide of an XML document: the elements valid at a place, the attributes, the help and the skeletons. Null unless the current schema
    /// is Ready and is an XSD. Call <see cref="Update"/> for the document first, so the schema is the one chosen for it.
    /// </summary>
    /// <param name="document">The document the answers are for.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public XmlSchemaGuide? XmlGuide(ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return _current?.XmlGuide(document);
    }

    /// <summary>
    /// The guide of the root that holds a node of <paramref name="document"/>, with the root's path (the base of the guide's pointers), or null
    /// unless the schema is Ready and the node is in a root that can be viewed. Per root, so a YAML stream with several documents has a guide
    /// for each. Call <see cref="Update"/> for the document first, so the schema is the one chosen for it.
    /// </summary>
    /// <param name="document">The document the answers are for.</param>
    /// <param name="node">The path of a node of the document.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public (SchemaGuide Guide, NodePath RootPath)? GuideFor(ConfigDocument document, NodePath node)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(node);
        return _current?.GuideFor(document, node);
    }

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

        if (_current is null || !SameChoice(_choice, choice) || _loadedFormat != document.Format.Name)
        {
            _current = DocumentSchema.Load(choice, _resolver, document.Format);
            _loadedFormat = document.Format.Name;
        }

        _choice = choice;
        SchemaValidation validation = WithHostReference(WithChecks(_current.Validate(document), document, fullPath, choice.Uri), document, fullPath, choice);
        _validatedDocument = document;
        _validatedPath = path;
        _validation = validation;
        return validation;
    }

    /// <summary>
    /// Validates a scratch document (an edit of the current one, not yet applied) with the schema the file would have if the scratch were the
    /// document. The session keeps its cache, its choice and its state: the document of <see cref="Update"/> is not replaced, and the next
    /// <see cref="Update"/> for the real document returns the same validation as before. A catalog that is read for the preview is not kept, and
    /// its problems are not recorded. The schema is the current one when the scratch chooses the same URI, so no schema is loaded again.
    /// Before any <see cref="Update"/> there is no current schema, and the preview is one with no diagnostics when the scratch chooses none.
    /// </summary>
    /// <param name="path">The file's path. A relative path is taken from the current folder.</param>
    /// <param name="document">The scratch document.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public SchemaValidation Preview(string path, ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(document);
        string fullPath = FullPath(path);
        SchemaChoice choice = SchemaAssociation.Choose(fullPath, document, _options, _settings, PeekCatalog);
        DocumentSchema schema = _current is not null && SameChoice(_choice, choice) && _loadedFormat == document.Format.Name
            ? _current
            : DocumentSchema.Load(choice, _resolver, document.Format);
        return WithHostReference(WithChecks(schema.Validate(document), document, fullPath, choice.Uri), document, fullPath, choice);
    }

    /// <summary>
    /// The choice the file would get with no pick for it (the rules after the pick: a reference in the file, then the catalogs; the command line's
    /// options still apply). It is for the picker's "Automatic" row, and changes nothing in the session.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <param name="document">The parsed document of the file.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public SchemaChoice Automatic(string path, ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(document);
        return SchemaAssociation.Choose(FullPath(path), document, _options, _settings.WithoutPick(path), PeekCatalog);
    }

    /// <summary>
    /// The entries of every catalog in the settings, in the order of the settings. A catalog that cannot be read is a problem and gives no entries.
    /// </summary>
    /// <param name="documentPath">The file's path: the base of a relative catalog reference when the settings have no file.</param>
    /// <exception cref="ArgumentNullException"><paramref name="documentPath"/> is null.</exception>
    public IReadOnlyList<CatalogEntry> CatalogEntries(string documentPath)
    {
        ArgumentNullException.ThrowIfNull(documentPath);
        var entries = new List<CatalogEntry>();
        foreach (string reference in _settings.Catalogs)
        {
            Uri uri;
            try
            {
                uri = SchemaReferences.ToUri(reference, _settings.FilePath ?? documentPath);
            }
            catch (CfgeditException ex)
            {
                AddProblem(SchemaAssociation.Describe(ex));
                continue;
            }

            try
            {
                if (LoadCatalog(uri) is { } catalog)
                {
                    entries.AddRange(catalog.Entries);
                }
            }
            catch (CfgeditException ex)
            {
                AddProblem($"catalog {uri.AbsoluteUri}: {SchemaAssociation.Describe(ex)}");
            }
        }

        return entries;
    }

    /// <summary>
    /// Forgets what was loaded: the current schema, the resolver's documents (a new resolver with the same sources), the catalogs and the last
    /// validation. The next <see cref="Update"/> loads the schema again, so a remote document fetched since then is used. The settings and the problems
    /// are kept.
    /// </summary>
    public void Reload()
    {
        _resolver = new SchemaResolver(_sources);
        _current = null;
        _loadedFormat = null;
        _catalogs.Clear();
        _validation = null;
        _validatedDocument = null;
        _validatedPath = null;
    }

    /// <summary>
    /// Makes <paramref name="settings"/> the settings of the session, and chooses the schema again at the next <see cref="Update"/>: this is how a pick
    /// that was just stored applies. A settings problem is added to <see cref="Problems"/>.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is null.</exception>
    public void UseSettings(CfgeditSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        if (settings.Problem is { } problem)
        {
            AddProblem(problem);
        }

        _validation = null;
        _validatedDocument = null;
        _validatedPath = null;
    }

    // The catalog at a URI, read without keeping it: for Preview, which must not change the session. A catalog kept by an earlier call is used.
    private SchemaCatalog? PeekCatalog(Uri uri)
    {
        if (_catalogs.TryGetValue(uri, out SchemaCatalog? known))
        {
            return known;
        }

        if (uri.IsFile && !File.Exists(uri.LocalPath))
        {
            throw new CfgeditException("the file does not exist") { Path = uri.AbsoluteUri };
        }

        return SchemaCatalog.Parse(_resolver.Load(uri));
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

    // The validation with the checks of the chosen schema added. The checks run for a JSON-family document only (the apps' loaders read JSON), whatever
    // the schema's state, and only when some check names this schema's URI. A check that throws is one warning (CheckDiagnostics.Run).
    private SchemaValidation WithChecks(SchemaValidation validation, ConfigDocument document, string fullPath, Uri? uri)
    {
        if (uri is null || document.Format is not JsonFormat || _checks.Count == 0)
        {
            return validation;
        }

        string id = uri.AbsoluteUri;
        List<IConfigCheck> applicable = _checks.Where(check => string.Equals(check.SchemaId, id, StringComparison.Ordinal)).ToList();
        if (applicable.Count == 0)
        {
            return validation;
        }

        IReadOnlyList<SchemaDiagnostic> found = CheckDiagnostics.Run(applicable, fullPath, document);
        if (found.Count == 0)
        {
            return validation;
        }

        return validation with { Diagnostics = CheckDiagnostics.Merge(validation.Diagnostics, found, document) };
    }

    // The warning for a file that names another schema than the host's (origin Host only). The file's top-level $schema is compared with the host URI:
    // the URIs are equal when Uri.Equals says so; a reference that is not a URI is different, and its text is shown as written. The warning is added
    // after the checks, so no merge drops it, and nothing is added when the file names the same URI or no schema.
    private SchemaValidation WithHostReference(SchemaValidation validation, ConfigDocument document, string fullPath, SchemaChoice choice)
    {
        if (choice.Origin != SchemaOrigin.Host || choice.Uri is not { } hostUri)
        {
            return validation;
        }

        FoundReference? found = SchemaReference.Find(document);
        if (found is null)
        {
            return validation;
        }

        Uri? named = null;
        try
        {
            named = SchemaReferences.ToUri(found.Text, fullPath);
        }
        catch (CfgeditException)
        {
            // Not a URI: different from the host's, whatever it says.
        }

        if (named is not null && named.Equals(hostUri))
        {
            return validation;
        }

        // The part is the value when the node has one (a member's scalar value, a comment has none and its row is the place).
        DocNode? node = document.Resolve(found.Node);
        PartKind? part = node?.Parts.Any(item => item.Kind == PartKind.Value) == true ? PartKind.Value : null;
        bool json = document.Format is JsonFormat;
        var warning = new SchemaDiagnostic(
            found.Node,
            part,
            SchemaSeverity.Warning,
            $"this file names {found.Text}; {_options.HostName ?? "the host"} checks it with {hostUri.AbsoluteUri}",
            json ? "/$schema" : string.Empty,
            "host:schema");
        return validation with { Diagnostics = CheckDiagnostics.Place([.. validation.Diagnostics, warning], document) };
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

    // The same schema: the same first URI and the same XML locations (none for a JSON Schema). A null left choice is the same as no schema.
    private static bool SameChoice(SchemaChoice? left, SchemaChoice right)
    {
        Uri? leftUri = left?.Uri;
        bool sameUri = leftUri is null ? right.Uri is null : right.Uri is not null && leftUri.Equals(right.Uri);
        if (!sameUri)
        {
            return false;
        }

        IReadOnlyList<(string? Namespace, Uri Location)>? leftLocations = left?.Locations;
        IReadOnlyList<(string? Namespace, Uri Location)>? rightLocations = right.Locations;
        return leftLocations is null ? rightLocations is null : rightLocations is not null && leftLocations.SequenceEqual(rightLocations);
    }
}
