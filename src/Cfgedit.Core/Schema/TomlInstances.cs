using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The TOML part of <see cref="InstanceView"/>: the root table as an object, with every table, inline table and array of tables built from the
/// document tree, which already merges the pieces of a table. Integers and floats are exact numbers read from their text, the four date-time
/// kinds are strings in their written form, with a space between the date and the time written as <c>T</c> (as Taplo maps them). Comments are
/// not data.
/// </summary>
internal static class TomlInstances
{
    /// <summary>Adds the root table of a TOML document as its one root, or a problem when a number cannot be read.</summary>
    internal static void Collect(ConfigDocument document, List<InstanceRoot> roots, List<string> problems)
    {
        DocNode? table = document.Root.Children.FirstOrDefault(child => child.Kind == NodeKind.TomlTable);
        if (table is null)
        {
            return;
        }

        try
        {
            roots.Add(new InstanceRoot(Value(table), table.Path, null));
        }
        catch (NotViewableException ex)
        {
            problems.Add(ex.Message);
        }
    }

    private static Instance Value(DocNode node)
    {
        return node.Kind switch
        {
            NodeKind.TomlTable => Table(node),
            NodeKind.TomlArray => Array(node),
            NodeKind.TomlScalar => Scalar(node),
            _ => throw new InvalidOperationException("Unexpected TOML node kind: " + node.Kind),
        };
    }

    private static Instance Table(DocNode node)
    {
        var members = new List<InstanceMember>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (DocNode child in node.Children)
        {
            if (child.Kind == NodeKind.TomlComment)
            {
                continue;
            }

            DocPart key = InstanceView.PartOf(child, PartKind.Key);
            members.Add(new InstanceMember(key.Value, Value(child), child.Path, key.Start, key.End, !seen.Add(key.Value)));
        }

        return Instance.CreateObject(members, node.Path, node.Start, node.End);
    }

    private static Instance Array(DocNode node)
    {
        var items = new List<Instance>();
        foreach (DocNode child in node.Children)
        {
            if (child.Kind != NodeKind.TomlComment)
            {
                items.Add(Value(child));
            }
        }

        return Instance.CreateArray(items, node.Path, node.Start, node.End);
    }

    private static Instance Scalar(DocNode node)
    {
        TomlValueKind kind = node.TomlKind ?? throw new InvalidOperationException("A TOML scalar has no kind; this is a bug.");
        string text = InstanceView.PartOf(node, PartKind.Value).Value;
        switch (kind)
        {
            case TomlValueKind.String:
                return Instance.CreateString(text, node.Path, node.Start, node.End);
            case TomlValueKind.Integer:
            case TomlValueKind.Float:
                if (!ScalarNumbers.TryToml(text, out JsonNumber number))
                {
                    throw new NotViewableException($"the number {text} is outside the range that schema checks read");
                }

                return Instance.CreateNumber(number, text, node.Path, node.Start, node.End);
            case TomlValueKind.Boolean:
                return Instance.CreateBoolean(text == "true", node.Path, node.Start, node.End);
            default:
                return Instance.CreateString(WrittenDateTime(text), node.Path, node.Start, node.End);
        }
    }

    /// <summary>A date-time as written, with the space between its date and its time written as <c>T</c>. Nothing else changes.</summary>
    private static string WrittenDateTime(string text)
    {
        if (text.Length > 10 && text[10] == ' ')
        {
            return string.Concat(text.AsSpan(0, 10), "T", text.AsSpan(11));
        }

        return text;
    }
}
