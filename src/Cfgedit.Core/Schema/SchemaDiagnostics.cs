using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Cfgedit.Core.Model;

namespace Cfgedit.Core.Schema;

/// <summary>
/// Turns an <see cref="EvaluationResult"/> into the diagnostics the editor shows, placed on the tree nodes of the instance. It does three
/// things the raw errors do not: a failed <c>anyOf</c> or <c>oneOf</c> is replaced by the errors of its best branch (recursively), a member
/// name error (<c>additionalProperties: false</c>, <c>unevaluatedProperties: false</c>, <c>propertyNames</c>) is placed on each offending
/// member's key, and the duplicate keys of the instance are warned about. The result is in document order: by the start of each place,
/// errors before warnings there, then by message text.
/// </summary>
public static class SchemaDiagnostics
{
    private const string DuplicateKeyMessage = "duplicate key; most readers use the last one";

    /// <summary>
    /// The diagnostics of one evaluation. Never throws for an evaluator result: an unexpected shape reads as "fails &lt;keyword&gt;".
    /// </summary>
    /// <param name="result">The evaluation of <paramref name="root"/>.</param>
    /// <param name="root">The instance that was evaluated; its members and items give the nodes the errors are placed on.</param>
    public static IReadOnlyList<SchemaDiagnostic> From(EvaluationResult result, Instance root)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(root);

        var pending = new List<Pending>();
        foreach (SchemaError error in result.Errors)
        {
            foreach (SchemaError leaf in Leaves(error))
            {
                Place(leaf, root, pending);
            }
        }

        AddDuplicateKeys(root, string.Empty, pending);

