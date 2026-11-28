using System.Globalization;
using Cfgedit.Core.Model;
using Shared.Core;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The application checks (<see cref="IConfigCheck"/>) as the editor's diagnostics: each problem is placed on a node of the document's instance,
/// the problems are merged with the schema's diagnostics, and the result is in document order. See docs/hosted-cfgedit-design.md, section 3.
/// </summary>
internal static class CheckDiagnostics
{
    /// <summary>
    /// Runs the checks on the document's text and maps each problem to a diagnostic, in the order of the checks and of their problems. A check that
    /// throws gives one warning with no node instead of its problems. Never throws.
    /// </summary>
    /// <param name="checks">The checks that apply to the document's schema.</param>
    /// <param name="fullPath">The document's full path, as the checks take it.</param>
    /// <param name="document">The document (a JSON-family document).</param>
    public static IReadOnlyList<SchemaDiagnostic> Run(IReadOnlyList<IConfigCheck> checks, string fullPath, ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(checks);
        ArgumentNullException.ThrowIfNull(document);
        Instance? root = RootOf(document);
        var diagnostics = new List<SchemaDiagnostic>();
        foreach (IConfigCheck check in checks)
        {
            var found = new List<SchemaDiagnostic>();
            try
            {
                foreach (ConfigCheckProblem problem in check.Check(fullPath, document.Source.Text, CancellationToken.None))
                {
                    found.Add(Diagnostic(root, check.Name, problem));
                }
            }
            catch (Exception ex)
            {
                diagnostics.Add(new SchemaDiagnostic(null, null, SchemaSeverity.Warning, $"{check.Name} check failed: {ex.Message}", string.Empty, $"check:{check.Name}"));
                continue;
            }

            diagnostics.AddRange(found);
        }

        return diagnostics;
    }

    /// <summary>
    /// The schema's diagnostics with the checks' diagnostics added, in document order. A check diagnostic is dropped when a schema diagnostic of the same
    /// severity is on the same node (both state the same rules); a check diagnostic with no node is never dropped. The sort is stable, and the schema's
    /// diagnostics come before the checks' at one position.
    /// </summary>
    /// <param name="schema">The schema's diagnostics.</param>
    /// <param name="checks">The checks' diagnostics, from <see cref="Run"/>.</param>
    /// <param name="document">The document the diagnostics are for.</param>
    public static IReadOnlyList<SchemaDiagnostic> Merge(IReadOnlyList<SchemaDiagnostic> schema, IReadOnlyList<SchemaDiagnostic> checks, ConfigDocument document)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(checks);
        ArgumentNullException.ThrowIfNull(document);
        List<SchemaDiagnostic> kept = checks
            .Where(check => check.Node is null || !schema.Any(item => item.Severity == check.Severity && item.Node is not null && item.Node.Equals(check.Node)))
            .ToList();
        return Place(schema.Concat(kept), document);
    }

    /// <summary>
    /// The diagnostics in document order, stable: nothing is dropped or merged. Used by <see cref="Merge"/> and for a diagnostic that must stay even
    /// beside one of the same severity on its node (the host's <c>$schema</c> warning).
    /// </summary>
    /// <param name="diagnostics">The diagnostics, in the order they are to keep at one position.</param>
    /// <param name="document">The document the diagnostics are for.</param>
    public static IReadOnlyList<SchemaDiagnostic> Place(IEnumerable<SchemaDiagnostic> diagnostics, ConfigDocument document) =>
        diagnostics.OrderBy(item => SchemaValidation.PositionOf(document, item)).ToList();

    /// <summary>
    /// The node and part a pointer names in the instance. A pointer that resolves gives its value (a scalar's value part; a container has no part),
    /// or with <paramref name="onKey"/> and an existing member, the member's key part. A pointer that does not resolve gives the deepest existing
    /// value on its path. A null pointer, one that is not a JSON pointer, or no instance gives no node.
    /// </summary>
    /// <param name="root">The root instance, or null.</param>
    /// <param name="pointer">The problem's pointer, or null for the whole document.</param>
    /// <param name="onKey">True when the problem is about the member's name.</param>
    internal static (NodePath? Node, PartKind? Part) Locate(Instance? root, string? pointer, bool onKey)
    {
        if (root is null || pointer is null || !SchemaPointer.TryParseTokens(pointer, out List<string> tokens))
        {
            return (null, null);
        }

        Instance current = root;
        Instance? owner = null;
        string? key = null;
        int resolved = 0;
        foreach (string token in tokens)
        {
            Instance? next = Step(current, token);
            if (next is null)
            {
                break;
            }

            owner = current;
            key = token;
            current = next;
            resolved++;
        }

        if (resolved == tokens.Count && onKey && owner is { Kind: InstanceKind.Object } && key is not null)
        {
            // The last member with the key, as the schema diagnostics place a member (SchemaDiagnostics.AddMember).
            for (int index = owner.Members.Count - 1; index >= 0; index--)
            {
                InstanceMember member = owner.Members[index];
                if (member.Key == key && member.Node is not null)
                {
                    return (member.Node, PartKind.Key);
                }
            }
        }

        PartKind? part = current.Kind is InstanceKind.Object or InstanceKind.Array ? null : PartKind.Value;
        return (current.Node, part);
    }

    // The diagnostic of one problem: the check's severity, the check's name in the message, the pointer as the location.
    private static SchemaDiagnostic Diagnostic(Instance? root, string checkName, ConfigCheckProblem problem)
    {
        (NodePath? node, PartKind? part) = Locate(root, problem.Pointer, problem.OnKey);
        SchemaSeverity severity = problem.Severity == ConfigCheckSeverity.Error ? SchemaSeverity.Error : SchemaSeverity.Warning;
        return new SchemaDiagnostic(node, part, severity, $"{checkName}: {problem.Message}", problem.Pointer ?? string.Empty, $"check:{checkName}");
    }

    // The member or item one token below the current instance, or null when there is none.
    private static Instance? Step(Instance current, string token)
    {
        if (current.Kind == InstanceKind.Object)
        {
            return current.TryGetMember(token, out Instance? member) ? member : null;
        }

        if (current.Kind == InstanceKind.Array
            && int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
            && index < current.Items.Count)
        {
            return current.Items[index];
        }

        return null;
    }

    // The root instance of a JSON document. A document that cannot be viewed gives no root, so its problems have no node.
    private static Instance? RootOf(ConfigDocument document)
    {
        try
        {
            return InstanceView.FromDocument(document);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
