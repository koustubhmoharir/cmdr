using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Shared.Core;

/// <summary>
/// A cheap test on the raw bytes or characters of a file that finds the positions where a match may begin. Every line
/// that holds a real match contains such a position, so a content search verifies only the lines that the prefilter
/// returns. It may return lines that do not match, but it never drops one that does.
/// </summary>
/// <remarks>
/// <para>
/// The needle is the query text, or the literal that <see cref="RegexLiteral.Required"/> finds in a regex. Whole word does not
/// change it, because verification handles that. A needle with a line break, a U+FFFD or no usable literal gives no prefilter:
/// <see cref="IsEmpty"/> is then true and every line is a candidate.
/// </para>
/// <para>
/// Case-sensitive, the needle's UTF-8 bytes (or characters) are searched with the vectorized ordinal search. Case-insensitive,
/// the regex engine treats some non-ASCII characters as equal to ASCII letters: the Kelvin sign equals <c>k</c>, for example.
/// Those equalities are derived from the engine, not listed here. A needle character is safe when the engine matches no
/// non-ASCII character to it. The prefilter needle is the longest run of safe characters, which is then ASCII and can be
/// searched ASCII-case-insensitively without missing anything.
/// </para>
/// </remarks>
public sealed class ContentPrefilter
{
    /// <summary>The characters that can never be part of a matching line: a line has no line break, and U+FFFD is not a decoded value of a needle.</summary>
    private static readonly char[] Unmatchable = ['\n', '\uFFFD'];

    /// <summary>The letters in the order of how common they are in text. A later letter is rarer, so it is the better pivot for a search.</summary>
    private const string LettersByFrequency = "etaoinshrdlucmfwypvbgkqjxz";

    /// <summary>Every non-ASCII, non-surrogate BMP character, in one string. The engine's case equivalences are checked against it.</summary>
    private static readonly Lazy<string> NonAsciiBmp = new(BuildNonAsciiBmp);

    /// <summary>Per character: whether the engine, ignoring case, matches some non-ASCII character to it. Computed once per character.</summary>
    private static readonly ConcurrentDictionary<char, bool> HasNonAsciiEquivalent = new();

    private readonly bool _caseInsensitive;

    // Case-sensitive: the needle's UTF-8 bytes. Case-insensitive: the ASCII-lowercased prefilter needle as bytes.
    private readonly byte[] _bytes;

    // The prefilter needle as characters. Case-insensitive, it is the run with its original case.
    private readonly string _chars;

    // Case-insensitive only: the byte to search for first, at index _pivot of the run, and both of its cases.
    private readonly int _pivot;
    private readonly SearchValues<byte>? _pivotValues;

    private ContentPrefilter(bool caseInsensitive, byte[] bytes, string chars, int pivot, SearchValues<byte>? pivotValues)
    {
        _caseInsensitive = caseInsensitive;
        _bytes = bytes;
        _chars = chars;
        _pivot = pivot;
        _pivotValues = pivotValues;
    }

    /// <summary>True when there is no prefilter, so every line is a candidate. <see cref="IndexIn(ReadOnlySpan{byte})"/> then returns 0 for any non-empty span.</summary>
    public bool IsEmpty => _bytes.Length == 0;

    /// <summary>
    /// Builds the prefilter for a query. The regex engine's case rules are read once per character and cached, so the cost is
    /// paid once per process.
    /// </summary>
    /// <param name="query">The query. Its regex flag decides whether the needle is the text itself or a literal taken from it.</param>
    /// <exception cref="ArgumentNullException"><c>query.Text</c> is <c>null</c>.</exception>
    public static ContentPrefilter Create(SearchQuery query)
    {
        ArgumentNullException.ThrowIfNull(query.Text);

        if (query.Text.Length == 0)
        {
            return Empty();
        }

        string? needle = query.Regex ? RegexLiteral.Required(query.Text) : query.Text;
        if (needle is null || needle.Length == 0 || needle.IndexOfAny(Unmatchable) >= 0)
        {
            return Empty();
        }

        if (query.CaseSensitive)
        {
            return new ContentPrefilter(caseInsensitive: false, Encoding.UTF8.GetBytes(needle), needle, 0, null);
        }

        string run = LongestSafeRun(needle);
        if (run.Length == 0)
        {
            return Empty();
        }

        int pivot = RarestIndex(run);
        char pivotChar = run[pivot];
        SearchValues<byte> pivotValues = char.IsAsciiLetter(pivotChar)
            ? SearchValues.Create(new[] { (byte)char.ToLowerInvariant(pivotChar), (byte)char.ToUpperInvariant(pivotChar) })
            : SearchValues.Create(new[] { (byte)pivotChar });

        byte[] lowerBytes = new byte[run.Length];
        for (int i = 0; i < run.Length; i++)
        {
            lowerBytes[i] = LowerAscii((byte)run[i]);
        }

        return new ContentPrefilter(caseInsensitive: true, lowerBytes, run, pivot, pivotValues);
    }

    /// <summary>
    /// The index of the first position in <paramref name="utf8"/> where the prefilter needle may begin, or -1 when there is
    /// none. The needle is found in the bytes as UTF-8, so a line break in the file is never part of it.
    /// </summary>
    /// <param name="utf8">A span of UTF-8 bytes, usually a run of whole lines.</param>
    public int IndexIn(ReadOnlySpan<byte> utf8)
    {
        if (IsEmpty)
        {
            return utf8.IsEmpty ? -1 : 0;
        }

        return _caseInsensitive ? IndexOfAsciiIgnoreCase(utf8) : utf8.IndexOf(_bytes);
    }

