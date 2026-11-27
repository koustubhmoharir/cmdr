using System.Globalization;

namespace Cfgedit.Core.Schema.Keywords;

/// <summary>Compiles one keyword's value. Returns null when the keyword has no effect for that value (a <c>true</c> additionalProperties).</summary>
internal delegate SchemaKeyword? KeywordFactory(CompileContext context, Instance value);

/// <summary>
/// The state of one node's compilation: the place being compiled, and what earlier keywords of the same object leave for later ones
/// (the property names and patterns that <c>additionalProperties</c> excludes, the length of an <c>items</c> array).
/// </summary>
internal sealed class CompileContext
{
    /// <summary>Creates the context for the object at <paramref name="location"/>.</summary>
    public CompileContext(SchemaIndex index, SchemaLocation location)
    {
        Index = index;
        Location = location;
    }

    /// <summary>The index that creates subschema nodes and resolves references.</summary>
    public SchemaIndex Index { get; }

    /// <summary>The schema object being compiled.</summary>
    public SchemaLocation Location { get; }

    /// <summary>The dialect of the object's resource.</summary>
    public SchemaDialect Dialect => Location.Dialect;

    /// <summary>True for 2019-09 and 2020-12, whose keyword rules differ from draft-04 to draft-07 for the boolean and tuple forms.</summary>
    public bool IsModern => Dialect is SchemaDialect.Draft201909 or SchemaDialect.Draft202012;

    /// <summary>The schema object's JSON.</summary>
    public Instance Schema => Location.Json;

    /// <summary>The names of <c>properties</c>, which <c>additionalProperties</c> does not apply to.</summary>
    public HashSet<string> PropertyNames { get; } = new(StringComparer.Ordinal);

    /// <summary>The patterns of <c>patternProperties</c>, which <c>additionalProperties</c> does not apply to.</summary>
    public List<EcmaRegex> PatternProperties { get; } = [];

    /// <summary>The length of <c>items</c> when it is an array, or -1 when it is absent or a single schema.</summary>
    public int TupleLength { get; set; } = -1;

    /// <summary>
    /// True when a pattern of <c>patternProperties</c> cannot be translated. The names it covers are then unknown, so
    /// <c>additionalProperties</c> is skipped with a warning.
    /// </summary>
    public bool PatternPropertiesUntranslatable { get; set; }

    /// <summary>The error for a bad value of <paramref name="keyword"/> in this schema object.</summary>
    public CfgeditException Error(string keyword, string message) => SchemaFailure.At(Location.Document, Schema, keyword, message);

    /// <summary>Adds a schema warning about <paramref name="keyword"/> in this schema object. Compilation goes on.</summary>
    public void Warn(string keyword, string message) =>
        Index.AddWarning(SchemaFailure.Warning(Location.Document, Location.Pointer, Schema, keyword, message));

    /// <summary>
    /// The subschema at <paramref name="keyword"/> (then <paramref name="tokens"/>) with the given value. A boolean is a schema in draft-06
    /// and later; in draft-04 it is an error.
    /// </summary>
    public SchemaNode Subschema(string keyword, Instance value, params string[] tokens)
    {
        if (value.Kind != InstanceKind.Object && !(value.Kind == InstanceKind.Boolean && Dialect != SchemaDialect.Draft4))
        {
            throw Error(keyword, Dialect == SchemaDialect.Draft4 ? "must be an object (draft-04 has no boolean schemas)" : "must be a schema");
        }

        string pointer = SchemaPointer.Append(Location.Pointer, keyword);
        foreach (string token in tokens)
        {
            pointer = SchemaPointer.Append(pointer, token);
        }

        return Index.NodeAt(Index.Child(Location, pointer, value));
    }

    /// <summary>The subschemas of a non-empty array at <paramref name="keyword"/>.</summary>
    public SchemaNode[] Subschemas(string keyword, Instance value)
    {
        if (value.Kind != InstanceKind.Array || value.Items.Count == 0)
        {
            throw Error(keyword, "must be a non-empty array of schemas");
        }

        var nodes = new SchemaNode[value.Items.Count];
        for (int index = 0; index < nodes.Length; index++)
        {
            nodes[index] = Subschema(keyword, value.Items[index], index.ToString(CultureInfo.InvariantCulture));
        }

        return nodes;
    }
}
