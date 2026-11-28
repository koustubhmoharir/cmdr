using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;

namespace Cfgedit.Tui;

/// <summary>
/// One schema diagnostic placed on the tree. <see cref="Part"/> is the node's part the message is about, and <see cref="PartIndex"/> its index in
/// the node's parts; both are null and -1 for a message about the node as a whole. <see cref="Kind"/> is the diagnostic's part kind as the schema
/// reported it. <see cref="Offset"/> is where the message starts in the document (its part's start, else the node's), which orders F8.
/// </summary>
internal sealed record Problem(
    DocNode Node,
    DocPart? Part,
    int PartIndex,
    PartKind? Kind,
    SchemaSeverity Severity,
    string Message,
    int Offset);

/// <summary>
/// The diagnostics of one validation, placed on the tree and looked up by node path. Drawing asks it for a row's severity, a part's
/// severity and whether a collapsed row has a problem below it, so that nothing is searched per row. It is built once per validation
/// (see <see cref="Build"/>) from the document that validation checked, and the window rebuilds it when the validation changes, so it
/// never outlives the document it describes.
/// </summary>
internal sealed class ProblemMarks
{
    private readonly Dictionary<NodePath, SchemaSeverity> _nodes = [];
    private readonly Dictionary<(NodePath Node, int Part), SchemaSeverity> _parts = [];
    private readonly HashSet<NodePath> _ancestors = [];
    private readonly Dictionary<NodePath, List<Problem>> _byNode = [];

    private ProblemMarks(IEnumerable<Problem> problems)
    {
        // OrderBy is stable, so the diagnostics of one offset keep the order the schema gave them.
        All = problems.OrderBy(problem => problem.Offset).ToList();
        foreach (Problem problem in All)
        {
            NodePath path = problem.Node.Path;
            Raise(_nodes, path, problem.Severity);
            if (problem.PartIndex >= 0)
            {
                Raise(_parts, (path, problem.PartIndex), problem.Severity);
            }

            if (!_byNode.TryGetValue(path, out List<Problem>? list))
            {
                _byNode[path] = list = [];
            }

            list.Add(problem);
            for (DocNode? ancestor = problem.Node.Parent; ancestor is not null; ancestor = ancestor.Parent)
            {
                _ancestors.Add(ancestor.Path);
            }
        }
    }

    /// <summary>The mark of a severity: <c>✗</c> for an error, <c>!</c> for a warning. The gutter and the problems list show it.</summary>
    /// <param name="severity">The severity.</param>
    public static string MarkOf(SchemaSeverity severity) => severity == SchemaSeverity.Error ? "✗" : "!";

    /// <summary>Every problem, in document order.</summary>
    public IReadOnlyList<Problem> All { get; }

    /// <summary>
    /// Places the diagnostics of a validation on the document it checked. A diagnostic whose node is missing from the document is left out,
    /// and one without a node is about the root.
    /// </summary>
    /// <param name="document">The document that was validated.</param>
    /// <param name="validation">The validation.</param>
    public static ProblemMarks Build(ConfigDocument document, SchemaValidation validation)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(validation);
        var problems = new List<Problem>();
        foreach (SchemaDiagnostic diagnostic in validation.Diagnostics)
        {
            DocNode? node = document.Resolve(diagnostic.Node ?? document.Root.Path);
            if (node is null)
            {
                continue;
            }

            DocPart? part = null;
            int index = -1;
            if (diagnostic.Part is { } kind)
            {
                // An XML attribute has one name part and one value part each, so the attribute's index picks the right one; the other
                // kinds have a single part per node (or, for a JSON key, the one part of that kind).
                bool attribute = kind is PartKind.AttributeName or PartKind.AttributeValue;
                for (int i = 0; i < node.Parts.Count && part is null; i++)
                {
                    DocPart candidate = node.Parts[i];
                    if (candidate.Kind == kind && (!attribute || candidate.AttributeIndex == diagnostic.AttributeIndex))
                    {
                        part = candidate;
                        index = i;
                    }
                }
            }

            problems.Add(new Problem(node, part, index, diagnostic.Part, diagnostic.Severity, diagnostic.Message, part?.Start ?? node.Start));
        }

        return new ProblemMarks(problems);
    }

    // Keeps the worse of the severities. SchemaSeverity lists Error before Warning, so the worse one is the smaller.
    private static void Raise<TKey>(Dictionary<TKey, SchemaSeverity> map, TKey key, SchemaSeverity severity)
        where TKey : notnull
    {
        if (!map.TryGetValue(key, out SchemaSeverity current) || severity < current)
        {
            map[key] = severity;
        }
    }

    /// <summary>The worst severity of the problems on a node (on any of its parts, or on the node as a whole), or null when it has none.</summary>
    public SchemaSeverity? NodeSeverity(NodePath node) => _nodes.TryGetValue(node, out SchemaSeverity severity) ? severity : null;

    /// <summary>The worst severity of the problems on one part of a node, or null when that part has none.</summary>
    /// <param name="node">The node.</param>
    /// <param name="partIndex">The part's index in the node's parts.</param>
    public SchemaSeverity? PartSeverity(NodePath node, int partIndex) =>
        _parts.TryGetValue((node, partIndex), out SchemaSeverity severity) ? severity : null;

    /// <summary>True when a node below this one (a descendant) has a problem.</summary>
    /// <param name="node">The node.</param>
    public bool HasBelow(NodePath node) => _ancestors.Contains(node);

    /// <summary>The problems on a node, in document order. Empty when it has none.</summary>
    /// <param name="node">The node.</param>
    public IReadOnlyList<Problem> On(NodePath node) => _byNode.TryGetValue(node, out List<Problem>? list) ? list : [];

    /// <summary>
    /// True when a problem is about the given part: the same kind, and for an XML attribute's name or value the same attribute (the part's
    /// <see cref="DocPart.AttributeIndex"/>), so that a problem on one attribute is not shown on its neighbour.
    /// </summary>
    /// <param name="problem">The problem.</param>
    /// <param name="part">The part.</param>
    public static bool Concerns(Problem problem, DocPart part)
    {
        if (problem.Kind != part.Kind)
        {
            return false;
        }

        bool attribute = part.Kind is PartKind.AttributeName or PartKind.AttributeValue;
        return !attribute || problem.Part?.AttributeIndex == part.AttributeIndex;
    }
}
