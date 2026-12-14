using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>The state of a document's schema.</summary>
public enum DocumentSchemaState
{
    /// <summary>The file has no schema.</summary>
    None,

    /// <summary>The schema is loaded and compiled, and validation runs.</summary>
    Ready,

    /// <summary>The schema cannot be loaded or compiled, or failed while checking. <see cref="DocumentSchema.Message"/> says why.</summary>
    Failed,

    /// <summary>
    /// A remote document of the schema (the root or one it references) is not in the cache. <see cref="DocumentSchema.MissingRemote"/> lists the URIs and
    /// <see cref="DocumentSchema.Message"/> says so. Nothing is fetched here: the caller may fetch them and reload.
    /// </summary>
    Unavailable,
}

/// <summary>
/// The outcome of validating a document against its schema.
/// </summary>
/// <param name="Diagnostics">The diagnostics, in document order. Empty when there is no schema, the schema failed, or the format has no instance view.</param>
/// <param name="Warnings">The schema's own warnings (a skipped keyword, an untranslatable pattern), as known after the check.</param>
/// <param name="Failure">The failure of the schema, when its state is Failed; otherwise null.</param>
public sealed record SchemaValidation(IReadOnlyList<SchemaDiagnostic> Diagnostics, IReadOnlyList<SchemaWarning> Warnings, CfgeditException? Failure)
{
    /// <summary>
    /// The 1-based line and column where a diagnostic starts: its part's start on its node, else the node's start, else the start of the document.
    /// </summary>
    /// <param name="document">The document the diagnostic was made for.</param>
    /// <param name="diagnostic">The diagnostic.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static (int Line, int Column) PositionOf(ConfigDocument document, SchemaDiagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(diagnostic);
        int offset = document.Root.Start;
        DocNode? node = diagnostic.Node is null ? null : document.Resolve(diagnostic.Node);
        if (node is not null)
        {
            offset = node.Start;
            // A part of the node's end (an XML end tag's name) is among the end parts, not the parts.
            if (diagnostic.Part is { } part
                && node.Parts.Concat(node.EndParts).FirstOrDefault(item => item.Kind == part && (diagnostic.AttributeIndex < 0 || item.AttributeIndex == diagnostic.AttributeIndex)) is { } docPart)
            {
                offset = docPart.Start;
            }
        }

        var position = document.Source.GetPosition(offset);
        return (position.Line, position.Column);
    }
}

/// <summary>
/// A document's schema: the choice that named it, the compiled schema when it is Ready, and what went wrong otherwise. Loading never throws, and
/// validating never throws for a schema or a document: a failure makes the state Failed.
/// </summary>
public sealed class DocumentSchema
{
    // The message of an Unavailable schema: its remote documents are not in the cache, and are fetched by the caller when it chooses.
    private const string NotInCache = "not in the cache";

    // The engine: a JSON Schema for the JSON family, YAML and TOML, or an XSD for XML. Exactly one is set when the state is Ready.
    private readonly JsonSchemaSet? _set;
    private readonly XsdSchemaSet? _xsd;

    // The resolver the schema was loaded with: a $ref or import that is found missing during a check is looked up in its missing list.
    private readonly SchemaResolver? _resolver;

    private DocumentSchema(
        SchemaChoice choice,
        DocumentSchemaState state,
        JsonSchemaSet? set,
        string? message,
        CfgeditException? failure,
        XsdSchemaSet? xsd = null,
        SchemaResolver? resolver = null)
    {
        Choice = choice;
        State = state;
        _set = set;
        _xsd = xsd;
        _resolver = resolver;
        Message = message;
        Failure = failure;
    }

    /// <summary>The choice that named this schema.</summary>
    public SchemaChoice Choice { get; }

    /// <summary>The state.</summary>
    public DocumentSchemaState State { get; private set; }

    /// <summary>For Failed and Unavailable, why. For Failed, the message of <see cref="Failure"/>, with its position when it has one.</summary>
    public string? Message { get; private set; }

    /// <summary>The failure, when the state is Failed (from loading or from checking). Its <see cref="CfgeditException.Path"/> is the schema's URI.</summary>
    public CfgeditException? Failure { get; private set; }

    /// <summary>
    /// For Unavailable: the remote URIs (http or https) that the schema needs and that are not in the cache, in the order found. Empty otherwise. A
    /// caller that fetches them reloads the schema (see <see cref="SchemaSession.Reload"/>).
    /// </summary>
    public IReadOnlyList<Uri> MissingRemote { get; private set; } = [];

