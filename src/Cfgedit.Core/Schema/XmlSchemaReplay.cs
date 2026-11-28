using System.Xml;
using System.Xml.Schema;
using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The namespace bindings in scope at a point of an XML document: the prefixes that the element and its ancestors declare with <c>xmlns</c>
/// and <c>xmlns:p</c>. The default namespace is bound to the empty prefix. An unbound prefix has no entry.
/// </summary>
internal sealed class XmlPrefixScope
{
    /// <summary>The namespace of the <c>xml</c> prefix, which is always in scope.</summary>
    public const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

    /// <summary>The namespace of the <c>xsi</c> attributes (<c>xsi:type</c>, <c>xsi:nil</c>, the schema locations).</summary>
    public const string XsiNamespace = "http://www.w3.org/2001/XMLSchema-instance";

    /// <summary>No bindings: the scope above the document's root.</summary>
    public static readonly XmlPrefixScope Empty = new(new Dictionary<string, string>(StringComparer.Ordinal));

    private readonly Dictionary<string, string> _bindings;

    private XmlPrefixScope(Dictionary<string, string> bindings)
    {
        _bindings = bindings;
    }

    /// <summary>This scope with the element's own declarations added. The element's children are in the result's scope.</summary>
    /// <param name="element">An element node.</param>
    public XmlPrefixScope With(DocNode element)
    {
        var bindings = new Dictionary<string, string>(_bindings, StringComparer.Ordinal);
        foreach (XmlAttributeValue attribute in XmlAttributeValue.Of(element))
        {
            if (attribute.Name == "xmlns")
            {
                bindings[string.Empty] = attribute.Value;
            }
            else if (attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal))
            {
                bindings[attribute.Name["xmlns:".Length..]] = attribute.Value;
            }
        }

        return new XmlPrefixScope(bindings);
    }

    /// <summary>The namespace a prefix is bound to: the empty string for the default namespace when none is declared, null for an unbound prefix.</summary>
    /// <param name="prefix">The prefix, empty for the default namespace.</param>
    public string? UriOf(string prefix)
    {
        if (prefix == "xml")
        {
            return XmlNamespace;
        }

        if (_bindings.TryGetValue(prefix, out string? uri))
        {
            return uri;
        }

        return prefix.Length == 0 ? string.Empty : null;
    }

    /// <summary>The namespace of an unprefixed element name: the default namespace, empty when there is none.</summary>
    public string DefaultUri => UriOf(string.Empty) ?? string.Empty;

    /// <summary>
    /// The prefix bound to a namespace, never the empty prefix. Null for the empty namespace, and when no prefix is bound to the namespace. When
    /// several prefixes are bound to it, the first in ordinal order.
    /// </summary>
    /// <param name="uri">The namespace.</param>
    public string? PrefixFor(string uri)
    {
        if (uri.Length == 0)
        {
            return null;
        }

        if (uri == XmlNamespace)
        {
            return "xml";
        }

        return _bindings
            .Where(binding => binding.Key.Length > 0 && binding.Value == uri)
            .Select(binding => binding.Key)
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();
    }

    /// <summary>Every binding, including <c>xml</c>, as the namespace manager of a validator expects them.</summary>
    public Dictionary<string, string> ToDictionary()
    {
        var all = new Dictionary<string, string>(_bindings, StringComparer.Ordinal) { ["xml"] = XmlNamespace };
        all.TryAdd(string.Empty, string.Empty);
        return all;
    }
}

/// <summary>An attribute of an element as the document writes it: its name, its decoded value and its index among the element's attributes.</summary>
internal sealed record XmlAttributeValue(string Name, string Value, int Index)
{
    /// <summary>The attributes of an element, in document order.</summary>
    /// <param name="element">An element node.</param>
    public static IReadOnlyList<XmlAttributeValue> Of(DocNode element)
    {
        var list = new List<XmlAttributeValue>();
        foreach (DocPart part in element.Parts)
        {
            if (part.Kind != PartKind.AttributeName)
            {
                continue;
            }

            string value = element.Parts
                .FirstOrDefault(item => item.Kind == PartKind.AttributeValue && item.AttributeIndex == part.AttributeIndex)
                ?.Value ?? string.Empty;
            list.Add(new XmlAttributeValue(part.Value, value, part.AttributeIndex));
        }

        return list;
    }
}

