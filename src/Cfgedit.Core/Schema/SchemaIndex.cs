using System.Globalization;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The places of one <see cref="JsonSchemaSet"/>: every document it has loaded, the resources (<c>$id</c>, or <c>id</c> in draft-04) and
/// anchors each one declares, and the compiled node of each place reached. Documents are loaded through the resolver when a reference
/// first names them, and walked once, when they are loaded. Each resource has a dialect and vocabularies: its own <c>$schema</c>
/// decides them (a meta-schema this build does not know is loaded, and its <c>$vocabulary</c> decides the vocabularies), else the
/// resource it is in.
/// </summary>
internal sealed class SchemaIndex
{
    // The subschema keywords the walk descends through, per family. The walk finds identifiers and anchors; it is not evaluation.
    private static readonly string[] LegacyMapKeywords = ["properties", "patternProperties", "definitions", "dependencies"];
    private static readonly string[] LegacySingleKeywords =
        ["items", "additionalItems", "additionalProperties", "contains", "propertyNames", "not", "if", "then", "else"];
    private static readonly string[] LegacyListKeywords = ["allOf", "anyOf", "oneOf", "items"];
    private static readonly string[] ModernMapKeywords = ["properties", "patternProperties", "$defs", "definitions", "dependentSchemas"];
    private static readonly string[] ModernSingleKeywords =
    [
        "items", "additionalItems", "additionalProperties", "contains", "propertyNames", "not", "if", "then", "else",
        "unevaluatedItems", "unevaluatedProperties",
    ];
    private static readonly string[] ModernListKeywords = ["allOf", "anyOf", "oneOf", "items", "prefixItems"];

    private readonly SchemaResolver _resolver;
    private readonly Dictionary<string, SchemaDocument> _documents = [];
    private readonly Dictionary<string, SchemaLocation> _resources = [];
    private readonly Dictionary<string, SchemaLocation> _anchors = [];
    private readonly Dictionary<string, SchemaLocation> _dynamicAnchors = [];
    private readonly Dictionary<(string Document, string Pointer), SchemaNode> _nodes = [];
    private readonly List<SchemaWarning> _warnings = [];
    private readonly HashSet<string> _warningKeys = [];
    private SchemaContext _rootContext;

    /// <summary>Creates the index. Documents are added with <see cref="AddDocument"/>, the root first.</summary>
    public SchemaIndex(SchemaResolver resolver)
    {
        _resolver = resolver;
    }

    /// <summary>
    /// The warnings found so far, in the order they were found. A keyword's warning is found when its place is compiled, which is lazy, so
    /// this list grows as the schema is evaluated. A <c>$schema</c> warning is found when its resource is registered, at load.
    /// </summary>
    public IReadOnlyList<SchemaWarning> Warnings => _warnings;

    /// <summary>Adds a warning. The same warning (same location and message) is added once, however often its place is reached.</summary>
    public void AddWarning(SchemaWarning warning)
    {
        if (_warningKeys.Add(warning.Location.AbsoluteUri + "\n" + warning.Message))
        {
            _warnings.Add(warning);
        }
    }

    /// <summary>
    /// Adds a document that is not yet in the index, registers its resources and anchors, and returns its root location. The first document
    /// added is the root; the others take the root's context when they have no <c>$schema</c> of their own.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="inherited">The context a document without a recognised <c>$schema</c> takes: the default for the root.</param>
    public SchemaLocation AddDocument(SchemaDocument document, SchemaContext inherited)
    {
        string key = document.Uri.AbsoluteUri;
        _documents.Add(key, document);
        SchemaLocation root = Locate(document, "", document.Root, document.Uri, inherited, documentRoot: true);
        if (_documents.Count == 1)
        {
            _rootContext = root.Context;
        }

        _resources.TryAdd(key, root);
        Register(root);
        return root;
    }

    /// <summary>The compiled node for a location, created once. Its keywords are compiled when it is first evaluated.</summary>
    public SchemaNode NodeAt(SchemaLocation location)
    {
        var key = (location.Document.Uri.AbsoluteUri, location.Pointer);
        if (_nodes.TryGetValue(key, out SchemaNode? node))
        {
            return node;
        }

        node = new SchemaNode(this, location);
        _nodes.Add(key, node);
        return node;
    }

