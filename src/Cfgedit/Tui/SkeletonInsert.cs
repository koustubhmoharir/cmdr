using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;

namespace Cfgedit.Tui;

/// <summary>The edit that inserts a skeleton, and the path of the node it inserts (the composite's focus is its last step's, not this one).</summary>
/// <param name="Edit">One composite: the node, then each member of the skeleton, recursively. One undo step.</param>
/// <param name="Node">The path of the inserted node, after the edit.</param>
internal sealed record SkeletonEdit(CompositeEdit Edit, NodePath Node);

/// <summary>
/// Turns a <see cref="NewValue"/> from the schema guide into the edit that inserts it into a JSON object (a member named <c>key</c>) or
/// array (an item, <c>key</c> null) at an index among the parent's children. Pure: the edit is built from the document's current tree, which
/// it does not change.
/// </summary>
internal static class SkeletonInsert
{
    /// <summary>
    /// The edit for a skeleton. Its first step inserts the value, and each member of an object (an object's required members, recursively)
    /// follows, in order, each into the container the step before made. A string's text is the string itself (the skeleton's text is JSON);
    /// a number keeps its text; the other kinds have no text.
    /// </summary>
    /// <param name="document">The document the edit applies to.</param>
    /// <param name="parent">The node the value goes into: a JSON object or array.</param>
    /// <param name="index">The index among the parent's children, comments included, as the add uses.</param>
    /// <param name="key">The member's key in an object, or null in an array.</param>
    /// <param name="value">The skeleton to insert.</param>
    /// <returns>The edit and the inserted node's path, or null when a text of the skeleton is not a JSON string (never for a schema's own text).</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static SkeletonEdit? Build(ConfigDocument document, NodePath parent, int index, string? key, NewValue value)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(value);
        NodePath node = key is null
            ? parent.Append(new ItemStep(ItemsBefore(document, parent, index)))
            : parent.Append(new MemberStep(key, 0));

        var steps = new List<EditOp>();
        if (!AddValue(steps, parent, index, key, value, node))
        {
            return null;
        }

        return new SkeletonEdit(new CompositeEdit(steps), node);
    }

    // The value's own insert, then its members. A member goes into the container the step before made (the node at nodePath), which is
    // empty when its member is inserted, so the member's index is the number of members added before it.
    private static bool AddValue(List<EditOp> steps, NodePath parent, int index, string? key, NewValue value, NodePath nodePath)
    {
        NewJsonValue? node = NodeOf(key, value);
        if (node is null)
        {
            return false;
        }

        steps.Add(new InsertNode(parent, index, node));
        for (int member = 0; member < value.Members.Count; member++)
        {
            (string? memberKey, NewValue memberValue) = value.Members[member];

            // An object's member is keyed; an array's item is the next item, so its path is its index.
            PathStep step = memberKey is null ? new ItemStep(member) : new MemberStep(memberKey, 0);
            if (!AddValue(steps, nodePath, member, memberKey, memberValue, nodePath.Append(step)))
            {
                return false;
            }
        }

        return true;
    }

    // The JSON value of a skeleton node: a string's text unquoted, a number's text, and no text for the other kinds.
    private static NewJsonValue? NodeOf(string? key, NewValue value)
    {
        switch (value.Kind)
        {
            case JsonValueKind.String:
            {
                if (value.Text is null)
                {
                    return new NewJsonValue(key, JsonValueKind.String, string.Empty);
                }

                string? text = StringOf(value.Text);
                return text is null ? null : new NewJsonValue(key, JsonValueKind.String, text);
            }
            case JsonValueKind.Number:
                return value.Text is null ? null : new NewJsonValue(key, JsonValueKind.Number, value.Text);
            default:
                return new NewJsonValue(key, value.Kind, null);
        }
    }

    // The string a JSON string literal stands for, or null when the text is not one.
    private static string? StringOf(string json)
    {
        try
        {
            using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(json);
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.String ? document.RootElement.GetString() : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    // The item index a new item at this child index gets: the items before it (comments do not count).
    private static int ItemsBefore(ConfigDocument document, NodePath parent, int index)
    {
        DocNode? node = document.Resolve(parent);
        return node is null ? 0 : node.Children.Take(index).Count(child => child.Kind != NodeKind.JsonComment);
    }
}
