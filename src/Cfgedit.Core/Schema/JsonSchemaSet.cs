namespace Cfgedit.Core.Schema;

/// <summary>
/// A schema loaded from a root URI, with the documents it references. The schema is compiled lazily, when an instance first reaches a
/// part of it, so a malformed keyword that no instance reaches is not reported.
/// </summary>
public sealed class JsonSchemaSet
{
    private readonly SchemaIndex _index;
    private readonly SchemaLocation _root;

    private JsonSchemaSet(SchemaIndex index, SchemaLocation root)
    {
        _index = index;
        _root = root;
    }

    /// <summary>The dialect of the root document: its <c>$schema</c>, or <paramref name="defaultDialect"/> when it names none this build knows.</summary>
    public SchemaDialect Dialect => _root.Dialect;

    /// <summary>The URI of the root document.</summary>
    public Uri Root => _root.Document.Uri;

    /// <summary>
    /// The schema problems found so far that do not stop the schema from being used: a pattern that cannot be translated (its keyword is
    /// skipped), a <c>$schema</c> that no source has (the inherited dialect is used). Compilation is lazy, so a keyword's warning appears once
    /// its place has been evaluated: the list grows as instances are evaluated, and a <c>$schema</c> warning is there from the load.
    /// Each warning is listed once. It is a live view of the set's list, so read it after an evaluation to see what that evaluation reached.
    /// </summary>
    public IReadOnlyList<SchemaWarning> Warnings => _index.Warnings;

    /// <summary>
    /// Loads the root document through the resolver and prepares its set. Nothing else is loaded until a reference names it.
    /// </summary>
    /// <param name="root">The absolute URI of the root schema document.</param>
    /// <param name="resolver">Where documents come from.</param>
    /// <param name="defaultDialect">The dialect of a root that has no recognised <c>$schema</c>. A document with no recognised <c>$schema</c> that a reference
    /// reaches takes the root's dialect.</param>
    /// <returns>The set.</returns>
    /// <exception cref="CfgeditException">The root document is missing or does not parse, or its root value is not a schema.</exception>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="defaultDialect"/> is not a defined dialect.</exception>
    public static JsonSchemaSet Load(Uri root, SchemaResolver resolver, SchemaDialect defaultDialect = SchemaDialect.Draft7)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(resolver);
        if (!Enum.IsDefined(defaultDialect))
        {
            throw new ArgumentOutOfRangeException(nameof(defaultDialect), defaultDialect, "Not a defined dialect.");
        }

        SchemaDocument document = resolver.Load(root);
        var index = new SchemaIndex(resolver);
        SchemaLocation location = index.AddDocument(document, SchemaContext.Of(defaultDialect));
        SchemaDialect rootDialect = location.Dialect;
        if (document.Root.Kind != InstanceKind.Object
            && !(document.Root.Kind == InstanceKind.Boolean && rootDialect != SchemaDialect.Draft4))
        {
            (int line, int column) = document.PositionOf(document.Root.Start);
            throw new CfgeditException(rootDialect == SchemaDialect.Draft4
                ? "the schema must be an object (draft-04 has no boolean schemas)"
                : "the schema must be an object or a boolean")
            {
                Path = document.Uri.AbsoluteUri,
                Line = line,
                Column = column,
            };
        }

        return new JsonSchemaSet(index, location);
    }

    /// <summary>The compiled root node.</summary>
    internal SchemaNode RootNode() => _index.NodeAt(_root);

    /// <summary>The location of the root schema value.</summary>
    internal SchemaLocation RootLocation => _root;

    /// <summary>The compiled node of a location, created once.</summary>
    internal SchemaNode NodeAt(SchemaLocation location) => _index.NodeAt(location);

    /// <summary>The location of a subschema value inside <paramref name="parent"/> at an escaped pointer.</summary>
    internal SchemaLocation Child(SchemaLocation parent, string pointer, Instance json) => _index.Child(parent, pointer, json);

    /// <summary>The location a reference written at <paramref name="from"/> names. A reference that names nothing is a <see cref="CfgeditException"/>.</summary>
    internal SchemaLocation Resolve(SchemaLocation from, string reference, string keyword) => _index.Resolve(from, reference, keyword);
}