        // Errors (severity 0) come before warnings (1) at one place. The sort is stable, so equal items keep evaluation order.
        return pending
            .OrderBy(item => item.Start)
            .ThenBy(item => item.Diagnostic.Severity)
            .ThenBy(item => item.Diagnostic.Message, StringComparer.Ordinal)
            .Select(item => item.Diagnostic)
            .ToList();
    }

    // ----- Best branch -----

    // The errors that a failed error stands for: the error itself, or for a failed anyOf / oneOf, the errors of its best branch (recursively).
    // Warnings inside a failed branch are dropped with it. A failed branch with no error left keeps the keyword's own error.
    private static IEnumerable<SchemaError> Leaves(SchemaError error)
    {
        bool branching = error.Keyword is "anyOf" or "oneOf";
        if (error.Severity != SchemaSeverity.Error || error.CustomMessage is not null || !branching || error.Detail.Branches.Count == 0)
        {
            yield return error;
            yield break;
        }

        // Two or more passing branches of oneOf is one diagnostic, naming them.
        if (error.Keyword == "oneOf" && error.Detail.ValidBranches.Count > 1)
        {
            yield return error;
            yield break;
        }

        if (MergedTypeError(error) is { } merged)
        {
            yield return merged;
            yield break;
        }

        var leaves = new List<SchemaError>();
        foreach (SchemaError inner in Errors(error.Detail.Branches[BestBranch(error)]))
        {
            leaves.AddRange(Leaves(inner));
        }

        if (leaves.Count == 0)
        {
            yield return error;
            yield break;
        }

        foreach (SchemaError leaf in leaves)
        {
            yield return leaf;
        }
    }

    // A failed branch's score: whether a const discriminator failed at the instance or one of its direct members, then the number of errors,
    // then the depth of the deepest error. The first branch wins a tie.
    private readonly record struct Score(bool DiscriminatorFailed, int Count, int Depth);

    private static int BestBranch(SchemaError error)
    {
        int best = 0;
        Score bestScore = default;
        for (int index = 0; index < error.Detail.Branches.Count; index++)
        {
            List<SchemaError> errors = Errors(error.Detail.Branches[index]);
            var score = new Score(
                errors.Any(item => IsDiscriminatorFailure(item) && IsDiscriminatorPlace(item.InstanceLocation, error.InstanceLocation)),
                errors.Count,
                errors.Count == 0 ? -1 : errors.Max(item => Depth(item.InstanceLocation)));
            if (index == 0 || IsBetter(score, bestScore))
            {
                best = index;
                bestScore = score;
            }
        }

        return best;
    }

    private static bool IsBetter(Score candidate, Score current)
    {
        if (candidate.DiscriminatorFailed != current.DiscriminatorFailed)
        {
            return !candidate.DiscriminatorFailed;
        }

        if (candidate.Count != current.Count)
        {
            return candidate.Count < current.Count;
        }

        return candidate.Depth > current.Depth;
    }

    // A const failure, or an enum failure whose enum has exactly one value (a const in disguise), is a discriminator that did not match.
    // Any other enum failure is an ordinary error.
    private static bool IsDiscriminatorFailure(SchemaError error) =>
        error.Keyword == "const" || (error.Keyword == "enum" && error.Detail.Allowed.Count == 1);

    // True for the instance itself or one of its direct members (a pointer one token below the parent).
    private static bool IsDiscriminatorPlace(string location, string parent)
    {
        if (location == parent)
        {
            return true;
        }

        if (!location.StartsWith(parent + "/", StringComparison.Ordinal))
        {
            return false;
        }

        return location.IndexOf('/', parent.Length + 1) < 0;
    }

    // When every branch fails only on type at the instance itself, one type error names all the types, in branch order.
    private static SchemaError? MergedTypeError(SchemaError error)
    {
        var names = new List<string>();
        SchemaError? first = null;
        foreach (IReadOnlyList<SchemaError> branch in error.Detail.Branches)
        {
            List<SchemaError> errors = Errors(branch);
            if (errors.Count != 1
                || errors[0].Keyword != "type"
                || errors[0].InstanceLocation != error.InstanceLocation
                || errors[0].CustomMessage is not null)
            {
                return null;
            }

            first ??= errors[0];
            foreach (string name in errors[0].Detail.Names)
            {
                if (!names.Contains(name, StringComparer.Ordinal))
                {
                    names.Add(name);
                }
            }
        }

        return first is null || names.Count == 0 ? null : first with { Detail = new SchemaErrorDetail { Names = names } };
    }

    private static List<SchemaError> Errors(IReadOnlyList<SchemaError> errors) =>
        errors.Where(item => item.Severity == SchemaSeverity.Error).ToList();

    private static int Depth(string pointer)
    {
        int depth = 0;
        foreach (char character in pointer)
        {
            if (character == '/')
            {
                depth++;
            }
        }

        return depth;
    }

    // ----- Placement -----

    private sealed record Pending(SchemaDiagnostic Diagnostic, int Start);

    private static void Place(SchemaError error, Instance root, List<Pending> pending)
    {
        // A name that propertyNames checked: the instance is a string made for the check, not a node, and the object is at the location.
        if (IsPropertyNameError(error, root, out Instance? nameOwner))
        {
            AddMember(pending, error, nameOwner, error.Instance.String!, SchemaMessages.Text(error));
            return;
        }

        bool disallowsNames = error.Keyword is "additionalProperties" or "unevaluatedProperties";
        if (disallowsNames && error.Detail.Names.Count > 0 && error.Instance.Kind == InstanceKind.Object)
        {
            foreach (string name in error.Detail.Names.Distinct(StringComparer.Ordinal))
            {
                AddMember(pending, error, error.Instance, name, error.CustomMessage ?? SchemaMessages.PropertyNotAllowed(name));
            }

            return;
        }

        AddValue(pending, error, error.Instance, SchemaMessages.Text(error));
    }

    private static bool IsPropertyNameError(SchemaError error, Instance root, [NotNullWhen(true)] out Instance? owner)
    {
        owner = null;
        if (error.Instance.Kind != InstanceKind.String || error.Instance.Node is not null)
        {
            return false;
        }

        Instance? location = ResolvePointer(root, error.InstanceLocation);
        if (location is null || location.Kind != InstanceKind.Object)
        {
            return false;
        }

        owner = location;
        return true;
    }

    // The member with the name, the last one with that key as validation reads it. Without one, the message goes on the object.
    private static void AddMember(List<Pending> pending, SchemaError error, Instance owner, string name, string message)
    {
        for (int index = owner.Members.Count - 1; index >= 0; index--)
        {
            InstanceMember member = owner.Members[index];
            if (member.Key == name)
            {
                pending.Add(new Pending(
                    new SchemaDiagnostic(
                        member.Node,
                        PartKind.Key,
                        error.Severity,
                        message,
                        SchemaPointer.Append(error.InstanceLocation, name),
                        error.KeywordLocation),
                    member.KeyStart));
                return;
            }
        }

        AddValue(pending, error, owner, message);
    }

    // A message on a value: a scalar's value part, or a container's row.
    private static void AddValue(List<Pending> pending, SchemaError error, Instance value, string message)
    {
        PartKind? part = value.Kind is InstanceKind.Object or InstanceKind.Array ? null : PartKind.Value;
        pending.Add(new Pending(
            new SchemaDiagnostic(value.Node, part, error.Severity, message, error.InstanceLocation, error.KeywordLocation),
            value.Start));
    }

    // The value at a JSON pointer of the root, with the last member for a repeated key, or null when the pointer names nothing.
    private static Instance? ResolvePointer(Instance root, string pointer)
    {
        if (!SchemaPointer.TryParseTokens(pointer, out List<string> tokens))
        {
            return null;
        }

        Instance current = root;
        foreach (string token in tokens)
        {
            if (current.Kind == InstanceKind.Object)
            {
                if (!current.TryGetMember(token, out Instance? next))
                {
                    return null;
                }

                current = next;
            }
            else if (current.Kind == InstanceKind.Array
                && int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                && index < current.Items.Count)
            {
                current = current.Items[index];
            }
            else
            {
                return null;
            }
        }

        return current;
    }

    // Every repeated key in the instance, at any depth, is a warning on its key. The member's location is its pointer.
    private static void AddDuplicateKeys(Instance value, string location, List<Pending> pending)
    {
        if (value.Kind == InstanceKind.Object)
        {
            foreach (InstanceMember member in value.Members)
            {
                string memberLocation = SchemaPointer.Append(location, member.Key);
                if (member.IsDuplicate)
                {
                    pending.Add(new Pending(
                        new SchemaDiagnostic(member.Node, PartKind.Key, SchemaSeverity.Warning, DuplicateKeyMessage, memberLocation, string.Empty),
                        member.KeyStart));
                }

                AddDuplicateKeys(member.Value, memberLocation, pending);
            }
        }
        else if (value.Kind == InstanceKind.Array)
        {
            for (int index = 0; index < value.Items.Count; index++)
            {
                AddDuplicateKeys(value.Items[index], SchemaPointer.Append(location, index), pending);
            }
        }
    }
}