/// <summary>
/// The namespace resolver a validator reads: the scope of the element it is validating, set before each element. The validator resolves
/// <c>xsi:type</c> QNames through it.
/// </summary>
internal sealed class XmlScopeResolver : IXmlNamespaceResolver
{
    /// <summary>The scope the next lookup uses.</summary>
    public XmlPrefixScope Current { get; set; } = XmlPrefixScope.Empty;

    /// <inheritdoc/>
    public IDictionary<string, string> GetNamespacesInScope(System.Xml.XmlNamespaceScope scope) => Current.ToDictionary();

    /// <inheritdoc/>
    public string? LookupNamespace(string prefix) => Current.UriOf(prefix);

    /// <inheritdoc/>
    public string? LookupPrefix(string ns) => Current.PrefixFor(ns);
}

/// <summary>
/// Replays the document's content along the schema with .NET's push validator (<see cref="XmlSchemaValidator"/>). The validator is driven from
/// the document node down to a container, and then over the container's children before a limit: each element child is started, its attributes
/// are validated and its content is skipped (<c>SkipToEndElement</c>), so the content model is in the state the position has. Text, comments and
/// processing instructions do not move the content model, so they are not replayed.
/// </summary>
/// <remarks>
/// <para>
/// Errors. Each event of the validator is counted, not thrown: the handler is set, so .NET reports instead of throwing. A child whose start is
/// rejected (an element the content model does not allow there) is left out of the replay, and the replay starts again without it, because a
/// rejected start leaves the validator with no expected particles. A rejected start of an ancestor on the path, or of the target, fails the replay:
/// there is no declaration to answer for. Attribute and content errors do not change the content model's position and do not exclude anything.
/// </para>
/// <para>
/// A replay is made per question: the validator is not shared, so a question never sees another's state. It is O(siblings) per restart, and
/// a restart happens once per rejected child.
/// </para>
/// </remarks>
internal sealed class XmlSchemaReplay
{
    private readonly XsdSchemaSet _schemas;
    private readonly NameTable _names = new();

    /// <summary>Starts a replay over a schema set.</summary>
    /// <param name="schemas">The compiled schemas.</param>
    public XmlSchemaReplay(XsdSchemaSet schemas)
    {
        _schemas = schemas;
    }

    /// <summary>An element's start tag and attributes, as validated: the validator is inside the element, before its end of attributes.</summary>
    /// <param name="Element">The element.</param>
    /// <param name="Info">The validator's information about the element: its declaration and type, null where the schema does not declare it.</param>
    /// <param name="Attributes">The attributes the document has, each with its validator information (its declaration where declared).</param>
    /// <param name="Scope">The element's own scope: the bindings in scope at the element, with its own declarations.</param>
    public sealed record OpenedElement(DocNode Element, XmlSchemaInfo Info, IReadOnlyList<AttributeCheck> Attributes, XmlPrefixScope Scope);

    /// <summary>One attribute of an opened element: the document's attribute, its resolved name and its validator information.</summary>
    /// <param name="Attribute">The attribute as the document has it.</param>
    /// <param name="Local">The local name.</param>
    /// <param name="Namespace">The namespace.</param>
    /// <param name="Info">The validator's information: its declaration (SchemaAttribute) where declared.</param>
    public sealed record AttributeCheck(XmlAttributeValue Attribute, string Local, string Namespace, XmlSchemaInfo Info);

    /// <summary>The state a replay reached: the validator, positioned inside a container after the replayed children.</summary>
    internal sealed class Replayed
    {
        private readonly Run _run;

        internal Replayed(Run run, XmlPrefixScope childScope)
        {
            _run = run;
            ChildScope = childScope;
        }

        /// <summary>The scope of the container's children: the bindings in scope at the container, with its own declarations.</summary>
        public XmlPrefixScope ChildScope { get; }

        /// <summary>The declarations of the replayed element children of the container, in order; null for an undeclared one.</summary>
        public IReadOnlyList<XmlSchemaElement?> Siblings => _run.Siblings;

        /// <summary>The particles the content model allows at the position, as the validator gives them.</summary>
        public XmlSchemaParticle[] ExpectedParticles() => _run.Validator.GetExpectedParticles();

