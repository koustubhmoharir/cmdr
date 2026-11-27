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

        var pointer = new StringBuilder();
        for (int index = 1; index < path.Count; index++)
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

    /// <summary>Escapes one reference token: <c>~</c> becomes <c>~0</c>, then <c>/</c> becomes <c>~1</c>.</summary>
    /// <param name="token">The unescaped token.</param>
    public static string Escape(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return token.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
    }
}
