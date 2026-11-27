namespace Cfgedit.Core.Schema;

/// <summary>
/// A set of Unicode code points, kept as sorted, disjoint, non-adjacent inclusive ranges. Every class, escape and property of an
/// ECMA-262 pattern becomes one of these, and <see cref="EcmaRegex"/> writes each one out for .NET. Code points are whole code points:
/// a surrogate pair is one member, which the writer turns back into a pair.
/// </summary>
internal sealed class CodePointSet
{
    /// <summary>The largest code point.</summary>
    public const int MaxCodePoint = 0x10FFFF;

    /// <summary>The empty set.</summary>
    public static readonly CodePointSet Empty = new([]);

    /// <summary>Every code point.</summary>
    public static readonly CodePointSet All = new([(0, MaxCodePoint)]);

    private readonly (int Lo, int Hi)[] _ranges;

    private CodePointSet((int Lo, int Hi)[] ranges)
    {
        _ranges = ranges;
    }

    /// <summary>The ranges in ascending order, each inclusive.</summary>
    public IReadOnlyList<(int Lo, int Hi)> Ranges => _ranges;

    /// <summary>True when the set has no member.</summary>
    public bool IsEmpty => _ranges.Length == 0;

    /// <summary>The set of one code point.</summary>
    public static CodePointSet Single(int codePoint) => new([(codePoint, codePoint)]);

    /// <summary>The set of the code points from <paramref name="lo"/> to <paramref name="hi"/>, inclusive. Empty when lo is above hi.</summary>
    public static CodePointSet Range(int lo, int hi) => lo > hi ? Empty : new([(lo, hi)]);

    /// <summary>The set of the given ranges, which may overlap and be in any order.</summary>
    public static CodePointSet FromRanges(IEnumerable<(int Lo, int Hi)> ranges)
    {
        var sorted = ranges.OrderBy(range => range.Lo).ToList();
        var merged = new List<(int Lo, int Hi)>(sorted.Count);
        foreach ((int lo, int hi) in sorted)
        {
            if (merged.Count > 0 && lo <= merged[^1].Hi + 1)
            {
                merged[^1] = (merged[^1].Lo, Math.Max(merged[^1].Hi, hi));
            }
            else
            {
                merged.Add((lo, hi));
            }
        }

        return new CodePointSet(merged.ToArray());
    }

    /// <summary>The members of either set.</summary>
    public CodePointSet Union(CodePointSet other) => FromRanges(_ranges.Concat(other._ranges));

    /// <summary>The code points that are not members, from 0 to <see cref="MaxCodePoint"/>.</summary>
    public CodePointSet Complement()
    {
        var gaps = new List<(int Lo, int Hi)>();
        int next = 0;
        foreach ((int lo, int hi) in _ranges)
        {
            if (lo > next)
            {
                gaps.Add((next, lo - 1));
            }

            next = hi + 1;
        }

        if (next <= MaxCodePoint)
        {
            gaps.Add((next, MaxCodePoint));
        }

        return new CodePointSet(gaps.ToArray());
    }

    /// <summary>The members within <paramref name="lo"/> to <paramref name="hi"/>, inclusive.</summary>
    public CodePointSet Clip(int lo, int hi)
    {
        var clipped = new List<(int Lo, int Hi)>();
        foreach ((int a, int b) in _ranges)
        {
            int from = Math.Max(a, lo);
            int to = Math.Min(b, hi);
            if (from <= to)
            {
                clipped.Add((from, to));
            }
        }

        return new CodePointSet(clipped.ToArray());
    }
}
