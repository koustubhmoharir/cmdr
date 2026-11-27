using Cfgedit.Core.Json;
using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>
/// Projects a JSON-family document (strict JSON, JSONC or JSON5) to an <see cref="Instance"/> for schema validation. The instance
/// is built from the document tree, so every instance carries the <see cref="NodePath"/> that the tree uses for its row.
/// </summary>
public static class InstanceView
{
    /// <summary>
    /// Builds the instance of a JSON-family document's root value. Comments are not data and are skipped. Strings are decoded,
    /// and numbers keep their source text, with the exact value parsed from it. Duplicate keys are kept, each member marked
    /// <see cref="InstanceMember.IsDuplicate"/>.
    /// </summary>
    /// <returns>The root instance, or null when the document is not in the JSON family.</returns>
    /// <exception cref="InvalidOperationException">
    /// A JSON number in the tree does not parse as a <see cref="JsonNumber"/>. The parser accepts only what JsonNumber accepts, so
    /// this is a bug.
    /// </exception>
    public static Instance? FromDocument(ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Format is not JsonFormat)
        {
            return null;
        }

        DocNode? root = document.Root.Children.FirstOrDefault(child => child.Kind != NodeKind.JsonComment);
        if (root is null)
        {
            throw new InvalidOperationException("The JSON document has no root value.");
        }

        return Build(root);
    }

    // Recursion follows the nesting of the document, which the JSON parser caps at JsonDocument.MaxDepth (256) levels.
    private static Instance Build(DocNode node)
    {
        switch (node.Kind)
        {
            case NodeKind.JsonObject:
                return BuildObject(node);
            case NodeKind.JsonArray:
                return BuildArray(node);
            case NodeKind.JsonScalar:
                return BuildScalar(node);
            default:
                throw new InvalidOperationException("Unexpected JSON node kind: " + node.Kind);
        }
    }

    private static Instance BuildObject(DocNode node)
    {
        var members = new List<InstanceMember>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (DocNode child in node.Children)
        {
            if (child.Kind == NodeKind.JsonComment)
            {
                continue;
            }

            DocPart key = PartOf(child, PartKind.Key);
            bool isDuplicate = !seen.Add(key.Value);
            members.Add(new InstanceMember(key.Value, Build(child), child.Path, key.Start, key.End, isDuplicate));
        }

        return Instance.CreateObject(members, node.Path, node.Start, node.End);
    }

    private static Instance BuildArray(DocNode node)
    {
        var items = new List<Instance>();
        foreach (DocNode child in node.Children)
        {
            if (child.Kind != NodeKind.JsonComment)
            {
                items.Add(Build(child));
            }
        }

        return Instance.CreateArray(items, node.Path, node.Start, node.End);
    }

    private static Instance BuildScalar(DocNode node)
    {
        JsonValueKind kind = node.JsonKind ?? throw new InvalidOperationException("A JSON scalar has no kind.");
        switch (kind)
        {
            case JsonValueKind.String:
                return Instance.CreateString(PartOf(node, PartKind.Value).Value, node.Path, node.Start, node.End);
            case JsonValueKind.Number:
            {
                // The value part of a number holds its source text, as written.
                string text = PartOf(node, PartKind.Value).Value;
                if (!JsonNumber.TryParse(text, out _))
                {
                    throw new InvalidOperationException($"The JSON number '{text}' does not parse; this is a bug.");
                }

                return Instance.CreateNumber(text, node.Path, node.Start, node.End);
            }
            case JsonValueKind.True:
                return Instance.CreateBoolean(true, node.Path, node.Start, node.End);
            case JsonValueKind.False:
                return Instance.CreateBoolean(false, node.Path, node.Start, node.End);
            case JsonValueKind.Null:
                return Instance.CreateNull(node.Path, node.Start, node.End);
            default:
                throw new InvalidOperationException("Unexpected JSON scalar kind: " + kind);
        }
    }

    private static DocPart PartOf(DocNode node, PartKind kind)
    {
        foreach (DocPart part in node.Parts)
        {
            if (part.Kind == kind)
            {
                return part;
            }
        }

        throw new InvalidOperationException($"A JSON node at {node.Path} has no {kind} part; this is a bug.");
    }
}
