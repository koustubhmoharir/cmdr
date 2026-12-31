namespace Termex;

/// <summary>
/// The offsets of a source text and of the same text with other whitespace between its tokens: the runs of characters that were copied, in order.
/// An offset in whitespace that was dropped or inserted maps to the next copied character, or to the end.
/// </summary>
internal sealed class OffsetMap
{
    private readonly IReadOnlyList<CopiedRun> _runs;
    private readonly int _sourceLength;
    private readonly int _formattedLength;

    internal OffsetMap(IReadOnlyList<CopiedRun> runs, int sourceLength, int formattedLength)
    {
        _runs = runs;
        _sourceLength = sourceLength;
        _formattedLength = formattedLength;
    }

    /// <summary>The copied runs, in the order of both texts.</summary>
    internal IReadOnlyList<CopiedRun> Runs => _runs;

    /// <summary>The offset in the formatted text of an offset of the source.</summary>
    internal int ToFormatted(int source) => Map(source, fromSource: true);

    /// <summary>The offset in the source of an offset of the formatted text.</summary>
    internal int ToSource(int formatted) => Map(formatted, fromSource: false);

    private int Map(int offset, bool fromSource)
    {
        // The first run that ends after the offset.
        int low = 0;
        int high = _runs.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            CopiedRun candidate = _runs[middle];
            if ((fromSource ? candidate.Source : candidate.Formatted) + candidate.Length <= offset) low = middle + 1;
            else high = middle;
        }

        if (low == _runs.Count) return fromSource ? _formattedLength : _sourceLength;
        CopiedRun run = _runs[low];
        int within = Math.Max(0, offset - (fromSource ? run.Source : run.Formatted));
        return (fromSource ? run.Formatted : run.Source) + within;
    }
}

/// <summary>A run of characters that is the same in a source text and in its formatted text.</summary>
/// <param name="Source">The offset of the run in the source.</param>
/// <param name="Formatted">The offset of the run in the formatted text.</param>
/// <param name="Length">The number of characters of the run.</param>
internal readonly record struct CopiedRun(int Source, int Formatted, int Length);
