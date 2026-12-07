using System.Text;
using System.Text.RegularExpressions;

namespace Csvedit.Core.Csv;

/// <summary>How a search text is matched against a field.</summary>
public enum CsvSearchMode { Contains, Prefix, Suffix, Exact, Regex }

/// <summary>A matched range of a field, for highlighting.</summary>
public readonly record struct CsvHighlight(int Start, int Length);

/// <summary>A text or regex search over selected columns of a record.</summary>
public sealed class CsvSearch
{
    private static readonly TimeSpan DefaultRegexTimeout = TimeSpan.FromSeconds(1);

    private readonly string _text;
    private readonly CsvSearchMode _mode;
    private readonly StringComparison _comparison;
    private readonly HashSet<int>? _columns;
    private readonly Regex? _regex;

    /// <param name="columns">0-based columns to search; null searches all columns.</param>
    public CsvSearch(string text, CsvSearchMode mode, bool caseSensitive, IReadOnlyList<int>? columns, TimeSpan? regexTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0 && mode != CsvSearchMode.Exact)
            throw new ArgumentException("Only an Exact search may have empty text.", nameof(text));
        if (columns?.Any(c => c < 0) == true)
            throw new ArgumentOutOfRangeException(nameof(columns), "Column indexes must not be negative.");

        _text = text;
        _mode = mode;
        _comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        _columns = columns == null ? null : new HashSet<int>(columns);
        if (mode == CsvSearchMode.Regex) _regex = CreateRegex(text, caseSensitive, regexTimeout ?? DefaultRegexTimeout);
    }

    public bool AppliesTo(int column) => _columns == null || _columns.Contains(column);

    public bool IsFieldMatch(string field) => _mode switch
    {
        CsvSearchMode.Contains => field.Contains(_text, _comparison),
        CsvSearchMode.Prefix => field.StartsWith(_text, _comparison),
        CsvSearchMode.Suffix => field.EndsWith(_text, _comparison),
        CsvSearchMode.Exact => string.Equals(field, _text, _comparison),
        _ => _regex!.IsMatch(field),
    };

    /// <summary>True when any applicable field matches. Fields beyond the record's own count are never reached.</summary>
    public bool IsMatch(IReadOnlyList<string> fields)
    {
        for (int i = 0; i < fields.Count; i++)
            if (AppliesTo(i) && IsFieldMatch(fields[i])) return true;
        return false;
    }

    /// <summary>The matched ranges of a field, ascending and non-overlapping; empty when the field does not match.</summary>
    public IReadOnlyList<CsvHighlight> Highlights(string field)
    {
        if (!IsFieldMatch(field)) return [];
        var highlights = new List<CsvHighlight>();
        switch (_mode)
        {
            case CsvSearchMode.Contains:
                for (int at = field.IndexOf(_text, _comparison); at >= 0; at = field.IndexOf(_text, at + _text.Length, _comparison))
                    highlights.Add(new CsvHighlight(at, _text.Length));
                break;
            case CsvSearchMode.Prefix:
                highlights.Add(new CsvHighlight(0, _text.Length));
                break;
            case CsvSearchMode.Suffix:
                highlights.Add(new CsvHighlight(field.Length - _text.Length, _text.Length));
                break;
            case CsvSearchMode.Exact:
                if (field.Length > 0) highlights.Add(new CsvHighlight(0, field.Length));
                break;
            default:
                foreach (Match match in _regex!.Matches(field))
                    if (match.Length > 0) highlights.Add(new CsvHighlight(match.Index, match.Length));
                break;
        }
        return highlights;
    }

    /// <summary>The field with its matches replaced; the field itself when it does not match.</summary>
    public string Replace(string field, string replacement)
    {
        if (!IsFieldMatch(field)) return field;
        return _mode switch
        {
            CsvSearchMode.Contains => field.Replace(_text, replacement, _comparison),
            CsvSearchMode.Prefix => replacement + field[_text.Length..],
            CsvSearchMode.Suffix => field[..^_text.Length] + replacement,
            CsvSearchMode.Exact => replacement,
            _ => _regex!.Replace(field, replacement),
        };
    }

    private static Regex CreateRegex(string pattern, bool caseSensitive, TimeSpan timeout)
    {
        var options = RegexOptions.CultureInvariant | (caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
        try
        {
            return new Regex(pattern, options, timeout);
        }
        catch (RegexParseException ex)
        {
            throw new ArgumentException(ex.Message, ex);
        }
    }
}
