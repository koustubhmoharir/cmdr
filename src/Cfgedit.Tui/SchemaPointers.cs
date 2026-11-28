using System.Globalization;
using System.Text;
using Cfgedit.Core.Model;

namespace Cfgedit.Tui;

/// <summary>
/// The JSON pointer (RFC 6901) of a JSON node, as the schema guide takes places. The root value is the empty pointer, and each member key
/// or array index below it is one reference token. Pure: no Terminal.Gui types.
/// </summary>
internal static class SchemaPointers
{
    /// <summary>
    /// The pointer of a node path: the root value's path is <c>[ItemStep(0)]</c>, and each later <see cref="MemberStep"/> key or
    /// <see cref="ItemStep"/> index is one token, keys escaped. A duplicate key (the second member of one name) has the key's pointer too,
    /// as the schema instance reads the name. Null for the document node, for a path that does not start at the root value, and for any step
    /// that is not a member or an item (a comment, an XML step), since such a node is not a place of the instance.
    /// </summary>
    /// <param name="path">The node's path.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    public static string? Of(NodePath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Count == 0 || path.Steps[0] is not ItemStep { Index: 0 })
        {
            return null;
        }

        return Below(path, JsonRoot);
    }

    /// <summary>
    /// The pointer of a node path below the root of its schema guide: the root value's path (<c>DocumentSchema.GuideFor</c> gives it) is
    /// the empty pointer, and the steps below it are the reference tokens. A YAML document's root is <c>/Item(i)/Item(0)</c>, so the pointer of
    /// a member of document 1 is the same as in document 0. A path above the root (a YAML document's row, the row the root is in) is the root's
    /// own pointer. Null for the document node, for a path that is neither below nor above the root, and for any step that is not a member or
    /// an item.
    /// </summary>
    /// <param name="path">The node's path.</param>
    /// <param name="root">The root value's path, as the guide gives it.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static string? Of(NodePath path, NodePath root)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(root);
        if (path.Count == 0 || root.Count == 0)
        {
            return null;
        }

        if (path.Count < root.Count)
        {
            return root.Prefix(path.Count) == path ? string.Empty : null;
        }

        return path.Prefix(root.Count) == root ? Below(path, root) : null;
    }

    // The tokens of the steps below the root. Null for a step that is not a member or an item.
    private static string? Below(NodePath path, NodePath root)
    {
        var pointer = new StringBuilder();
        for (int index = root.Count; index < path.Count; index++)
        {
            switch (path.Steps[index])
            {
                case MemberStep member:
                    pointer.Append('/').Append(Escape(member.Key));
                    break;
                case ItemStep item:
                    pointer.Append('/').Append(item.Index.ToString(CultureInfo.InvariantCulture));
                    break;
                default:
                    return null;
            }
        }

        return pointer.ToString();
    }

    // The root value of a JSON document: the first root of the document, the item 0 of the document node.
    private static readonly NodePath JsonRoot = NodePath.Empty.Append(new ItemStep(0));

    /// <summary>Escapes one reference token: <c>~</c> becomes <c>~0</c>, then <c>/</c> becomes <c>~1</c>.</summary>
    /// <param name="token">The unescaped token.</param>
    public static string Escape(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return token.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
    }
}
