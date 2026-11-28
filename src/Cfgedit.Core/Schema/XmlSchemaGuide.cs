using System.Xml;
using System.Xml.Schema;
using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>
/// What the XSD of an XML document says about a place in it: the elements valid at an insert position, the attributes an element may get, the help
/// of an element or an attribute, and the skeleton of an element to add. The answers come from .NET's validator, replayed along the document up
/// to the place (<see cref="XmlSchemaReplay"/>); they never throw for a document or a schema: a failure of the validator gives the empty answer.
/// </summary>
/// <remarks>
/// <para>
/// Required elements. An element particle is required at a position when its occurrence minimum is at least one and fewer earlier element
/// siblings match it than that minimum. A sibling matches a particle when its declaration is the particle's element or a member of its
/// substitution group. A wildcard (<c>xs:any</c>) is never required. A particle of a choice or of an <c>all</c> group is required when its own
/// minimum is at least one, so each alternative of a choice that must be used is marked; this is the rule's limit, since the choice is not
/// resolved. A position's minimum is that of the particle that names the element's substitution head when the head is expected there.
/// </para>
/// <para>
/// Prefixes. A name is written with the prefix the document has in scope for its namespace. The default namespace is written without a prefix.
/// When no prefix is in scope for a namespace, the name is the local name and <c>NeedsNamespace</c> is true: the namespace must be declared before
/// the name is written. An unprefixed name in the empty namespace under a non-empty default namespace is marked the same way (the default namespace
/// must be undeclared with <c>xmlns=""</c>).
/// </para>
/// <para>
/// Limit. An element that the content model does not allow at its place is rejected by the replay, so it has no declaration there: its help and
/// its attributes are empty. The elements that do fit the place are unaffected.
/// </para>
/// </remarks>
public sealed class XmlSchemaGuide
{
    // The walks up substitution groups and restriction chains stop here; a compiled schema has no cycle, the bound only keeps a bad one finite.
    private const int MaxChain = 64;

    private readonly XsdSchemaSet _schemas;
    private readonly ConfigDocument _document;
    private readonly XmlSchemaReplay _replay;

    internal XmlSchemaGuide(XsdSchemaSet schemas, ConfigDocument document)
    {
        _schemas = schemas;
        _document = document;
        _replay = new XmlSchemaReplay(schemas);
    }

    /// <summary>
    /// The elements the content model allows at an insert position of an element (or of the document), in the schema's order, with substitution
    /// group members listed and <c>xs:any</c> as a wildcard entry. Each has its help, with the position's occurrence constraints. Empty when the
    /// place does not exist, the position is not in a declared content, or the schema cannot be read.
    /// </summary>
    /// <param name="parent">The path of the element (or the document node, <see cref="NodePath.Empty"/>).</param>
    /// <param name="insertIndex">The index among the parent's children (in document order, text and comments included) where the element goes.</param>
    public IReadOnlyList<XmlElementSuggestion> Elements(NodePath parent, int insertIndex)
    {
        ArgumentNullException.ThrowIfNull(parent);
        try
        {
            DocNode? container = _document.Resolve(parent);
            if (container is null || insertIndex < 0 || insertIndex > container.Children.Count)
            {
                return [];
            }

            XmlSchemaReplay.Replayed? state = _replay.Enter(container, insertIndex);
            if (state is null)
            {
                return [];
            }

            return Suggest(state, Candidates(state, container.Kind == NodeKind.Document));
        }
        catch (Exception ex) when (IsSchemaFailure(ex))
        {
            return [];
        }
    }

    /// <summary>
    /// The attributes an element may get, minus those it has: required first, then the schema's order. <see cref="XmlAttributeSuggestions.OtherNames"/>
    /// is true when the element's attribute wildcard allows an undeclared attribute without a namespace. Empty when the element is not declared.
    /// </summary>
    /// <param name="element">The path of the element.</param>
    public XmlAttributeSuggestions Attributes(NodePath element)
    {
        ArgumentNullException.ThrowIfNull(element);
        try
        {
            DocNode? node = _document.Resolve(element);
            if (node is null || node.Kind != NodeKind.XmlElement || node.Parent is null)
            {
                return XmlAttributeSuggestions.Empty;
            }

            XmlSchemaReplay.Replayed? state = _replay.Enter(node.Parent, XmlSchemaReplay.ChildIndex(node.Parent, node));
            if (state is null || !state.OpenElement(node, out XmlSchemaReplay.OpenedElement? opened) || opened is null)
            {
                return XmlAttributeSuggestions.Empty;
            }

            XmlSchemaAttribute[] expected = state.ExpectedAttributes();
            state.EndStartTag();
            return AttributeChoices(opened, expected);
        }
        catch (Exception ex) when (IsSchemaFailure(ex))
        {
            return XmlAttributeSuggestions.Empty;
        }
    }

