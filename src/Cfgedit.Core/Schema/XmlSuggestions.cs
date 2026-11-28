using System.Xml.Schema;

namespace Cfgedit.Core.Schema;

/// <summary>
/// An element the schema allows at an insert position. <see cref="Name"/> is the qualified name to write: the local name with the prefix the
/// document has in scope for the namespace (none for the default namespace). When no prefix is in scope for a namespace the name is the local
/// name, <see cref="Prefix"/> is null and <see cref="NeedsNamespace"/> is true: the namespace must be declared before the name is written.
/// </summary>
/// <param name="Name">The qualified name to write, or empty for a wildcard.</param>
/// <param name="LocalName">The local name, or empty for a wildcard.</param>
/// <param name="NamespaceUri">The namespace of the element, empty for none.</param>
/// <param name="Prefix">The prefix in scope for the namespace, or null.</param>
/// <param name="NeedsNamespace">True when the namespace has no prefix in scope (or, for the empty namespace, the default namespace is not empty).</param>
/// <param name="Required">True when the position requires the element: the rule is in the remarks of <see cref="XmlSchemaGuide"/>.</param>
/// <param name="Wildcard">True for an <c>xs:any</c> particle: any element the wildcard's namespace constraint allows.</param>
/// <param name="Help">The help for the element declaration, with the occurrence constraints of the position.</param>
public sealed record XmlElementSuggestion(
    string Name,
    string LocalName,
    string NamespaceUri,
    string? Prefix,
    bool NeedsNamespace,
    bool Required,
    bool Wildcard,
    SchemaHelp Help)
{
    /// <summary>The element declaration, or null for a wildcard. Used by <see cref="XmlSchemaGuide.Skeleton"/>.</summary>
    internal XmlSchemaElement? Declaration { get; init; }
}

/// <summary>
/// An attribute the schema allows on an element that does not have it yet. The naming rules are those of <see cref="XmlElementSuggestion"/>; an
/// unprefixed attribute is in no namespace, so it never needs one.
/// </summary>
/// <param name="Name">The qualified name to write.</param>
/// <param name="LocalName">The local name.</param>
/// <param name="NamespaceUri">The namespace of the attribute, empty for none.</param>
/// <param name="Prefix">The prefix in scope for the namespace, or null.</param>
/// <param name="NeedsNamespace">True when the namespace has no prefix in scope.</param>
/// <param name="Required">True when the attribute's use is required.</param>
/// <param name="Help">The help for the attribute declaration.</param>
public sealed record XmlAttributeSuggestion(
    string Name,
    string LocalName,
    string NamespaceUri,
    string? Prefix,
    bool NeedsNamespace,
    bool Required,
    SchemaHelp Help);

/// <summary>
/// The attributes an element may get: the declared ones it does not have, required ones first, then the schema's order.
/// </summary>
/// <param name="Suggestions">The attributes to offer.</param>
/// <param name="OtherNames">True when the element's attribute wildcard (<c>xs:anyAttribute</c>) allows an attribute without a namespace that is not declared.</param>
public sealed record XmlAttributeSuggestions(IReadOnlyList<XmlAttributeSuggestion> Suggestions, bool OtherNames)
{
    /// <summary>No suggestions: the answer for a place that is not an element, that does not exist, or that the schema does not declare.</summary>
    public static XmlAttributeSuggestions Empty { get; } = new([], false);
}

/// <summary>
/// The value an add of an element inserts. <see cref="Name"/> and <see cref="NamespaceUri"/> are as <see cref="XmlElementSuggestion"/> gives them;
/// <see cref="Attributes"/> are the required attributes as (qualified name, value) pairs; <see cref="Text"/> is the text of a text-only element
/// (its default or fixed value, else empty), or null for an element whose content is not text; <see cref="Children"/> are the required children
/// of the first branch of the content model, one level deep (they have no children of their own).
/// </summary>
/// <param name="Name">The qualified name to write.</param>
/// <param name="NamespaceUri">The namespace of the element, empty for none.</param>
/// <param name="NeedsNamespace">True when the namespace has no prefix in scope.</param>
/// <param name="Attributes">The required attributes, in name order. A required attribute in a namespace with no prefix in scope is left out.</param>
/// <param name="Text">The text, or null when the content is not text.</param>
/// <param name="Children">The required children.</param>
public sealed record XmlSkeleton(
    string Name,
    string NamespaceUri,
    bool NeedsNamespace,
    IReadOnlyList<(string Name, string Value)> Attributes,
    string? Text,
    IReadOnlyList<XmlSkeleton> Children);