    /// <summary>
    /// The target namespace of the XSD's first location (the schema the document names first), or null when it has none, when the schema is a JSON
    /// Schema, or when the state is not Ready. The namespace a reference to the schema is written with (<c>xsi:schemaLocation</c>).
    /// </summary>
    public string? TargetNamespace => _xsd is { TargetNamespaces.Count: > 0 } xsd ? xsd.TargetNamespaces[0] : null;

    /// <summary>
    /// Loads the schema of a choice. A choice with no URI is None. A remote document (<c>http</c> or <c>https</c>) that no source has is Unavailable,
    /// with its URI in <see cref="MissingRemote"/>: it is not fetched here, so it is decided before any load is tried. A file that does not exist, or a
    /// schema that does not load or compile, is Failed. A failure about a remote document that no source has (an XSD's import, say) is Unavailable too.
    /// </summary>
    /// <param name="choice">The choice.</param>
    /// <param name="resolver">Where the schema documents come from. The same resolver serves every document of a session.</param>
    /// <param name="format">
    /// The format of the document the schema is for. An XML document gets an XSD (a <see cref="XsdSchemaSet"/>, over the choice's locations when it has
    /// several); any other format gets a JSON Schema. Null means the JSON family. A schema of the other kind is Failed: a schema is XSD when its text
    /// starts with <c>&lt;</c> (after a byte order mark and white space), else JSON Schema; a <c>.json</c> URI is never XSD for XML, and a <c>.xsd</c> URI
    /// is never JSON Schema for JSON.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static DocumentSchema Load(SchemaChoice choice, SchemaResolver resolver, IConfigFormat? format = null)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(resolver);
        if (choice.Uri is not { } uri)
        {
            return new DocumentSchema(choice, DocumentSchemaState.None, null, null, null);
        }

