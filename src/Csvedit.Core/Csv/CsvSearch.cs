using Shared.Core;

namespace Csvedit.Core.Csv;

/// <summary>A matched range of a field, for highlighting.</summary>
public readonly record struct CsvHighlight(int Start, int Length);

/// <summary>
/// Thrown by the whole-file operations (Scan, Count, ReplaceAll) when the search pattern times out. A timed-out pattern
/// finds nothing from then on, so the operation stops instead of silently giving a wrong result.
/// </summary>
public sealed class CsvSearchTimeoutException : TimeoutException
{
    public CsvSearchTimeoutException() : base("The search pattern timed out.")
    {
    }
}

/// <summary>A search over selected columns of a record, matched by a <see cref="SearchPattern"/>.</summary>
public sealed class CsvSearch
{
    private readonly SearchPattern _pattern;
    private readonly HashSet<int>? _columns;

    /// <param name="columns">0-based columns to search; null searches all columns.</param>
    public CsvSearch(SearchPattern pattern, IReadOnlyList<int>? columns)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        if (columns?.Any(c => c < 0) == true)
            throw new ArgumentOutOfRangeException(nameof(columns), "Column indexes must not be negative.");

        _pattern = pattern;
        _columns = columns == null ? null : new HashSet<int>(columns);
    }

    /// <summary>True when the search pattern has timed out; from then on it finds nothing.</summary>
    public bool TimedOut => _pattern.TimedOut;

    public bool AppliesTo(int column) => _columns == null || _columns.Contains(column);

    public bool IsFieldMatch(string field) => _pattern.Count(field) > 0;

    /// <summary>True when any applicable field matches. Fields beyond the record's own count are never reached.</summary>
    public bool IsMatch(IReadOnlyList<string> fields)
    {
        for (int i = 0; i < fields.Count; i++)
            if (AppliesTo(i) && IsFieldMatch(fields[i])) return true;
        return false;
    }

    /// <summary>The matched ranges of a field, ascending and non-overlapping; empty when the field does not match.</summary>
    public IReadOnlyList<CsvHighlight> Highlights(string field) =>
        _pattern.Matches(field).Select(match => new CsvHighlight(match.Start, match.Length)).ToList();

    /// <summary>The field with its matches replaced, as <see cref="SearchPattern.Replace"/>; the field itself when it does not match.</summary>
    public string Replace(string field, string replacement) => _pattern.Replace(field, replacement);
}
