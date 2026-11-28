using System.Globalization;

namespace Shared.Core;

/// <summary>
/// Makes RFC 6901 JSON pointers, the one place the configuration checks build them.
/// </summary>
public static class JsonPointers
{
    /// <summary>
    /// Escapes a member name or a dictionary key for use as one pointer segment: "~" becomes "~0" and "/" becomes "~1".
    /// </summary>
    /// <param name="segment">The name to escape.</param>
    /// <returns>The escaped segment.</returns>
    public static string Escape(string segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        return segment.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
    }

    /// <summary>
    /// Appends a member name to a pointer.
    /// </summary>
    /// <param name="pointer">The pointer to extend. The empty string is the root.</param>
    /// <param name="name">The member name, escaped as needed.</param>
    /// <returns>The extended pointer.</returns>
    public static string Append(string pointer, string name)
    {
        ArgumentNullException.ThrowIfNull(pointer);
        ArgumentNullException.ThrowIfNull(name);
        return pointer + "/" + Escape(name);
    }

    /// <summary>
    /// Appends an array index to a pointer.
    /// </summary>
    /// <param name="pointer">The pointer to extend. The empty string is the root.</param>
    /// <param name="index">The zero-based index. Must not be negative.</param>
    /// <returns>The extended pointer.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is negative.</exception>
    public static string Append(string pointer, int index)
    {
        ArgumentNullException.ThrowIfNull(pointer);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return pointer + "/" + index.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Converts a JSON path to a pointer. It reads System.Text.Json exception paths (such as <c>$.a.b[3]</c>, or <c>$['odd name']</c>
    /// for a name that is not a plain identifier) and the loaders' display paths, which have no leading <c>$</c> (such as
    /// <c>schemes[0].name</c>). System.Text.Json writes a quoted name without escaping its quotes, so a name containing <c>']</c>
    /// can have more than one reading; such a path, like any path that cannot be read exactly, gives null.
    /// </summary>
    /// <param name="path">The path to convert.</param>
    /// <returns>The pointer, or null when the text cannot be read exactly.</returns>
    public static string? FromJsonPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Length == 0)
        {
            return null;
        }

        return new PathReader(path).Read();
    }

    private enum ReadKind
    {
        NoReading,
        Unique,
        Ambiguous,
    }

    private readonly record struct Reading(ReadKind Kind, string Pointer)
    {
        public static readonly Reading None = new(ReadKind.NoReading, string.Empty);
        public static readonly Reading Ambiguous = new(ReadKind.Ambiguous, string.Empty);

        public static Reading Unique(string pointer) => new(ReadKind.Unique, pointer);
    }

    // Reads a path from its end: the segments after a position are read once and memoized, so the quoted-name search stays
    // polynomial. Each position reads as no reading, one reading, or several (ambiguous).
    private sealed class PathReader
    {
        private readonly string _text;
        private readonly Dictionary<int, Reading> _memo = new();

        public PathReader(string text)
        {
            _text = text;
        }

        public string? Read()
        {
            Reading reading;
            if (_text[0] == '$')
            {
                reading = Tail(1);
            }
            else
            {
                // A display path starts with a bare name, which is never empty.
                int end = NameEnd(0);
                if (end == 0)
                {
                    return null;
                }

                reading = Prefix(JsonPointers.Append(string.Empty, _text[..end]), Tail(end));
            }

            return reading.Kind == ReadKind.Unique ? reading.Pointer : null;
        }

        // Reads the segments from position i to the end.
        private Reading Tail(int i)
        {
            if (i == _text.Length)
            {
                return Reading.Unique(string.Empty);
            }

            if (_memo.TryGetValue(i, out Reading memoized))
            {
                return memoized;
            }

            Reading reading = Segment(i);
            _memo[i] = reading;
            return reading;
        }

        private Reading Segment(int i)
        {
            char c = _text[i];
            if (c == '.')
            {
                int end = NameEnd(i + 1);
                if (end == i + 1)
                {
                    return Reading.None;
                }

                return Prefix(JsonPointers.Append(string.Empty, _text[(i + 1)..end]), Tail(end));
            }

            if (c != '[')
            {
                return Reading.None;
            }

            if (i + 1 < _text.Length && _text[i + 1] == '\'')
            {
                return Quoted(i);
            }

            int close = _text.IndexOf(']', i + 1);
            if (close < 0 || !TryIndex(_text[(i + 1)..close], out int index))
            {
                return Reading.None;
            }

            return Prefix(JsonPointers.Append(string.Empty, index), Tail(close + 1));
        }

        // A quoted name runs from "['" to the first "']" that leaves a readable rest of the path. Every such closing is a
        // reading; two or more make the text ambiguous.
        private Reading Quoted(int i)
        {
            Reading found = Reading.None;
            int count = 0;
            for (int j = i + 3; j + 1 < _text.Length; j++)
            {
                if (_text[j] != '\'' || _text[j + 1] != ']')
                {
                    continue;
                }

                Reading rest = Tail(j + 2);
                if (rest.Kind == ReadKind.NoReading)
                {
                    continue;
                }

                count += rest.Kind == ReadKind.Unique ? 1 : 2;
                if (count >= 2)
                {
                    return Reading.Ambiguous;
                }

                found = Prefix(JsonPointers.Append(string.Empty, _text[(i + 2)..j]), rest);
            }

            return count == 1 ? found : Reading.None;
        }

        // The end of a bare name that starts at start: the next '.', '[' or ']', or the end of the text.
        private int NameEnd(int start)
        {
            int k = start;
            while (k < _text.Length && _text[k] is not ('.' or '[' or ']'))
            {
                k++;
            }

            return k;
        }

        private static Reading Prefix(string segmentPointer, Reading rest) =>
            rest.Kind == ReadKind.Unique ? Reading.Unique(segmentPointer + rest.Pointer) : rest;

        // A non-negative decimal integer: digits only, no sign, and no leading zero unless it is "0".
        private static bool TryIndex(string text, out int index)
        {
            index = 0;
            if (text.Length == 0 || (text.Length > 1 && text[0] == '0'))
            {
                return false;
            }

            foreach (char ch in text)
            {
                if (ch is < '0' or > '9')
                {
                    return false;
                }
            }

            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out index);
        }
    }
}
