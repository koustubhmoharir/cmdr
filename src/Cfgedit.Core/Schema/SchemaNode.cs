using Cfgedit.Core.Schema.Keywords;

namespace Cfgedit.Core.Schema;

/// <summary>
/// A compiled schema place. Its keywords are compiled the first time it is evaluated, so a schema's unreached parts are never compiled.
/// A boolean schema has no keywords: its <see cref="Constant"/> decides.
/// </summary>
internal sealed class SchemaNode
{
    private readonly SchemaIndex _index;
    private IReadOnlyList<SchemaKeyword>? _keywords;
    private bool? _needsAnnotations;

    /// <summary>Creates the node. Nothing is compiled here.</summary>
    public SchemaNode(SchemaIndex index, SchemaLocation location)
    {
        _index = index;
        Location = location;
        if (location.Json.Kind == InstanceKind.Boolean)
        {
            Constant = location.Json.Boolean;
        }
    }

    /// <summary>The place this node compiles.</summary>
    public SchemaLocation Location { get; }

    /// <summary>For a boolean schema, its value. Null for an object schema.</summary>
    public bool? Constant { get; }

    /// <summary>The compiled keywords, in evaluation order. Compiling throws a <see cref="CfgeditException"/> for a malformed keyword.</summary>
    public IReadOnlyList<SchemaKeyword> Keywords => _keywords ??= SchemaCompiler.Compile(Location, _index);

    /// <summary>True when one of this node's keywords reads the annotations of its own value (an <c>unevaluated*</c> keyword).</summary>
    public bool NeedsAnnotations => _needsAnnotations ??= Keywords.Any(keyword => keyword.ReadsAnnotations);
}