    /// <summary>The location of a value inside <paramref name="parent"/>. Its own identifier, and its <c>$schema</c> when it is a resource, may change what is in force.</summary>
    public SchemaLocation Child(SchemaLocation parent, string pointer, Instance json) =>
        Locate(parent.Document, pointer, json, parent.BaseUri, parent.Context, documentRoot: false);

    /// <summary>
    /// The location of the anchor <paramref name="name"/> declared with <c>$dynamicAnchor</c> in the resource with this base URI, or null.
    /// </summary>
    public SchemaLocation? DynamicAnchor(Uri baseUri, string name) =>
        _dynamicAnchors.TryGetValue(baseUri.AbsoluteUri + "#" + name, out SchemaLocation? location) ? location : null;

    /// <summary>The root location of the resource with this base URI, or null when no resource has it.</summary>
    public SchemaLocation? ResourceRoot(Uri baseUri) =>
        _resources.TryGetValue(baseUri.AbsoluteUri, out SchemaLocation? location) ? location : null;

    /// <summary>
    /// Resolves a reference (a <c>$ref</c>, <c>$dynamicRef</c> or <c>$recursiveRef</c> value, named by <paramref name="keyword"/>) written at
    /// <paramref name="from"/> to the location it names. A reference to a document that no source has is a <see cref="CfgeditException"/>
    /// from the resolver.
    /// </summary>
    public SchemaLocation Resolve(SchemaLocation from, string reference, string keyword = "$ref")
    {
        if (!Uri.TryCreate(from.BaseUri, reference, out Uri? target) || !target.IsAbsoluteUri)
        {
            throw SchemaFailure.At(from.Document, from.Json, keyword, $"'{reference}' is not a valid reference");
        }

        string key = SchemaUris.DocumentKey(target).AbsoluteUri;
        SchemaLocation resource = FindResource(key);
        string fragment = target.Fragment;
        string body = fragment.Length > 1 ? fragment[1..] : "";
        if (body.Length == 0)
        {
            return resource;
        }

        if (body[0] == '/')
        {
            if (!SchemaPointer.TryParseFragment(body, out List<string> tokens))
            {
                throw new CfgeditException($"not a JSON pointer: {target.AbsoluteUri}") { Path = target.AbsoluteUri };
            }

            SchemaLocation current = resource;
            foreach (string token in tokens)
            {
                Instance? next = ChildValue(current.Json, token);
                if (next is null)
                {
                    throw SchemaFailure.NotFound(target.AbsoluteUri);
                }

                current = Child(current, SchemaPointer.Append(current.Pointer, token), next);
            }

            return current;
        }

        string name = Uri.UnescapeDataString(body);
        if (_anchors.TryGetValue(key + "#" + name, out SchemaLocation? anchor))
        {
            return anchor;
        }

        throw SchemaFailure.NotFound(target.AbsoluteUri);
    }

    // The resource with this URI (without a fragment). Its document is loaded through the resolver when no loaded document declares it.
    private SchemaLocation FindResource(string key)
    {
        if (_resources.TryGetValue(key, out SchemaLocation? location))
        {
            return location;
        }

        if (!_documents.ContainsKey(key))
        {
            SchemaDocument document = _resolver.Load(new Uri(key, UriKind.Absolute));
            if (!_documents.ContainsKey(document.Uri.AbsoluteUri))
            {
                AddDocument(document, _rootContext);
            }
        }

        if (_resources.TryGetValue(key, out location))
        {
            return location;
        }

        throw new CfgeditException($"schema not found: {key}") { Path = key };
    }

    // Builds a location. A document root takes the context its $schema names; so does a nested resource (an identifier) in a 2019-09 or 2020-12 resource.
    // The base URI is the identifier resolved against the base in force.
    private SchemaLocation Locate(SchemaDocument document, string pointer, Instance json, Uri baseUri, SchemaContext inherited, bool documentRoot)
    {
        SchemaContext context = inherited;
        if (json.Kind == InstanceKind.Object && (documentRoot || (inherited.IsModern && IdOf(json, inherited.Dialect) is not null)))
        {
            context = ContextFor(document, pointer, json, inherited);
        }

        string? id = IdOf(json, context.Dialect);
        if (id is not null)
        {
            // From 2019-09 an identifier names a resource, so a non-empty fragment in it is not allowed ("#" alone is).
            int hash = id.IndexOf('#', StringComparison.Ordinal);
            if (IsModern(context.Dialect) && hash >= 0 && hash != id.Length - 1)
            {
                throw SchemaFailure.At(document, json, IdKeyword(context.Dialect), $"'{id}' must not have a non-empty fragment");
            }

            if (!Uri.TryCreate(baseUri, id, out Uri? resolved) || !resolved.IsAbsoluteUri)
            {
                throw SchemaFailure.At(document, json, IdKeyword(context.Dialect), $"'{id}' is not a valid identifier");
            }

            baseUri = SchemaUris.DocumentKey(resolved);
        }

        return new SchemaLocation(document, pointer, json, baseUri, context);
    }