        /// <summary>
        /// Starts an element after the replayed children: its start, and its attributes validated (the validator is left before the end of attributes,
        /// so <see cref="ExpectedAttributes"/> and <see cref="EndStartTag"/> can follow). False when the schema does not allow the element there.
        /// </summary>
        /// <param name="element">The element.</param>
        /// <param name="opened">The element as opened; null when the schema does not allow the element there.</param>
        /// <returns>True when the validator reported no event for the element's name.</returns>
        public bool OpenElement(DocNode element, out OpenedElement? opened)
        {
            opened = null;
            if (!StartElement(_run, element, ChildScope, out XmlPrefixScope scope, out XmlSchemaInfo info))
            {
                return false;
            }

            IReadOnlyList<AttributeCheck> attributes = StartAttributes(_run, element, scope);
            opened = new OpenedElement(element, info, attributes, scope);
            return true;
        }

        /// <summary>The attributes the schema still allows on the opened element, given the attributes validated so far.</summary>
        public XmlSchemaAttribute[] ExpectedAttributes() => _run.Validator.GetExpectedAttributes();

        /// <summary>Ends the start tag of the opened element: its attributes are complete, and its content may be replayed or skipped.</summary>
        public void EndStartTag() => _run.Validator.ValidateEndOfAttributes(null);
    }

