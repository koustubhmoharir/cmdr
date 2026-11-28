using Cfgedit.Core.Json;
using Cfgedit.Core.Model;
using Cfgedit.Core.Yaml;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The YAML part of <see cref="InstanceView"/>: every document of a stream as an instance, built from the document tree. Mappings are objects,
/// sequences arrays, and scalars are read by their <see cref="YamlValueKind"/>. An alias is expanded: the copy of the anchored node carries the
/// alias's path, span and expansion, and the copies count against <see cref="MaxExpandedNodes"/> for the document. A merge key
/// (<c>&lt;&lt;: *a</c>, <c>&lt;&lt;: [*a, *b]</c>) adds the members of its mappings after the mapping's own, earlier sources first, and never
/// replaces a key already present. A <c>&lt;&lt;</c> whose value is not a mapping alias (or a sequence of them) is an ordinary member.
/// </summary>
internal sealed class YamlInstances
{
    /// <summary>The most nodes that alias expansions may create in one document.</summary>
    internal const int MaxExpandedNodes = 100_000;

    private const string ExpansionMessage = "aliases expand to more than 100000 values";
    private static readonly NodePath FirstDocument = NodePath.Empty.Append(new ItemStep(0));

    private readonly YamlModel _model;
    private readonly Dictionary<string, List<(int Start, DocNode Node)>> _anchors = new(StringComparer.Ordinal);
    private int _expanded;

    private YamlInstances(YamlModel model)
    {
        _model = model;
    }

    /// <summary>
    /// The state of one node of the walk: the alias expansion it is part of (null outside any expansion), the span an expansion gives its copy
    /// (the alias's), and how deep the walk is (aliases add to the nesting of the document).
    /// </summary>
    private readonly record struct Frame(NodePath? Expansion, int Start, int End, int Depth)
    {
        public bool InExpansion => Expansion is not null;

        public Frame Deeper() => this with { Depth = Depth + 1 };
    }

    /// <summary>
    /// Adds the roots of a stream: one per document when the stream has several (each with its label), else the single root value (or the empty
    /// root of a stream with no document). A document that cannot be viewed adds a problem, not a root.
    /// </summary>
    internal static void Collect(ConfigDocument document, List<InstanceRoot> roots, List<string> problems)
    {
        if (document.Syntax is not YamlModel model)
        {
            throw new InvalidOperationException("A YAML document has no YAML model; this is a bug.");
        }

        DocNode tree = document.Root;
        List<DocNode> rows = tree.Children.Where(child => child.Kind == NodeKind.YamlDocument).ToList();
        if (rows.Count == 0)
        {
            DocNode? value = FirstValue(tree);
            if (value is not null)
            {
                Add(model, value, value.Path, null, roots, problems);
            }

            return;
        }

        for (int index = 0; index < rows.Count; index++)
        {
            DocNode? value = FirstValue(rows[index]);
            if (value is not null)
            {
                Add(model, value, rows[index].Path, "---[" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]", roots, problems);
            }
        }
    }

    private static void Add(YamlModel model, DocNode value, NodePath documentNode, string? label, List<InstanceRoot> roots, List<string> problems)
    {
        try
        {
            var builder = new YamlInstances(model);
            builder.IndexAnchors(value);
            Instance root = builder.Value(value, new Frame(null, 0, 0, 0));
            roots.Add(new InstanceRoot(root, documentNode, label));
        }
        catch (NotViewableException ex)
        {
            problems.Add(label is null ? ex.Message : ex.Message + " in " + label);
        }
    }

    /// <summary>The first row under a row or the tree that is a value (a root value, or a document's value), skipping comments.</summary>
    private static DocNode? FirstValue(DocNode container)
    {
        return container.Children.FirstOrDefault(IsValue);
    }

    private static bool IsValue(DocNode node)
    {
        return node.Kind is NodeKind.YamlMapping or NodeKind.YamlSequence or NodeKind.YamlScalar or NodeKind.YamlAlias;
    }

    // ----- Anchors -----

    /// <summary>
    /// Records every anchored value under <paramref name="root"/>, by its anchor name, in document order. An alias refers to the latest anchor
    /// before it, so a lookup takes the last entry that starts before the alias.
    /// </summary>
    private void IndexAnchors(DocNode root)
    {
        foreach (DocNode node in Walk(root))
        {
            if (ValueOf(_model.SyntaxOf(node)) is { Anchor: { } anchor } value)
            {
                string name = anchor.Text[1..];
                if (!_anchors.TryGetValue(name, out List<(int Start, DocNode Node)>? list))
                {
                    list = [];
                    _anchors[name] = list;
                }

                list.Add((value.Start, node));
            }
        }
    }