    // The context a $schema names. A built-in meta-schema is its dialect with every vocabulary. Another one is loaded, when a source has it;
    // when none has, the inherited context is used, with a warning, as it is for a $schema that names nothing this build knows.
    private SchemaContext ContextFor(SchemaDocument document, string pointer, Instance json, SchemaContext inherited)
    {
        if (!json.TryGetMember("$schema", out Instance? value) || value.Kind != InstanceKind.String)
        {
            return inherited;
        }

        string text = value.String!;
        if (SchemaDialects.TryFromSchemaUri(text, out SchemaDialect known))
        {
            return SchemaContext.Of(known);
        }

        SchemaDocument? meta = null;
        if (Uri.TryCreate(document.Uri, text, out Uri? metaUri) && metaUri.IsAbsoluteUri)
        {
            meta = _resolver.TryLoad(metaUri);
        }

        if (meta is null)
        {
            AddWarning(SchemaFailure.Warning(
                document,
                pointer,
                json,
                "$schema",
                $"\"{text}\" names no meta-schema that any source has, so the inherited dialect is used"));
            return inherited;
        }

        return MetaContext(meta, inherited);
    }

    // The context of a loaded meta-schema: its own $schema decides the dialect (the inherited one when it names none this build knows),
    // and in 2019-09 and later its $vocabulary decides the vocabularies. A vocabulary that is required and not recognised is an error.
    private static SchemaContext MetaContext(SchemaDocument meta, SchemaContext inherited)
    {
        SchemaDialect dialect = inherited.Dialect;
        if (meta.Root.TryGetMember("$schema", out Instance? schema)
            && schema.Kind == InstanceKind.String
            && SchemaDialects.TryFromSchemaUri(schema.String!, out SchemaDialect own))
        {
            dialect = own;
        }

        if (dialect is not (SchemaDialect.Draft201909 or SchemaDialect.Draft202012)
            || !meta.Root.TryGetMember("$vocabulary", out Instance? vocabulary)
            || vocabulary.Kind != InstanceKind.Object)
        {
            return SchemaContext.Of(dialect);
        }

        Vocabularies active = Vocabularies.Core;
        foreach (InstanceMember member in vocabulary.Members)
        {
            if (member.Value.Kind != InstanceKind.Boolean)
            {
                throw VocabularyFailure(meta, member, "must be a boolean");
            }

            if (VocabularyUris.TryGetFlag(dialect, member.Key, out Vocabularies flag))
            {
                // A meta-schema that lists format-assertion gets its assertions whatever the boolean says. The boolean only tells an
                // implementation that does not know the vocabulary whether it may ignore the schema, and the suite's format-assertion-false
                // meta-schema expects the assertion.
                if (member.Value.Boolean || flag == Vocabularies.FormatAssertion)
                {
                    active |= flag;
                }
            }
            else if (member.Value.Boolean)
            {
                throw VocabularyFailure(meta, member, "requires a vocabulary that cfgedit does not support");
            }
        }

        return new SchemaContext(dialect, active);
    }

    private static CfgeditException VocabularyFailure(SchemaDocument meta, InstanceMember member, string message)
    {
        (int line, int column) = meta.PositionOf(member.KeyStart);
        return new CfgeditException($"$vocabulary '{member.Key}' {message}")
        {
            Path = meta.Uri.AbsoluteUri,
            Line = line,
            Column = column,
        };
    }