        try
        {
            if (format is XmlFormat)
            {
                return LoadXsd(choice, uri, resolver);
            }

            if (Precheck(choice, uri, resolver) is { } refused)
            {
                return refused;
            }

            (Uri key, string text) = resolver.LoadText(uri);
            if (key.AbsolutePath.EndsWith(".xsd", StringComparison.OrdinalIgnoreCase) || XsdSchemaSet.IsXsdText(text))
            {
                return Failed(choice, new CfgeditException("a JSON document needs a JSON Schema") { Path = key.AbsoluteUri });
            }

            return new DocumentSchema(choice, DocumentSchemaState.Ready, JsonSchemaSet.Load(uri, resolver), null, null, resolver: resolver);
        }
        catch (CfgeditException ex)
        {
            return MissingRemoteOf(resolver, ex) is { } missing ? Unavailable(choice, [missing], resolver) : Failed(choice, ex);
        }
    }

    // The XSD of an XML document: every location (one for a pick, a catalog or the schema options; one per pair for a file's own references) is
    // loaded into one set. A location that is remote and not in the cache makes the schema Unavailable, with every such location listed. A file
    // that is missing is refused as for JSON.
    private static DocumentSchema LoadXsd(SchemaChoice choice, Uri uri, SchemaResolver resolver)
    {
        IReadOnlyList<(string? Namespace, Uri Location)> locations = choice.Locations ?? [(null, uri)];
        var missing = new List<Uri>();
        foreach ((string? _, Uri location) in locations)
        {
            if (Precheck(choice, location, resolver) is { } refused)
            {
                if (refused.State != DocumentSchemaState.Unavailable)
                {
                    return refused;
                }

                missing.AddRange(refused.MissingRemote);
            }
        }

        if (missing.Count > 0)
        {
            return Unavailable(choice, missing, resolver);
        }

        return new DocumentSchema(choice, DocumentSchemaState.Ready, null, null, null, XsdSchemaSet.Load(locations, resolver), resolver);
    }

    // Unavailable for a remote URI that no source has, Failed for a file that is a folder or does not exist; null when the URI may be loaded.
    private static DocumentSchema? Precheck(SchemaChoice choice, Uri uri, SchemaResolver resolver)
    {
        if (uri.Scheme is "http" or "https")
        {
            // The embedded documents are served (the settings schema, the meta-schemas, xml.xsd). Any other remote URI is not fetched.
            return resolver.TryLoadText(uri) is null ? Unavailable(choice, [SchemaUris.DocumentKey(uri)], resolver) : null;
        }

        if (uri.IsFile)
        {
            if (Directory.Exists(uri.LocalPath))
            {
                return Failed(choice, new CfgeditException("the file is a folder, not a schema") { Path = uri.AbsoluteUri });
            }

            if (!File.Exists(uri.LocalPath))
            {
                return Failed(choice, new CfgeditException("the file does not exist") { Path = uri.AbsoluteUri });
            }
        }

        return null;
    }

    /// <summary>
    /// Checks a document. Ready: the instance view is evaluated and the diagnostics placed on the tree; a format with no instance view has none.
    /// Failed: the failure is returned again. None and Unavailable: nothing is checked. A failure while checking (a lazy compile error, a schema
    /// limit) makes the state Failed, and the result carries it.
    /// </summary>
    /// <param name="document">The document to check.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public SchemaValidation Validate(ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (State == DocumentSchemaState.Failed)
        {
            return new SchemaValidation([], [], Failure);
        }

        if (State != DocumentSchemaState.Ready)
        {
            return new SchemaValidation([], [], null);
        }

        if (_xsd is not null)
        {
            return ValidateXml(document, _xsd);
        }

        if (_set is null)
        {
            return new SchemaValidation([], [], null);
        }

        InstanceViews views = InstanceView.Collect(document);
        List<SchemaWarning> warnings = ProblemWarnings(views, _set, Choice.Uri ?? throw new InvalidOperationException("A ready schema has a URI; this is a bug."));
        try
        {
            // Every root is checked on its own. The diagnostics come in document order: the roots are, and each root's are in its own order.
            var diagnostics = new List<SchemaDiagnostic>();
            foreach (InstanceRoot root in views.Roots)
            {
                (Instance checkedRoot, _) = WithoutReference(root);
                EvaluationResult result = JsonSchemaEvaluator.Evaluate(_set, checkedRoot);
                diagnostics.AddRange(SchemaDiagnostics.From(result, checkedRoot));
            }

            return new SchemaValidation(diagnostics, warnings, null);
        }
        catch (SchemaLimitException ex)
        {
            // A limit depends on the document as much as on the schema, so it fails this check only: the next document is checked again.
            return new SchemaValidation([], warnings, ex);
        }
        catch (CfgeditException ex)
        {
            return Stopped(ex, warnings);
        }
    }

    // An XML document checked against its XSD: the diagnostics are placed on the tree by XsdValidation. A failure makes the state Failed, as for JSON,
    // or Unavailable when it is a remote document that is not in the cache.
    private SchemaValidation ValidateXml(ConfigDocument document, XsdSchemaSet xsd)
    {
        try
        {
            return new SchemaValidation(XsdValidation.Validate(document, xsd), xsd.Warnings, null);
        }
        catch (CfgeditException ex)
        {
            return Stopped(ex, xsd.Warnings);
        }
    }

    // The state after a failure while checking. A remote document that the schema reaches (a $ref found during the check, an import) and that no source
    // has makes the schema Unavailable with that URI: it can be fetched, so it is not a failure. Anything else makes it Failed.
    private SchemaValidation Stopped(CfgeditException ex, IReadOnlyList<SchemaWarning> warnings)
    {
        if (MissingRemoteOf(_resolver, ex) is { } missing)
        {
            State = DocumentSchemaState.Unavailable;
            Message = NotInCache;
            Failure = null;
            MissingRemote = [missing];
            return new SchemaValidation([], warnings, null);
        }

        State = DocumentSchemaState.Failed;
        Message = MessageOf(ex);
        Failure = ex;
        return new SchemaValidation([], warnings, ex);
    }

    /// <summary>
    /// The guide of a document: what the schema says about a place in it (help, the children it suggests, the value an add inserts). Null
    /// unless the state is Ready and the document has exactly one root that can be viewed (a YAML stream with several documents has one guide
    /// per document: use <see cref="GuideFor"/>). The guide reads the document's current instance, so a guide is made again after each edit.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public SchemaGuide? Guide(ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (State != DocumentSchemaState.Ready || _set is null)
        {
            return null;
        }

        InstanceViews views = InstanceView.Collect(document);
        if (views.Roots.Count != 1 || views.Problems.Count != 0)
        {
            return null;
        }

        return GuideOf(_set, views.Roots[0]);
    }

    /// <summary>
    /// The XSD guide of an XML document: what the schema says about its places (the elements valid at an insert position, the attributes, the help
    /// and the skeletons). Null unless the state is Ready and the schema is an XSD. The guide reads the document's current tree, so a guide is made
    /// again after each edit.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public XmlSchemaGuide? XmlGuide(ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (State != DocumentSchemaState.Ready || _xsd is null)
        {
            return null;
        }

        return new XmlSchemaGuide(_xsd, document);
    }

    /// <summary>
    /// The guide of the root that holds a node, and the root value's path, which is the base that the pointers of that guide start below: a pointer
    /// for the node is its path below that base (<c>/Member(b)</c> below <c>/Item(1)/Item(0)</c> is <c>/b</c>). The root is the one whose
    /// <see cref="InstanceRoot.DocumentNode"/> is the node or one of its ancestors. A node that is the document's row, above the base, has the root
    /// pointer's own place: the caller treats a path that is not below the base as the root. Null unless the state is Ready and the node is in a root
    /// that can be viewed.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="node">The path of a node in the document tree.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public (SchemaGuide Guide, NodePath RootPath)? GuideFor(ConfigDocument document, NodePath node)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(node);
        if (State != DocumentSchemaState.Ready || _set is null)
        {
            return null;
        }

        foreach (InstanceRoot root in InstanceView.Roots(document))
        {
            if (IsWithin(node, root.DocumentNode))
            {
                return (GuideOf(_set, root), root.Root.Node!);
            }
        }

        return null;
    }

    private static bool IsWithin(NodePath node, NodePath ancestor)
    {
        return node.Count >= ancestor.Count && node.Prefix(ancestor.Count) == ancestor;
    }

    /// <summary>The warnings for the documents that could not be viewed, as schema warnings (the schema's URI, no position).</summary>
    private static List<SchemaWarning> ProblemWarnings(InstanceViews views, JsonSchemaSet set, Uri schemaUri)
    {
        var warnings = set.Warnings.ToList();
        foreach (string problem in views.Problems)
        {
            warnings.Add(new SchemaWarning(schemaUri, null, null, problem));
        }

        return warnings;
    }

    // The path of the first document's root row: the root of a JSON or TOML document, or of the first document of a YAML stream.
    private static readonly NodePath FirstDocumentRoot = NodePath.Empty.Append(new ItemStep(0));

    /// <summary>
    /// The root without its top-level <c>$schema</c> members whose value is a string, and the names that were taken out (<c>$schema</c>, or none).
    /// Such a member is the file's reference to its schema (the VS Code convention), not data, so a schema with <c>additionalProperties: false</c>
    /// does not report it. It applies to the first document of a YAML stream (the reference is read there), and to the root of a JSON or TOML
    /// document. A later YAML document's <c>$schema</c> is data, and nothing is taken out of it.
    /// </summary>
    private static (Instance Value, IReadOnlyCollection<string> ReferenceNames) WithoutReference(InstanceRoot root)
    {
        Instance value = root.Root;
        if (value.Kind != InstanceKind.Object
            || root.DocumentNode != FirstDocumentRoot
            || !value.Members.Any(member => member.Key == ReferenceName && member.Value.Kind == InstanceKind.String))
        {
            return (value, []);
        }

        List<InstanceMember> members = value.Members
            .Where(member => !(member.Key == ReferenceName && member.Value.Kind == InstanceKind.String))
            .ToList();
        return (Instance.CreateObject(members, value.Node, value.Start, value.End), [ReferenceName]);
    }

    // The member name of the reference to the schema, which WithoutReference takes out of a root.
    private const string ReferenceName = "$schema";

    /// <summary>The guide of a root, made from the root without its reference members, which the guide counts as present.</summary>
    /// <param name="set">The compiled schemas.</param>
    /// <param name="root">The root.</param>
    private static SchemaGuide GuideOf(JsonSchemaSet set, InstanceRoot root)
    {
        (Instance value, IReadOnlyCollection<string> references) = WithoutReference(root);
        return new SchemaGuide(set, value, references);
    }

    private static DocumentSchema Failed(SchemaChoice choice, CfgeditException failure) =>
        new(choice, DocumentSchemaState.Failed, null, MessageOf(failure), failure);

    private static DocumentSchema Unavailable(SchemaChoice choice, IReadOnlyList<Uri> missing, SchemaResolver? resolver) =>
        new(choice, DocumentSchemaState.Unavailable, null, NotInCache, null, resolver: resolver) { MissingRemote = missing };

    // The remote document that a failure is about, when the resolver has recorded it as missing (the failure's path is its URI). Null otherwise.
    private static Uri? MissingRemoteOf(SchemaResolver? resolver, CfgeditException failure) =>
        resolver?.MissingRemote.FirstOrDefault(missing => missing.AbsoluteUri == failure.Path);

    private static string MessageOf(CfgeditException failure) =>
        failure.Line is int line ? $"{failure.Message} at {line}:{failure.Column ?? 1}" : failure.Message;
}