    /// <summary>The node and its descendants that are values or entries of values, in document order (comments are left out).</summary>
    private static IEnumerable<DocNode> Walk(DocNode node)
    {
        yield return node;
        foreach (DocNode child in node.Children)
        {
            if (child.Kind != NodeKind.YamlComment)
            {
                foreach (DocNode descendant in Walk(child))
                {
                    yield return descendant;
                }
            }
        }
    }

    /// <summary>The value a syntax piece of a row holds: the value itself, or the value of an entry, an item or a document's root.</summary>
    private static YamlValueNode? ValueOf(YamlNode? piece)
    {
        return piece switch
        {
            YamlValueNode value => value,
            YamlMappingEntry entry => entry.Value,
            YamlFlowMappingEntry entry => entry.Value,
            YamlSequenceItem item => item.Value,
            YamlDocumentNode document => document.Root,
            _ => null,
        };
    }

    /// <summary>The row of the anchored value that an alias refers to: the last anchor of its name that starts before the alias.</summary>
    /// <exception cref="NotViewableException">No anchor of that name comes before the alias.</exception>
    private DocNode ResolveAlias(DocNode alias)
    {
        string name = Part(alias, PartKind.Alias).Value[1..];
        if (_anchors.TryGetValue(name, out List<(int Start, DocNode Node)>? list))
        {
            int low = 0;
            int high = list.Count - 1;
            int found = -1;
            while (low <= high)
            {
                int middle = (low + high) / 2;
                if (list[middle].Start < alias.Start)
                {
                    found = middle;
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }

            if (found >= 0)
            {
                return list[found].Node;
            }
        }

        throw new NotViewableException("alias *" + name + " has no anchor");
    }

    private bool IsMappingAlias(DocNode node)
    {
        return node.Kind == NodeKind.YamlAlias && ResolveAlias(node).Kind == NodeKind.YamlMapping;
    }

    // ----- Building -----

    /// <summary>The instance of a row. Its children are built one frame deeper, so the depth cap bounds the whole walk.</summary>
    private Instance Value(DocNode node, Frame frame)
    {
        if (frame.Depth > JsonDocument.MaxDepth)
        {
            throw new NotViewableException("the document nests more than 256 levels deep through its aliases");
        }

        return node.Kind switch
        {
            NodeKind.YamlMapping => Mapping(node, frame),
            NodeKind.YamlSequence => Sequence(node, frame),
            NodeKind.YamlScalar => Scalar(node, frame),
            NodeKind.YamlAlias => Expansion(node, frame),
            _ => throw new InvalidOperationException("Unexpected YAML node kind: " + node.Kind),
        };
    }

    private Instance Mapping(DocNode node, Frame frame)
    {
        var members = new List<InstanceMember>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var merges = new List<(DocNode Member, List<Instance> Sources)>();
        foreach (DocNode child in node.Children)
        {
            if (child.Kind == NodeKind.YamlComment)
            {
                continue;
            }

            if (IsMergeKey(child) && MergeSources(child) is { } sources)
            {
                merges.Add((child, sources.Select(source => Value(source, frame.Deeper())).ToList()));
                continue;
            }

            DocPart key = Part(child, PartKind.Key);
            (int keyStart, int keyEnd) = KeySpan(key, frame);
            members.Add(new InstanceMember(
                key.Value,
                Value(child, frame.Deeper()),
                PathOf(child, frame),
                keyStart,
                keyEnd,
                !keys.Add(key.Value)));
        }

        // The merged members come after the mapping's own. Earlier sources win, and no source replaces a key that is already there.
        foreach ((DocNode member, List<Instance> sources) in merges)
        {
            DocPart key = Part(member, PartKind.Key);
            (int keyStart, int keyEnd) = KeySpan(key, frame);
            NodePath path = PathOf(member, frame);
            foreach (Instance source in sources)
            {
                foreach (InstanceMember merged in source.Members)
                {
                    if (keys.Add(merged.Key))
                    {
                        members.Add(new InstanceMember(merged.Key, merged.Value, path, keyStart, keyEnd, false));
                    }
                }
            }
        }

        Counted(frame);
        return Instance.CreateObject(members, PathOf(node, frame), StartOf(node, frame), EndOf(node, frame));
    }

    private Instance Sequence(DocNode node, Frame frame)
    {
        var items = new List<Instance>();
        foreach (DocNode child in node.Children)
        {
            if (child.Kind != NodeKind.YamlComment)
            {
                items.Add(Value(child, frame.Deeper()));
            }
        }

        Counted(frame);
        return Instance.CreateArray(items, PathOf(node, frame), StartOf(node, frame), EndOf(node, frame));
    }

    private Instance Scalar(DocNode node, Frame frame)
    {
        YamlValueKind kind = node.YamlKind ?? throw new InvalidOperationException("A YAML scalar has no kind; this is a bug.");
        string text = Part(node, PartKind.Value).Value;
        NodePath path = PathOf(node, frame);
        int start = StartOf(node, frame);
        int end = EndOf(node, frame);
        Counted(frame);
        switch (kind)
        {
            case YamlValueKind.Null:
                return Instance.CreateNull(path, start, end);
            case YamlValueKind.Boolean:
                return Instance.CreateBoolean(text is "true" or "True" or "TRUE", path, start, end);
            case YamlValueKind.String:
                return Instance.CreateString(text, path, start, end);
            default:
                if (!ScalarNumbers.TryYaml(text, out JsonNumber number))
                {
                    throw new NotViewableException($"the number {text} is outside the range that schema checks read");
                }

                return Instance.CreateNumber(number, text, path, start, end);
        }
    }

    /// <summary>An alias: its anchored value, built as a copy. Inside an expansion the copy keeps the outermost alias's path and span.</summary>
    private Instance Expansion(DocNode alias, Frame frame)
    {
        DocNode target = ResolveAlias(alias);
        Frame inner = frame.InExpansion ? frame : new Frame(alias.Path, alias.Start, alias.End, frame.Depth);
        return Value(target, inner);
    }

    /// <summary>Counts one node of an expansion against the cap. Nodes outside any expansion are not counted.</summary>
    private void Counted(Frame frame)
    {
        if (frame.InExpansion && ++_expanded > MaxExpandedNodes)
        {
            throw new NotViewableException(ExpansionMessage);
        }
    }

    // ----- Merge keys -----

    /// <summary>True for a plain, untagged <c>&lt;&lt;</c> key: the YAML 1.1 merge key that yaml-language-server reads.</summary>
    private bool IsMergeKey(DocNode member)
    {
        DocPart? key = member.Parts.FirstOrDefault(part => part.Kind == PartKind.Key);
        if (key?.Value != "<<")
        {
            return false;
        }

        return _model.SyntaxOf(member) switch
        {
            YamlMappingEntry entry => entry.Key.Style == YamlScalarStyle.Plain && entry.Key.Tag is null,
            YamlFlowMappingEntry entry => entry.Key.Style == YamlScalarStyle.Plain && entry.Key.Tag is null,
            _ => false,
        };
    }

    /// <summary>
    /// The alias sources of a merge key: the alias itself, or the items of a sequence, when every one is an alias of a mapping. Null when the value is
    /// anything else, and the key is then an ordinary member.
    /// </summary>
    private List<DocNode>? MergeSources(DocNode member)
    {
        if (member.Kind == NodeKind.YamlAlias)
        {
            return IsMappingAlias(member) ? [member] : null;
        }

        if (member.Kind == NodeKind.YamlSequence)
        {
            List<DocNode> items = member.Children.Where(child => child.Kind != NodeKind.YamlComment).ToList();
            return items.All(IsMappingAlias) ? items : null;
        }

        return null;
    }

    // ----- Paths and spans -----

    /// <summary>The path a copy or a node carries: the expansion's path inside an expansion, else the node's own path.</summary>
    private static NodePath PathOf(DocNode node, Frame frame) => frame.Expansion ?? node.Path;

    private static int StartOf(DocNode node, Frame frame) => frame.InExpansion ? frame.Start : node.Start;

    private static int EndOf(DocNode node, Frame frame) => frame.InExpansion ? frame.End : node.End;

    private static (int Start, int End) KeySpan(DocPart key, Frame frame) =>
        frame.InExpansion ? (frame.Start, frame.End) : (key.Start, key.End);

    private static DocPart Part(DocNode node, PartKind kind)
    {
        return InstanceView.PartOf(node, kind);
    }
}
