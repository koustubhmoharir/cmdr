namespace Cfgedit.Core.Schema;

/// <summary>A member an object may get: a name the schema's <c>properties</c> lists and the object does not have yet.</summary>
/// <param name="Name">The member name.</param>
/// <param name="Help">The help for the member, as <see cref="SchemaGuide.Help"/> gives it for that place.</param>
/// <param name="Required">True when the object's schema requires the name.</param>
public sealed record Suggestion(string Name, SchemaHelp Help, bool Required);

/// <summary>One branch of the <c>anyOf</c> or <c>oneOf</c> that an array's item may match.</summary>
/// <param name="Title">The branch's <c>title</c>, or <c>variant n</c> (n counted from 1) when it has none.</param>
/// <param name="Help">The help for an item of this variant.</param>
/// <param name="Required">The names the variant requires of an object item.</param>
public sealed record ArrayVariant(string Title, SchemaHelp Help, IReadOnlyList<string> Required);

/// <summary>
/// What the schema suggests inside a container. For an object: the members it may get, the required names it lacks, and whether names beyond
/// the schema's are allowed. For an array: the help of a new item at the end, and the variants of that item. Empty for any other value, and for
/// a place that does not exist.
/// </summary>
/// <param name="Suggestions">The members to offer, required first, then the schema's order, deprecated last. Names the object has are left out.</param>
/// <param name="MissingRequired">The required names the object does not have (including those the schema does not list in <c>properties</c>).</param>
/// <param name="OtherNames">True unless an applicable schema has <c>additionalProperties</c> or <c>unevaluatedProperties</c> false and no <c>patternProperties</c>.</param>
/// <param name="Item">For an array: the help of a new item at the end. Null for an object.</param>
/// <param name="Variants">For an array whose item schema has an <c>anyOf</c> or <c>oneOf</c>: one per branch, in schema order.</param>
public sealed record ChildSuggestions(
    IReadOnlyList<Suggestion> Suggestions,
    IReadOnlyList<string> MissingRequired,
    bool OtherNames,
    SchemaHelp? Item,
    IReadOnlyList<ArrayVariant> Variants)
{
    /// <summary>No suggestions: the answer for a place that is not a container, that does not exist, or whose schema cannot be read.</summary>
    public static ChildSuggestions Empty { get; } = new([], [], false, null, []);
}
