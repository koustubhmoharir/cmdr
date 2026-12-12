using System.Collections;
using System.Collections.Immutable;

namespace Csvedit.Core.Formulas;

/// <summary>An inclusive interval of data rows sharing one bound formula.</summary>
public readonly record struct FormulaRange(int First, int Last, Formula Formula);

/// <summary>Immutable, ordered nonoverlapping formula intervals. Missing rows are blank.</summary>
public sealed class FormulaRanges : IEnumerable<FormulaRange>
{
    internal const int MaxRow = int.MaxValue - 1;
    private readonly ImmutableArray<FormulaRange> _ranges;
    internal static FormulaRanges Empty { get; } = new([]);
    private FormulaRanges(ImmutableArray<FormulaRange> ranges) => _ranges = ranges;

    internal static FormulaRanges Create(IEnumerable<FormulaRange> ranges)
    {
        var result = new List<FormulaRange>();
        foreach (var range in ranges.OrderBy(r => r.First))
        {
            if (range.First > range.Last) continue;
            if (result.Count > 0 && result[^1].Last + 1 == range.First && ReferenceEquals(result[^1].Formula, range.Formula))
                result[^1] = result[^1] with { Last = range.Last };
            else result.Add(range);
        }
        return result.Count == 0 ? Empty : new(result.ToImmutableArray());
    }

    internal Formula? At(int row)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        int low = 0, high = _ranges.Length - 1;
        while (low <= high)
        {
            int mid = low + (high - low) / 2;
            var range = _ranges[mid];
            if (row < range.First) high = mid - 1;
            else if (row > range.Last) low = mid + 1;
            else return range.Formula;
        }
        return null;
    }

    internal FormulaRanges Set(int first, int last, Formula? formula)
    {
        var items = new List<FormulaRange>();
        foreach (var r in _ranges)
        {
            if (r.Last < first || r.First > last) items.Add(r);
            else
            {
                if (r.First < first) items.Add(r with { Last = first - 1 });
                if (r.Last > last) items.Add(r with { First = last + 1 });
            }
        }
        if (formula is not null) items.Add(new(first, last, formula));
        var updated = Create(items);
        return Same(updated) ? this : updated;
    }

    internal FormulaRanges InsertRows(int at, int count)
    {
        var items = new List<FormulaRange>();
        foreach (var r in _ranges)
        {
            if (r.First < at) items.Add(r with { Last = Math.Min(r.Last, at - 1) });
            long first = Math.Max(r.First, at) + (long)count;
            long last = Math.Min((long)r.Last + count, MaxRow);
            if (first <= last) items.Add(new((int)first, (int)last, r.Formula));
        }
        var updated = Create(items);
        return Same(updated) ? this : updated;
    }

    internal FormulaRanges DeleteRows(int at, int count)
    {
        long end = (long)at + count;
        var items = new List<FormulaRange>();
        foreach (var r in _ranges)
        {
            if (r.First < at) items.Add(r with { Last = Math.Min(r.Last, at - 1) });
            long first = Math.Max((long)r.First, end);
            if (first <= r.Last) items.Add(new((int)(first - count), r.Last - count, r.Formula));
        }
        var updated = Create(items);
        return Same(updated) ? this : updated;
    }

    internal FormulaRanges MoveRows(int at, int count, int destination)
    {
        if (at == destination) return this;
        var selected = Slice(at, count);
        var result = DeleteRows(at, count).InsertRows(destination, count);
        var updated = result.Paste(destination, selected);
        return Same(updated) ? this : updated;
    }

    internal FormulaRanges DuplicateRows(int at, int count)
    {
        var selected = Slice(at, count);
        long destination = (long)at + count;
        if (destination > MaxRow) return this;
        var updated = InsertRows((int)destination, count).Paste((int)destination, selected);
        return Same(updated) ? this : updated;
    }

    private List<FormulaRange> Slice(int at, int count)
    {
        long end = (long)at + count - 1;
        return _ranges.Where(r => r.Last >= at && r.First <= end)
            .Select(r => new FormulaRange(Math.Max(r.First, at) - at, (int)(Math.Min(r.Last, end) - at), r.Formula)).ToList();
    }

    private FormulaRanges Paste(int at, List<FormulaRange> selected)
    {
        var items = _ranges.ToList();
        foreach (var r in selected)
        {
            long first = (long)at + r.First;
            if (first <= MaxRow) items.Add(new((int)first, (int)Math.Min((long)at + r.Last, MaxRow), r.Formula));
        }
        return Create(items);
    }

    internal FormulaRanges Rewrite(Func<ColumnId, ColumnId?> map, Dictionary<Formula, Formula> cache)
    {
        var changed = false;
        var result = _ranges.Select(range =>
        {
            if (!cache.TryGetValue(range.Formula, out var formula))
                cache[range.Formula] = formula = FormulaRewriter.Rewrite(range.Formula, map);
            changed |= !ReferenceEquals(formula, range.Formula);
            return range with { Formula = formula };
        }).ToArray();
        return changed ? Create(result) : this;
    }

    private bool Same(FormulaRanges other) => _ranges.SequenceEqual(other._ranges);
    public IEnumerator<FormulaRange> GetEnumerator() => ((IEnumerable<FormulaRange>)_ranges).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