    /// <summary>
    /// The help of a part of an element: for its name, its end name, its text or its summary, the element declaration (with whether the position
    /// requires it); for an attribute's name or value, the attribute declaration. <see cref="SchemaHelp.Empty"/> when the schema does not declare
    /// it, or for any other part.
    /// </summary>
    /// <param name="node">The path of the element.</param>
    /// <param name="part">The part.</param>
    /// <param name="attributeIndex">The index of the attribute, for an attribute part; otherwise ignored.</param>
    public SchemaHelp Help(NodePath node, PartKind part, int attributeIndex)
    {
        ArgumentNullException.ThrowIfNull(node);
        try
        {
            DocNode? element = _document.Resolve(node);
            if (element is null || element.Kind != NodeKind.XmlElement || element.Parent is null)
            {
                return SchemaHelp.Empty;
            }

            return part switch
            {
                PartKind.ElementName or PartKind.EndName or PartKind.Text or PartKind.Summary => ElementHelp(element),
                PartKind.AttributeName or PartKind.AttributeValue => AttributeHelp(element, attributeIndex),
                _ => SchemaHelp.Empty,
            };
        }
        catch (Exception ex) when (IsSchemaFailure(ex))
        {
            return SchemaHelp.Empty;
        }
    }

    /// <summary>
    /// The skeleton of an element to add at a parent's insert position: its required attributes (fixed or default value, else the first
    /// enumeration value, else empty; an attribute in a namespace with no prefix in scope is left out), its text when its content is text
    /// (the default or fixed value, else empty), and its required children of the first branch of its content model, one level deep. Null when
    /// the suggestion is a wildcard or the parent does not exist.
    /// </summary>
    /// <param name="parent">The path of the element the new one goes into (or the document node).</param>
    /// <param name="element">A suggestion from <see cref="Elements"/>.</param>
    public XmlSkeleton? Skeleton(NodePath parent, XmlElementSuggestion element)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(element);
        try
        {
            if (element.Declaration is not { } declaration)
            {
                return null;
            }

            DocNode? container = _document.Resolve(parent);
            if (container is null)
            {
                return null;
            }

            return Build(declaration, ScopeOf(container), withChildren: true);
        }
        catch (Exception ex) when (IsSchemaFailure(ex))
        {
            return null;
        }
    }

    // A candidate element of a position: its declaration (null for a wildcard), the particle that gives its occurrence constraints (the
    // substitution head's particle for a member), and whether the position requires it.
    private sealed record Candidate(XmlSchemaElement? Declaration, XmlSchemaParticle Position, bool Required);

    // A name as it is written: the qualified name, the local name, the namespace, the prefix in scope (null when none is needed or none is in scope),
    // and whether the namespace needs a declaration.
    private sealed record XmlName(string Name, string Local, string Namespace, string? Prefix, bool NeedsNamespace);

    private static bool IsSchemaFailure(Exception ex) =>
        ex is InvalidOperationException or XmlSchemaException or XmlException or ArgumentException;

    private List<Candidate> Candidates(XmlSchemaReplay.Replayed state, bool documentLevel)
    {
        XmlSchemaParticle[] particles = state.ExpectedParticles();
        var byName = new Dictionary<XmlQualifiedName, XmlSchemaElement>();
        foreach (XmlSchemaElement element in particles.OfType<XmlSchemaElement>())
        {
            byName.TryAdd(NameOf(element), element);
        }

        var candidates = new List<Candidate>();
        var seen = new HashSet<XmlQualifiedName>();
        foreach (XmlSchemaParticle particle in particles)
        {
            if (particle is XmlSchemaAny)
            {
                candidates.Add(new Candidate(null, particle, false));
                continue;
            }

            if (particle is not XmlSchemaElement element || DeclarationOf(element) is not { } declaration)
            {
                continue;
            }

            if (declaration.IsAbstract || !seen.Add(declaration.QualifiedName))
            {
                continue;
            }

            XmlSchemaElement head = PositionOf(declaration, element, byName);
            bool required = !documentLevel
                && head.MinOccurs >= 1
                && CountMatches(state.Siblings, NameOf(head)) < head.MinOccurs;
            candidates.Add(new Candidate(declaration, head, required));
        }

        return candidates;
    }

    private IReadOnlyList<XmlElementSuggestion> Suggest(XmlSchemaReplay.Replayed state, List<Candidate> candidates)
    {
        var suggestions = new List<XmlElementSuggestion>(candidates.Count);
        foreach (Candidate candidate in candidates)
        {
            if (candidate.Declaration is not { } declaration)
            {
                suggestions.Add(new XmlElementSuggestion(string.Empty, string.Empty, string.Empty, null, false, false, true, XsdHelp.ForWildcard((XmlSchemaAny)candidate.Position)));
                continue;
            }

            XmlName name = Qualify(declaration.QualifiedName, state.ChildScope, attribute: false);
            suggestions.Add(new XmlElementSuggestion(
                name.Name,
                name.Local,
                name.Namespace,
                name.Prefix,
                name.NeedsNamespace,
                candidate.Required,
                false,
                XsdHelp.ForElement(declaration, candidate.Position, candidate.Required))
            {
                Declaration = declaration,
            });
        }

        return suggestions;
    }

    // The element of the position a declaration is expected at: the substitution head's particle when the head is expected too, else the particle.
    private XmlSchemaElement PositionOf(XmlSchemaElement declaration, XmlSchemaElement particle, Dictionary<XmlQualifiedName, XmlSchemaElement> byName)
    {
        XmlQualifiedName up = declaration.SubstitutionGroup;
        for (int depth = 0; depth < MaxChain && !up.IsEmpty; depth++)
        {
            if (byName.TryGetValue(up, out XmlSchemaElement? head))
            {
                return head;
            }

            up = GlobalElement(up)?.SubstitutionGroup ?? XmlQualifiedName.Empty;
        }

        return particle;
    }

    // The number of siblings that match a name: the element itself or a member of its substitution group.
    private int CountMatches(IReadOnlyList<XmlSchemaElement?> siblings, XmlQualifiedName name) =>
        siblings.Count(sibling => Substitutes(sibling, name));

    // True when the element is the name or a member of its substitution group (through any chain of substitution groups).
    private bool Substitutes(XmlSchemaElement? element, XmlQualifiedName head)
    {
        if (element is null)
        {
            return false;
        }

        XmlQualifiedName current = NameOf(element);
        for (int depth = 0; depth < MaxChain && !current.IsEmpty; depth++)
        {
            if (current.Equals(head))
            {
                return true;
            }

            XmlSchemaElement? declaration = GlobalElement(current);
            if (declaration is null)
            {
                return false;
            }

            current = declaration.SubstitutionGroup;
        }

        return false;
    }

    // The concrete (non-abstract) members of a substitution group, in name order.
    private IEnumerable<XmlSchemaElement> ConcreteMembers(XmlQualifiedName head) =>
        _schemas.Set.GlobalElements.Values
            .OfType<XmlSchemaElement>()
            .Where(element => !element.IsAbstract && Substitutes(element, head))
            .OrderBy(element => NameOf(element).ToString(), StringComparer.Ordinal);

    private XmlSchemaElement? GlobalElement(XmlQualifiedName name) =>
        name.IsEmpty ? null : _schemas.Set.GlobalElements[name] as XmlSchemaElement;

    // The declaration of a particle: the particle itself when it has a name (local or global), else the global element it references.
    private XmlSchemaElement? DeclarationOf(XmlSchemaElement particle) =>
        string.IsNullOrEmpty(particle.Name) ? GlobalElement(particle.RefName) : particle;

    private static XmlQualifiedName NameOf(XmlSchemaElement element) =>
        string.IsNullOrEmpty(element.Name) ? element.RefName : element.QualifiedName;

    private SchemaHelp ElementHelp(DocNode element)
    {
        XmlSchemaReplay.Replayed? state = _replay.Enter(element.Parent!, XmlSchemaReplay.ChildIndex(element.Parent!, element));
        if (state is null)
        {
            return SchemaHelp.Empty;
        }

        // The candidates are those at the position, before the element's own start is replayed.
        List<Candidate> candidates = Candidates(state, element.Parent!.Kind == NodeKind.Document);
        if (!state.OpenElement(element, out XmlSchemaReplay.OpenedElement? opened)
            || opened?.Info.SchemaElement is not { } declaration)
        {
            return SchemaHelp.Empty;
        }

        Candidate? candidate = candidates.FirstOrDefault(item => item.Declaration is { } candidateDeclaration
            && candidateDeclaration.QualifiedName.Equals(declaration.QualifiedName));
        return XsdHelp.ForElement(declaration, candidate?.Position, candidate?.Required ?? false);
    }

    private SchemaHelp AttributeHelp(DocNode element, int attributeIndex)
    {
        XmlSchemaReplay.Replayed? state = _replay.Enter(element.Parent!, XmlSchemaReplay.ChildIndex(element.Parent!, element));
        if (state is null || !state.OpenElement(element, out XmlSchemaReplay.OpenedElement? opened) || opened is null)
        {
            return SchemaHelp.Empty;
        }

        var check = opened.Attributes.FirstOrDefault(item => item.Attribute.Index == attributeIndex);
        if (check?.Info.SchemaAttribute is not { } declaration)
        {
            return SchemaHelp.Empty;
        }

        return XsdHelp.ForAttribute(declaration, declaration.Use == XmlSchemaUse.Required);
    }

    private XmlAttributeSuggestions AttributeChoices(XmlSchemaReplay.OpenedElement opened, XmlSchemaAttribute[] expected)
    {
        var present = opened.Attributes.Select(item => (item.Local, item.Namespace)).ToHashSet();
        var suggestions = new List<XmlAttributeSuggestion>();
        foreach (XmlSchemaAttribute attribute in expected)
        {
            XmlQualifiedName name = string.IsNullOrEmpty(attribute.Name) ? attribute.RefName : attribute.QualifiedName;
            if (name.IsEmpty || attribute.Use == XmlSchemaUse.Prohibited || present.Contains((name.Name, name.Namespace)))
            {
                continue;
            }

            XmlName written = Qualify(name, opened.Scope, attribute: true);
            bool required = attribute.Use == XmlSchemaUse.Required;
            suggestions.Add(new XmlAttributeSuggestion(
                written.Name,
                written.Local,
                written.Namespace,
                written.Prefix,
                written.NeedsNamespace,
                required,
                XsdHelp.ForAttribute(attribute, required)));
        }

        bool otherNames = AllowsUnlistedNames(opened.Info.SchemaType as XmlSchemaComplexType, opened.Info.SchemaElement?.QualifiedName.Namespace ?? string.Empty);
        return new XmlAttributeSuggestions(suggestions.OrderBy(item => !item.Required).ToList(), otherNames);
    }

    // An attribute wildcard allows an undeclared attribute without a namespace when its namespace constraint lists ##any, ##local, or
    // ##targetNamespace while the target namespace is empty. ##other excludes the unqualified attributes.
    private static bool AllowsUnlistedNames(XmlSchemaComplexType? type, string targetNamespace)
    {
        if (type?.AttributeWildcard is not { } wildcard)
        {
            return false;
        }

        string[] tokens = (wildcard.Namespace ?? "##any").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return tokens.Contains("##any")
            || tokens.Contains("##local")
            || (tokens.Contains("##targetNamespace") && targetNamespace.Length == 0);
    }

    // The name as the scope writes it. An unprefixed element is in the default namespace; an unprefixed attribute is in none, so it never needs a
    // prefix.
    private static XmlName Qualify(XmlQualifiedName name, XmlPrefixScope scope, bool attribute)
    {
        string ns = name.Namespace;
        bool unprefixed = attribute ? ns.Length == 0 : ns == scope.DefaultUri;
        if (unprefixed)
        {
            return new XmlName(name.Name, name.Name, ns, null, false);
        }

        string? prefix = scope.PrefixFor(ns);
        return prefix is null
            ? new XmlName(name.Name, name.Name, ns, null, true)
            : new XmlName(prefix + ":" + name.Name, name.Name, ns, prefix, false);
    }

    // The scope of a node: the bindings in scope at the node, with its own declarations. The document node has none.
    private static XmlPrefixScope ScopeOf(DocNode node) =>
        node.Kind == NodeKind.XmlElement && node.Parent is not null ? ScopeOf(node.Parent).With(node) : XmlPrefixScope.Empty;

    private XmlSkeleton Build(XmlSchemaElement declaration, XmlPrefixScope scope, bool withChildren)
    {
        XmlName name = Qualify(declaration.QualifiedName, scope, attribute: false);
        XmlSchemaType? type = declaration.ElementSchemaType;
        var attributes = new List<(string Name, string Value)>();
        if (type is XmlSchemaComplexType complex)
        {
            foreach (XmlSchemaAttribute attribute in complex.AttributeUses.Values.OfType<XmlSchemaAttribute>()
                .Where(item => item.Use == XmlSchemaUse.Required)
                .OrderBy(item => item.QualifiedName.Name, StringComparer.Ordinal))
            {
                XmlName attributeName = Qualify(attribute.QualifiedName, scope, attribute: true);
                if (!attributeName.NeedsNamespace)
                {
                    attributes.Add((attributeName.Name, ValueOf(attribute)));
                }
            }
        }

        var children = new List<XmlSkeleton>();
        if (withChildren
            && type is XmlSchemaComplexType content
            && content.ContentTypeParticle is { } particle
            && content.ContentType is XmlSchemaContentType.ElementOnly or XmlSchemaContentType.Mixed)
        {
            foreach (XmlSchemaElement child in RequiredChildren(particle))
            {
                children.Add(Build(child, scope, withChildren: false));
            }
        }

        return new XmlSkeleton(
            name.Name,
            name.Namespace,
            name.NeedsNamespace,
            attributes,
            TextOf(declaration, type),
            children);
    }

    private static string ValueOf(XmlSchemaAttribute attribute) =>
        XsdHelp.DefaultOf(attribute.DefaultValue, attribute.FixedValue)
        ?? XsdHelp.EnumerationValues(attribute.AttributeSchemaType).FirstOrDefault()
        ?? string.Empty;

    // The text of a text-only element: its default or fixed value, else empty. Null for any other content.
    private static string? TextOf(XmlSchemaElement declaration, XmlSchemaType? type)
    {
        bool textOnly = type is XmlSchemaSimpleType || type is XmlSchemaComplexType { ContentModel: XmlSchemaSimpleContent };
        return textOnly ? XsdHelp.DefaultOf(declaration.DefaultValue, declaration.FixedValue) ?? string.Empty : null;
    }

    // The elements a content model requires at its start, along its first branch: a required element; a required sequence or all group's
    // required items; a required choice's first alternative; a required group reference's group. A substitution head that is abstract gives its
    // first concrete member.
    private List<XmlSchemaElement> RequiredChildren(XmlSchemaParticle particle)
    {
        var children = new List<XmlSchemaElement>();
        CollectRequired(particle, children);
        return children;
    }

    private void CollectRequired(XmlSchemaParticle particle, List<XmlSchemaElement> into)
    {
        if (particle.MinOccurs < 1)
        {
            return;
        }

        switch (particle)
        {
            case XmlSchemaElement element when DeclarationOf(element) is { } declaration:
                XmlSchemaElement? concrete = declaration.IsAbstract ? ConcreteMembers(declaration.QualifiedName).FirstOrDefault() : declaration;
                if (concrete is not null)
                {
                    into.Add(concrete);
                }

                return;
            case XmlSchemaSequence sequence:
                foreach (XmlSchemaParticle item in sequence.Items.OfType<XmlSchemaParticle>())
                {
                    CollectRequired(item, into);
                }

                return;
            case XmlSchemaAll all:
                foreach (XmlSchemaParticle item in all.Items.OfType<XmlSchemaParticle>())
                {
                    CollectRequired(item, into);
                }

                return;
            case XmlSchemaChoice choice:
                if (choice.Items.OfType<XmlSchemaParticle>().FirstOrDefault() is { } first)
                {
                    CollectRequired(first, into);
                }

                return;
            case XmlSchemaGroupRef group when group.Particle is { } groupParticle:
                CollectRequired(groupParticle, into);
                return;
        }
    }
}