    /// <summary>
    /// The index of the first position in <paramref name="text"/> where the prefilter needle may begin, or -1 when there is
    /// none. Used for text that is already decoded, such as UTF-16 files.
    /// </summary>
    /// <param name="text">A span of decoded characters.</param>
    public int IndexIn(ReadOnlySpan<char> text)
    {
        if (IsEmpty)
        {
            return text.IsEmpty ? -1 : 0;
        }

        return text.IndexOf(_chars.AsSpan(), _caseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>
    /// The same search for a span of code units of either kind, so one line loop serves UTF-8 bytes and UTF-16 characters.
    /// The type test is resolved by the JIT, once per instantiation.
    /// </summary>
    /// <typeparam name="T">A byte or a char.</typeparam>
    /// <param name="units">The units to search.</param>
    internal int IndexInUnits<T>(ReadOnlySpan<T> units) where T : unmanaged
    {
        if (typeof(T) == typeof(byte))
        {
            return IndexIn(MemoryMarshal.Cast<T, byte>(units));
        }

        if (typeof(T) == typeof(char))
        {
            return IndexIn(MemoryMarshal.Cast<T, char>(units));
        }

        throw new NotSupportedException("A content prefilter searches bytes or characters only.");
    }

    /// <summary>The prefilter for a query that has no usable needle: every line is a candidate.</summary>
    private static ContentPrefilter Empty()
    {
        return new ContentPrefilter(caseInsensitive: false, Array.Empty<byte>(), string.Empty, 0, null);
    }

    /// <summary>
    /// The longest run of needle characters that are safe for an ASCII case-insensitive search. A run of equal length keeps the
    /// first. Returns an empty string when no character is safe.
    /// </summary>
    private static string LongestSafeRun(string needle)
    {
        int bestStart = 0;
        int bestLength = 0;
        int runStart = 0;
        for (int i = 0; i <= needle.Length; i++)
        {
            if (i < needle.Length && IsSafe(needle[i]))
            {
                continue;
            }

            if (i - runStart > bestLength)
            {
                bestStart = runStart;
                bestLength = i - runStart;
            }

            runStart = i + 1;
        }

        return needle.Substring(bestStart, bestLength);
    }

    /// <summary>
    /// True when the regex engine, ignoring case, matches no non-ASCII character to <paramref name="c"/>. Such a character
    /// stands for only itself and its ASCII case partner, so an ASCII search finds every occurrence of it.
    /// </summary>
    private static bool IsSafe(char c)
    {
        return c < 128 && !HasNonAsciiEquivalent.GetOrAdd(c, ComputeHasNonAsciiEquivalent);
    }

    /// <summary>Asks the engine, ignoring case as the search does, whether any character of <see cref="NonAsciiBmp"/> matches <paramref name="c"/>.</summary>
    private static bool ComputeHasNonAsciiEquivalent(char c)
    {
        var single = new Regex(Regex.Escape(c.ToString()), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return single.IsMatch(NonAsciiBmp.Value);
    }

    /// <summary>The index in the run of the character that is expected to be rarest. Digits and punctuation are rarest, as they have no case.</summary>
    private static int RarestIndex(string run)
    {
        int best = 0;
        int bestRank = -1;
        for (int i = 0; i < run.Length; i++)
        {
            char c = char.ToLowerInvariant(run[i]);
            int rank = char.IsAsciiLetter(c) ? LettersByFrequency.IndexOf(c) : LettersByFrequency.Length;
            if (rank > bestRank)
            {
                best = i;
                bestRank = rank;
            }
        }

        return best;
    }

    /// <summary>
    /// Finds the first place where the ASCII run occurs with ASCII letters ignoring case. The rarest character is found with a
    /// vectorized search for its two cases, then the rest of the run is compared.
    /// </summary>
    private int IndexOfAsciiIgnoreCase(ReadOnlySpan<byte> utf8)
    {
        int length = _bytes.Length;
        int from = 0;
        while (from < utf8.Length)
        {
            int relative = utf8[from..].IndexOfAny(_pivotValues!);
            if (relative < 0)
            {
                return -1;
            }

            int candidate = from + relative - _pivot;
            if (candidate >= from)
            {
                if (candidate + length > utf8.Length)
                {
                    return -1;
                }

                if (EqualsAsciiIgnoreCase(utf8.Slice(candidate, length)))
                {
                    return candidate;
                }
            }

            from += relative + 1;
        }

        return -1;
    }

    /// <summary>Compares a span with the lowercased run, folding only the ASCII letters of the span.</summary>
    private bool EqualsAsciiIgnoreCase(ReadOnlySpan<byte> candidate)
    {
        for (int i = 0; i < _bytes.Length; i++)
        {
            if (LowerAscii(candidate[i]) != _bytes[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Maps an ASCII upper-case letter to lower case and leaves every other byte alone.</summary>
    private static byte LowerAscii(byte b)
    {
        return b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b | 0x20) : b;
    }

    /// <summary>Every non-ASCII BMP character except the surrogates, in code unit order.</summary>
    private static string BuildNonAsciiBmp()
    {
        var builder = new StringBuilder(0x10000);
        for (int code = 0x80; code <= 0xFFFF; code++)
        {
            if (code is >= 0xD800 and <= 0xDFFF)
            {
                continue;
            }

            builder.Append((char)code);
        }

        return builder.ToString();
    }
}
