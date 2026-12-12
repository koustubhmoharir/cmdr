namespace Csvedit.Core.Formulas;

/// <summary>Describes how a formula column is evaluated.</summary>
public enum FormulaColumnKind
{
    /// <summary>The values follow edits automatically.</summary>
    Live,

    /// <summary>The values require explicit calculation.</summary>
    Stored,
}

/// <summary>Describes a column's kind and the reason for storing it, if any.</summary>
public readonly record struct FormulaColumnClassification(FormulaColumnKind Kind, string? Reason = null);

/// <summary>Classifies bound formula columns without reading document rows.</summary>
internal static class FormulaRules
{
    /// <summary>The maximum reach and maximum number of rows in a live range.</summary>
    internal const int MaxReach = 256;

    /// <summary>A direct read of a relative interval or one absolute row in a referenced column.</summary>
    internal readonly record struct RowWindow(ColumnId Column, bool Absolute, long First, long Last, int AppliesFirst = 0, int AppliesLast = int.MaxValue - 1);

    /// <summary>A column's classification, relative reach and direct row requirements.</summary>
    internal sealed record Rule(FormulaColumn Definition, string? Reason, int Reach, IReadOnlyList<RowWindow> Windows)
    {
        /// <summary>Whether the column can be evaluated by page.</summary>
        internal bool Live => Reason is null;
    }

    /// <summary>Classifies columns in view order so each dependency already has a rule.</summary>
    internal static Dictionary<int, Rule> Classify(FormulaSet formulas, ColumnMap map)
    {
        var rules = new Dictionary<int, Rule>();
        var definitions = formulas.Columns.ToDictionary(column => column.Id);
        foreach (ColumnId column in map.View)
        {
            if (column.IsFormula && definitions.TryGetValue(column.Index, out FormulaColumn? definition))
            {
                rules.Add(column.Index, ClassifyColumn(column, definition, map, rules));
            }
        }

        return rules;
    }

    /// <summary>Enumerates earlier formula columns read by a formula, including those inside a range.</summary>
    internal static IEnumerable<int> FormulaDependencies(FormulaColumn owner, ColumnMap map)
    {
        int position = map.ViewOf(ColumnId.Formula(owner.Id));
        var pending = new Stack<FormulaNode>();
        foreach (FormulaRange range in owner.Ranges) pending.Push(range.Formula.Root);
        while (pending.TryPop(out FormulaNode? node))
        {
            if (node is ReferenceNode reference)
            {
                ColumnId target = reference.Endpoint.Column;
                int at = map.ViewOf(target);
                if (target.IsFormula && at >= 0 && at < position) yield return target.Index;
            }
            else if (node is RangeNode range)
            {
                int first = map.ViewOf(range.First.Column);
                int last = map.ViewOf(range.Last.Column);
                if (first < 0 || last < 0) continue;
                int end = Math.Min(position - 1, Math.Max(first, last));
                for (int at = Math.Min(first, last); at <= end; at++)
                {
                    if (map[at].IsFormula) yield return map[at].Index;
                }
            }
            else
            {
                node.PushChildren(pending);
            }
        }
    }

    /// <summary>Walks the expression and records its normalized row windows.</summary>
    private static Rule ClassifyColumn(ColumnId owner, FormulaColumn definition, ColumnMap map, Dictionary<int, Rule> rules)
    {
        var windows = new HashSet<RowWindow>();
        var pending = new Stack<FormulaNode>();
        long reach = 0;
        string? reason = null;
        int applicableFirst = 0, applicableLast = 0;
        foreach (FormulaRange applicable in definition.Ranges)
        {
            applicableFirst = applicable.First;
            applicableLast = applicable.Last;
            pending.Push(applicable.Formula.Root);
            while (reason is null && pending.TryPop(out FormulaNode? node))
            {
                switch (node)
                {
                    case CallNode { Name: "COLUMNTYPE" } metadata:
                        ColumnId? source = metadata.Arguments[0] switch
                        {
                            ReferenceNode r => r.Endpoint.Column,
                            RangeNode rr => rr.First.Column,
                            _ => null,
                        };
                        if (source is { IsFormula: true } id && map.TypeOf(id).Type == CsvColumnType.Auto)
                            AddWindow(id, true, 1, 100);
                        break;
                    case ReferenceNode reference:
                        FormulaRow row = reference.Endpoint.Row!.Value;
                        AddWindow(reference.Endpoint.Column, row.Absolute, row.Value, row.Value);
                        break;
                    case RangeNode range:
                        int first = map.ViewOf(range.First.Column);
                        int last = map.ViewOf(range.Last.Column);
                        if (range.First.Row is not { } top || range.Last.Row is not { } bottom)
                        {
                            reason = "whole-column range";
                        }
                        else if (top.Absolute || bottom.Absolute)
                        {
                            reason = "range with a fixed row";
                        }
                        else
                        {
                            long lo = Math.Min(top.Value, bottom.Value);
                            long hi = Math.Max(top.Value, bottom.Value);
                            if (hi - lo >= MaxReach)
                            {
                                reason = "range spans more than 256 rows";
                            }
                            else if (lo < -MaxReach || hi > MaxReach)
                            {
                                reason = "range reaches beyond 256 rows";
                            }
                            else if (first >= 0 && last >= 0)
                            {
                                for (int at = Math.Min(first, last); at <= Math.Max(first, last) && reason is null; at++)
                                {
                                    AddWindow(map[at], false, lo, hi);
                                }
                            }
                        }

                        break;
                    default:
                        node.PushChildren(pending);
                        break;
                }
            }
        }

        return reason is null ? new(definition, null, (int)reach, windows.ToArray()) : new(definition, reason, 0, []);

        // An absolute read propagates as its own interval during page planning.
        void AddWindow(ColumnId column, bool absolute, long lo, long hi)
        {
            if (column == owner)
            {
                reason = "references its own column";
                return;
            }

            if (map.ViewOf(column) < 0) return;

            windows.Add(new(column, absolute, lo, hi, applicableFirst, applicableLast));
            if (absolute) return;
            Rule? dependency = rules.GetValueOrDefault(column.Index);
            if (column.IsFormula && dependency?.Live != true) return;

            long distance = Math.Max(Math.Abs(lo), Math.Abs(hi));
            reach = Math.Max(reach, distance + (column.IsFormula ? dependency!.Reach : 0));
            if (reach > MaxReach) reason = "reach exceeds 256 rows";
        }
    }
}