    // Registers the resources and anchors declared at or below a location. A reference object (draft-04 to draft-07) is opaque.
    private void Register(SchemaLocation location)
    {
        Instance json = location.Json;
        SchemaDialect dialect = location.Dialect;
        if (json.Kind != InstanceKind.Object || IsOpaque(json, dialect))
        {
            return;
        }

        bool modern = IsModern(dialect);
        if (json.TryGetMember(IdKeyword(dialect), out Instance? idValue) && idValue.Kind == InstanceKind.String)
        {
            string id = idValue.String!;
            if (!id.StartsWith('#'))
            {
                _resources.TryAdd(location.BaseUri.AbsoluteUri, location);
            }
            else if (!modern && id.Length > 1)
            {
                _anchors.TryAdd(location.BaseUri.AbsoluteUri + "#" + Uri.UnescapeDataString(id[1..]), location);
            }
        }

        if (modern)
        {
            if (json.TryGetMember("$anchor", out Instance? anchor) && anchor.Kind == InstanceKind.String)
            {
                _anchors.TryAdd(location.BaseUri.AbsoluteUri + "#" + anchor.String, location);
            }

            if (dialect == SchemaDialect.Draft202012
                && json.TryGetMember("$dynamicAnchor", out Instance? dynamicAnchor)
                && dynamicAnchor.Kind == InstanceKind.String)
            {
                string key = location.BaseUri.AbsoluteUri + "#" + dynamicAnchor.String;
                _anchors.TryAdd(key, location);
                _dynamicAnchors.TryAdd(key, location);
            }
        }

        string[] mapKeywords = modern ? ModernMapKeywords : LegacyMapKeywords;
        string[] singleKeywords = modern ? ModernSingleKeywords : LegacySingleKeywords;
        string[] listKeywords = modern ? ModernListKeywords : LegacyListKeywords;

        foreach (string keyword in mapKeywords)
        {
            if (json.TryGetMember(keyword, out Instance? map) && map.Kind == InstanceKind.Object)
            {
                foreach (string key in map.Keys)
                {
                    if (map.TryGetMember(key, out Instance? value))
                    {
                        WalkChild(location, SchemaPointer.Append(SchemaPointer.Append(location.Pointer, keyword), key), value);
                    }
                }
            }
        }

        foreach (string keyword in singleKeywords)
        {
            if (json.TryGetMember(keyword, out Instance? value))
            {
                WalkChild(location, SchemaPointer.Append(location.Pointer, keyword), value);
            }
        }

        foreach (string keyword in listKeywords)
        {
            if (json.TryGetMember(keyword, out Instance? list) && list.Kind == InstanceKind.Array)
            {
                for (int index = 0; index < list.Items.Count; index++)
                {
                    WalkChild(location, SchemaPointer.Append(SchemaPointer.Append(location.Pointer, keyword), index), list.Items[index]);
                }
            }
        }
    }

    private void WalkChild(SchemaLocation parent, string pointer, Instance value)
    {
        if (value.Kind == InstanceKind.Object)
        {
            Register(Child(parent, pointer, value));
        }
    }

    // The identifier of an object that changes the base URI: a non-fragment $id (or id in draft-04). A fragment-only identifier names an anchor
    // in draft-04 to draft-07 and nothing in 2019-09 and later, so it is not returned here.
    private static string? IdOf(Instance json, SchemaDialect dialect)
    {
        if (json.Kind != InstanceKind.Object || IsOpaque(json, dialect))
        {
            return null;
        }

        if (!json.TryGetMember(IdKeyword(dialect), out Instance? value) || value.Kind != InstanceKind.String)
        {
            return null;
        }

        return value.String!.StartsWith('#') ? null : value.String;
    }

    private static string IdKeyword(SchemaDialect dialect) => dialect == SchemaDialect.Draft4 ? "id" : "$id";

    private static bool IsModern(SchemaDialect dialect) => dialect is SchemaDialect.Draft201909 or SchemaDialect.Draft202012;

    // In draft-04 to draft-07 a $ref replaces its siblings, so an object with one is opaque: its id and keywords are not walked.
    private static bool IsOpaque(Instance json, SchemaDialect dialect) =>
        !IsModern(dialect)
        && json.Kind == InstanceKind.Object
        && json.TryGetMember("$ref", out _);

    private static Instance? ChildValue(Instance json, string token)
    {
        if (json.Kind == InstanceKind.Object)
        {
            return json.TryGetMember(token, out Instance? value) ? value : null;
        }

        if (json.Kind == InstanceKind.Array
            && int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
            && index >= 0
            && index < json.Items.Count)
        {
            return json.Items[index];
        }

        return null;
    }
}