    /// <summary>The index of a child among its parent's children (document order), or -1 when it is not one.</summary>
    /// <param name="parent">The parent.</param>
    /// <param name="child">The child, compared by reference.</param>
    public static int ChildIndex(DocNode parent, DocNode child)
    {
        for (int index = 0; index < parent.Children.Count; index++)
        {
            if (ReferenceEquals(parent.Children[index], child))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>The replay of a container's children before a limit, or null when the replay fails.</summary>
    /// <param name="container">The document node or an element.</param>
    /// <param name="limit">The number of the container's children (in document order) to replay: the children before an insert position.</param>
    public Replayed? Enter(DocNode container, int limit)
    {
        if (limit < 0 || limit > container.Children.Count)
        {
            return null;
        }

        List<DocNode> chain = ChainTo(container);
        var excluded = new HashSet<DocNode>(ReferenceEqualityComparer.Instance);
        while (true)
        {
            var run = new Run(_schemas.Set, _names);
            Outcome outcome = Walk(run, chain, limit, excluded, out XmlPrefixScope scope, out DocNode? rejected);
            switch (outcome)
            {
                case Outcome.Rejected:
                    excluded.Add(rejected!);
                    continue;
                case Outcome.Ok:
                    return new Replayed(run, scope);
                default:
                    return null;
            }
        }
    }

    private enum Outcome
    {
        Ok,
        Rejected,
        Failed,
    }

    // A validator with its counters and the declarations of the last container's replayed children.
    internal sealed class Run
    {
        public Run(XmlSchemaSet set, NameTable names)
        {
            Resolver = new XmlScopeResolver();
            Validator = new XmlSchemaValidator(names, set, Resolver, XmlSchemaValidationFlags.None);
            Validator.ValidationEventHandler += (_, _) => Errors++;
            Validator.Initialize();
        }

        public XmlScopeResolver Resolver { get; }

        public XmlSchemaValidator Validator { get; }

        /// <summary>The number of events the validator reported: errors and warnings, not thrown.</summary>
        public int Errors { get; private set; }

        /// <summary>The declarations of the element children replayed by the last container, in order.</summary>
        public List<XmlSchemaElement?> Siblings { get; set; } = [];
    }

    // Replays the chain: each element on it is started and entered; the children of each container before the next one on the chain (the last
    // container: before the limit) are replayed. A rejected child is reported so that the caller can exclude it and start again.
    private static Outcome Walk(
        Run run, List<DocNode> chain, int limit, HashSet<DocNode> excluded, out XmlPrefixScope scope, out DocNode? rejected)
    {
        scope = XmlPrefixScope.Empty;
        rejected = null;
        for (int level = 0; level < chain.Count; level++)
        {
            DocNode node = chain[level];
            if (level > 0)
            {
                if (!StartElement(run, node, scope, out XmlPrefixScope own, out _))
                {
                    return Outcome.Failed;
                }

                scope = own;
                StartAttributes(run, node, scope);
                run.Validator.ValidateEndOfAttributes(null);
            }

            run.Siblings = [];
            int childLimit = level + 1 < chain.Count ? ChildIndex(node, chain[level + 1]) : limit;
            for (int index = 0; index < childLimit; index++)
            {
                DocNode child = node.Children[index];
                if (child.Kind != NodeKind.XmlElement || excluded.Contains(child))
                {
                    continue;
                }

                if (!StartElement(run, child, scope, out XmlPrefixScope childScope, out XmlSchemaInfo info))
                {
                    rejected = child;
                    return Outcome.Rejected;
                }

                StartAttributes(run, child, childScope);
                run.Validator.ValidateEndOfAttributes(null);
                run.Validator.SkipToEndElement(null);
                run.Siblings.Add(info.SchemaElement);
            }
        }

        return Outcome.Ok;
    }

    // ValidateElement for an element: its name in its namespace, and the xsi attributes it carries. True when the validator reported no event.
    private static bool StartElement(Run run, DocNode element, XmlPrefixScope parentScope, out XmlPrefixScope scope, out XmlSchemaInfo info)
    {
        scope = parentScope.With(element);
        info = new XmlSchemaInfo();
        run.Resolver.Current = scope;
        (string local, string? ns) = ResolveName(ElementName(element), scope, attribute: false);
        if (ns is null)
        {
            return false;
        }

        string? xsiType = null;
        string? xsiNil = null;
        string? xsiLocation = null;
        string? xsiNoNamespaceLocation = null;
        foreach (XmlAttributeValue attribute in XmlAttributeValue.Of(element))
        {
            (string attributeLocal, string? attributeNs) = ResolveName(attribute.Name, scope, attribute: true);
            if (attributeNs != XmlPrefixScope.XsiNamespace)
            {
                continue;
            }

            switch (attributeLocal)
            {
                case "type":
                    xsiType = attribute.Value;
                    break;
                case "nil":
                    xsiNil = attribute.Value;
                    break;
                case "schemaLocation":
                    xsiLocation = attribute.Value;
                    break;
                case "noNamespaceSchemaLocation":
                    xsiNoNamespaceLocation = attribute.Value;
                    break;
            }
        }

        int before = run.Errors;
        run.Validator.ValidateElement(local, ns, info, xsiType, xsiNil, xsiLocation, xsiNoNamespaceLocation);
        return run.Errors == before;
    }

    // ValidateAttribute for each attribute the document has, except the namespace declarations and the xsi attributes (given to ValidateElement).
    private static IReadOnlyList<AttributeCheck> StartAttributes(Run run, DocNode element, XmlPrefixScope scope)
    {
        var checks = new List<AttributeCheck>();
        foreach (XmlAttributeValue attribute in XmlAttributeValue.Of(element))
        {
            if (attribute.Name == "xmlns" || attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal))
            {
                continue;
            }

            (string local, string? ns) = ResolveName(attribute.Name, scope, attribute: true);
            if (ns is null || ns == XmlPrefixScope.XsiNamespace)
            {
                continue;
            }

            var info = new XmlSchemaInfo();
            string value = attribute.Value;
            run.Validator.ValidateAttribute(local, ns, () => value, info);
            checks.Add(new AttributeCheck(attribute, local, ns, info));
        }

        return checks;
    }

    // The local name and namespace of a name. An unprefixed element name is in the default namespace, an unprefixed attribute in none. Null
    // namespace when the prefix is not bound.
    private static (string Local, string? Namespace) ResolveName(string qualified, XmlPrefixScope scope, bool attribute)
    {
        int colon = qualified.IndexOf(':');
        if (colon < 0)
        {
            return (qualified, attribute ? string.Empty : scope.DefaultUri);
        }

        return (qualified[(colon + 1)..], scope.UriOf(qualified[..colon]));
    }

    private static string ElementName(DocNode element) =>
        element.Parts.First(part => part.Kind == PartKind.ElementName).Value;

    // The nodes from the document node down to the node, inclusive.
    private static List<DocNode> ChainTo(DocNode container)
    {
        var chain = new List<DocNode>();
        for (DocNode? node = container; node is not null; node = node.Parent)
        {
            chain.Add(node);
        }

        chain.Reverse();
        return chain;
    }
}
