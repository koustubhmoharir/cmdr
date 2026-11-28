using Cfgedit.Core.Json;
using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>
/// One root of a document's instance: the value that is validated against the schema, where it is in the document tree, and a label when
/// the file has several documents.
/// </summary>
/// <param name="Root">The instance of the document's root value. Its <see cref="Instance.Node"/> is the root value's path.</param>
/// <param name="DocumentNode">
/// The path of the row that holds the root: the root value itself, except in a YAML stream with several documents, where it is the document's
/// row (<c>/[i]</c>) and the root value is below it.
/// </param>
/// <param name="Label">The document's label (<c>---[i]</c>) in a YAML stream with several documents; null otherwise.</param>
public sealed record InstanceRoot(Instance Root, NodePath DocumentNode, string? Label);

/// <summary>The roots of a document, and the documents that could not be viewed (each with the reason, as a message).</summary>
internal sealed record InstanceViews(IReadOnlyList<InstanceRoot> Roots, IReadOnlyList<string> Problems);

/// <summary>
/// Raised while a document's instance is built, when the document cannot be viewed (an alias expansion over the cap, a number outside the range
/// that <see cref="JsonNumber"/> holds). The document is then skipped, and the message is a warning.
/// </summary>
internal sealed class NotViewableException(string message) : Exception(message)
{
}

/// <summary>
/// Projects a document to <see cref="Instance"/>s for schema validation. A JSON-family document (strict JSON, JSONC or JSON5) has one root, built
/// from the document tree, so every instance carries the <see cref="NodePath"/> that the tree uses for its row. A TOML document has one root (the
/// root table). A YAML stream has one root per document. Other formats have none.
/// </summary>
public static class InstanceView
{
    /// <summary>
    /// The roots of a document, in document order. A document that cannot be viewed is left out (see <see cref="Collect"/> for why); a format with
    /// no instance view gives none.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public static IReadOnlyList<InstanceRoot> Roots(ConfigDocument document)
    {
        return Collect(document).Roots;
    }

    /// <summary>
    /// Builds the instance of a JSON-family document's root value, or of the only root of a TOML document. Returns the root when the document has
    /// exactly one root, and null otherwise (no instance view, several YAML documents, or a document that cannot be viewed).
    /// </summary>
    /// <remarks>
    /// JSON comments are not data and are skipped. Strings are decoded, and numbers keep their source text, with the exact value parsed from it.
    /// Duplicate keys are kept, each member marked <see cref="InstanceMember.IsDuplicate"/>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// A JSON number in the tree does not parse as a <see cref="JsonNumber"/>. The parser accepts only what JsonNumber accepts, so
    /// this is a bug.
    /// </exception>
    public static Instance? FromDocument(ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Format is JsonFormat)
        {
            return JsonRoot(document);
        }

        IReadOnlyList<InstanceRoot> roots = Roots(document);
        return roots.Count == 1 ? roots[0].Root : null;
    }

    /// <summary>
    /// Every root of a document, with the documents that could not be viewed and why. A YAML document is not viewed when an alias expands to more
    /// than 100 000 values in it, when an alias has no anchor, when its nesting through aliases is deeper than the parser's cap, or when a number
    /// is outside the range <see cref="JsonNumber"/> holds. The message says so and the document is skipped; the other documents are still viewed.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    internal static InstanceViews Collect(ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var roots = new List<InstanceRoot>();
        var problems = new List<string>();
        switch (document.Format)
        {
            case JsonFormat:
            {
                Instance json = JsonRoot(document);
                roots.Add(new InstanceRoot(json, json.Node!, null));
                break;
            }
            case YamlFormat:
                YamlInstances.Collect(document, roots, problems);
                break;
            case TomlFormat:
                TomlInstances.Collect(document, roots, problems);
                break;
        }

        return new InstanceViews(roots, problems);
    }

    /// <summary>The root value of a JSON-family document.</summary>
    private static Instance JsonRoot(ConfigDocument document)
    {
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

    /// <summary>The part of a node of a given kind. Every node the tree builds has the parts its kind needs, so a missing one is a bug.</summary>
    internal static DocPart PartOf(DocNode node, PartKind kind)
    {
        foreach (DocPart part in node.Parts)
        {
            if (part.Kind == kind)
            {
                return part;
            }
        }

        throw new InvalidOperationException($"A node at {node.Path} has no {kind} part; this is a bug.");
    }
}
