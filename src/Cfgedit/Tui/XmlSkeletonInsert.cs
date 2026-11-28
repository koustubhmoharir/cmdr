using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;

namespace Cfgedit.Tui;

/// <summary>
/// Turns an XML skeleton from the schema guide into the edit that inserts it: the element with its attributes and text, then its required
/// children, each into the element the step before made, as one composite (one undo step). Pure: the edit is built from the document's current
/// tree, which it does not change.
/// </summary>
/// <remarks>
/// A name that the guide marks <c>NeedsNamespace</c> has no prefix in scope for its namespace, so it is written as its local name and the element
/// declares the namespace itself: <c>xmlns="ns"</c> for a namespace, and <c>xmlns=""</c> for the empty namespace under a non-empty default namespace.
/// The declaration is the element's first attribute, before the required attributes. A child that needs a namespace declares it the same way.
/// </remarks>
internal static class XmlSkeletonInsert
{
    /// <summary>The attribute that declares the default namespace on an element the schema puts in a namespace with no prefix in scope.</summary>
    public const string DefaultNamespace = "xmlns";

    /// <summary>
    /// The edit for a skeleton. The first step inserts the element at <paramref name="index"/> of the parent; each child follows in order, into the
    /// element the steps before made. The returned path is the inserted element's, which the composite's own focus does not name.
    /// </summary>
    /// <param name="document">The document the edit applies to.</param>
    /// <param name="parent">The element the new one goes into, or the document node.</param>
    /// <param name="index">The index among the parent's children, text and comments included, as the add uses.</param>
    /// <param name="skeleton">The skeleton the guide gave.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The parent does not exist in the document.</exception>
    public static SkeletonEdit Build(ConfigDocument document, NodePath parent, int index, XmlSkeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(skeleton);
        DocNode container = document.Resolve(parent) ?? throw new ArgumentException("The parent is not in the document.", nameof(parent));
        NodePath node = parent.Append(new ElementStep(skeleton.Name, CountBefore(container, index, skeleton.Name)));
        var steps = new List<EditOp> { new InsertNode(parent, index, Element(skeleton)) };
        AddChildren(steps, node, skeleton);
        return new SkeletonEdit(new CompositeEdit(steps), node);
    }

    // Each child is inserted into the element at nodePath at its position, then its own children follow. A child's position is the number of
    // children added before it, since the element starts empty; its ordinal is the number of earlier children with its name.
    private static void AddChildren(List<EditOp> steps, NodePath nodePath, XmlSkeleton value)
    {
        for (int position = 0; position < value.Children.Count; position++)
        {
            XmlSkeleton child = value.Children[position];
            int ordinal = value.Children.Take(position).Count(earlier => earlier.Name == child.Name);
            steps.Add(new InsertNode(nodePath, position, Element(child)));
            AddChildren(steps, nodePath.Append(new ElementStep(child.Name, ordinal)), child);
        }
    }

    // The new element as the add writes it: the namespace declaration when the name needs one, then the required attributes, then the text.
    private static NewXmlElement Element(XmlSkeleton value)
    {
        var attributes = new List<(string Name, string Value)>();
        if (value.NeedsNamespace)
        {
            attributes.Add((DefaultNamespace, value.NamespaceUri));
        }

        attributes.AddRange(value.Attributes);
        return new NewXmlElement(value.Name, attributes, value.Text);
    }

    // The ordinal the element at this index gets: the elements before it with its name (the same rule the document's paths use).
    private static int CountBefore(DocNode container, int index, string name) =>
        container.Children.Take(index).Count(child => child.Kind == NodeKind.XmlElement && ((ElementStep)child.Path.Steps[^1]).Name == name);
}
