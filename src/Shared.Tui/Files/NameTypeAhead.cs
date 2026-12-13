using Shared.Core;

namespace Shared.Tui.Files;

/// <summary>
/// Jumps the cursor to an entry by typing the start of its name. Characters typed within <see cref="Window"/> of each other extend one prefix.
/// The match ignores case and leading dots, on the name and on the prefix, so typing "g" finds ".gitignore". The search starts at the cursor
/// row, so a row that matches keeps the cursor. Typing the same letter again, when the prefix is only that letter, moves to the next match
/// after the cursor and wraps round. A character that matches nothing is ignored and leaves the prefix as it was.
/// </summary>
internal sealed class NameTypeAhead
{
    /// <summary>How long after the last character a new character still extends the prefix.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMilliseconds(500);

    private string _prefix = string.Empty;
    private DateTime _last = DateTime.MinValue;

    /// <summary>
    /// The row to move to for a typed character, or null when no row matches and the cursor stays where it is.
    /// </summary>
    /// <param name="entries">The rows, in the order they are shown.</param>
    /// <param name="cursor">The cursor row.</param>
    /// <param name="typed">The character typed, as text.</param>
    /// <param name="now">The time of the key press.</param>
    public int? Type(IReadOnlyList<FolderEntry> entries, int cursor, string typed, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(typed);

        bool within = _prefix.Length > 0 && now - _last <= Window;
        if (!within)
        {
            _prefix = string.Empty;
        }

        // The same letter again, on a prefix that is only that letter, cycles through the matches.
        if (_prefix.Length > 0 && string.Equals(_prefix, typed, StringComparison.OrdinalIgnoreCase))
        {
            int? next = NextMatch(entries, cursor, Key(_prefix), after: true);
            if (next is not null)
            {
                _last = now;
            }

            return next;
        }

        string candidate = _prefix + typed;
        string key = Key(candidate);
        if (key.Length == 0)
        {
            return null;
        }

        int? found = NextMatch(entries, cursor, key, after: false);
        if (found is null)
        {
            return null;
        }

        _prefix = candidate;
        _last = now;
        return found;
    }

    // The first row, from the cursor on and wrapping round, whose name starts with the key. With after, the search starts one row past the
    // cursor, so the cursor's own row is the last one tried.
    private static int? NextMatch(IReadOnlyList<FolderEntry> entries, int cursor, string key, bool after)
    {
        int count = entries.Count;
        if (count == 0)
        {
            return null;
        }

        int start = after ? cursor + 1 : cursor;
        for (int step = 0; step < count; step++)
        {
            int index = ((start + step) % count + count) % count;
            if (Key(entries[index].Name).StartsWith(key, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return null;
    }

    private static string Key(string text) => text.TrimStart('.');
}
