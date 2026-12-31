namespace Shared.Tui.Files;

/// <summary>
/// The prefix typed to jump to an entry by the start of its name, which lasts until it is ended. A typed character extends the prefix when some
/// name starts with the longer prefix, and is ignored otherwise. The match ignores case; leading dots are part of a name. Every operation that
/// moves the cursor takes the names of the rows, in the order shown, an empty name for a row that never matches, and returns the row to move to.
/// </summary>
internal sealed class NameTypeAhead
{
    /// <summary>The characters typed, or empty while there is no prefix.</summary>
    public string Prefix { get; private set; } = string.Empty;

    /// <summary>Whether there is a prefix.</summary>
    public bool IsActive => Prefix.Length > 0;

    /// <summary>
    /// The row a shorter prefix is searched from. It is the cursor's row when the prefix began, and the owner of the prefix sets it where the cursor
    /// is put by other means.
    /// </summary>
    public int Anchor { get; set; }

    /// <summary>
    /// Whether a name starts with the prefix, ignoring case. A <c>_</c> of the prefix matches a <c>_</c> or a space, which cannot be typed as Space
    /// marks the row. A match is as long as the prefix. False while there is no prefix.
    /// </summary>
    /// <param name="name">The name.</param>
    public bool Matches(string name) => IsActive && StartsWith(name, Prefix);

    /// <summary>
    /// Adds a character to the prefix. The row returned is the first match from the cursor's row on, wrapping round, so that a row that still
    /// matches keeps the cursor. Null when no name starts with the longer prefix, which leaves the prefix as it was.
    /// </summary>
    /// <param name="names">The names of the rows.</param>
    /// <param name="cursor">The cursor row.</param>
    /// <param name="typed">The character typed, as text.</param>
    public int? Type(IReadOnlyList<string> names, int cursor, string typed)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(typed);

        string longer = Prefix + typed;
        int? found = Find(names, longer, cursor, 1);
        if (found is null)
        {
            return null;
        }

        if (!IsActive)
        {
            Anchor = cursor;
        }

        Prefix = longer;
        return found;
    }

    /// <summary>
    /// Removes the last character of the prefix. The row returned is the first match of the shorter prefix from the anchor on, wrapping round. Null
    /// when there was no prefix, or when its last character was removed, which ends it.
    /// </summary>
    /// <param name="names">The names of the rows.</param>
    public int? RemoveLast(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (!IsActive)
        {
            return null;
        }

        // A character outside the Basic Multilingual Plane is two chars, which go together.
        int last = Prefix.Length > 1 && char.IsLowSurrogate(Prefix[^1]) ? 2 : 1;
        Prefix = Prefix[..^last];
        return IsActive ? Find(names, Prefix, Anchor, 1) : null;
    }

    /// <summary>The next row after the cursor's whose name matches, wrapping round, or null when there is no prefix or no match.</summary>
    /// <param name="names">The names of the rows.</param>
    /// <param name="cursor">The cursor row.</param>
    public int? Next(IReadOnlyList<string> names, int cursor) => IsActive ? Find(names, Prefix, cursor + 1, 1) : null;

    /// <summary>The row before the cursor's whose name matches, wrapping round, or null when there is no prefix or no match.</summary>
    /// <param name="names">The names of the rows.</param>
    /// <param name="cursor">The cursor row.</param>
    public int? Previous(IReadOnlyList<string> names, int cursor) => IsActive ? Find(names, Prefix, cursor - 1, -1) : null;

    /// <summary>Ends the prefix.</summary>
    /// <returns>True when there was one.</returns>
    public bool End()
    {
        bool active = IsActive;
        Prefix = string.Empty;
        return active;
    }

    // The first row, from the start row on in the direction of step and wrapping round, whose name starts with the prefix.
    private static int? Find(IReadOnlyList<string> names, string prefix, int start, int step)
    {
        int count = names.Count;
        for (int i = 0; i < count; i++)
        {
            int index = ((start + i * step) % count + count) % count;
            if (StartsWith(names[index], prefix))
            {
                return index;
            }
        }

        return null;
    }

    // Whether a name starts with a prefix, as Matches says. The pieces between the underscores are compared whole, so that case is ignored for the
    // characters of two chars too.
    private static bool StartsWith(string name, string prefix)
    {
        if (name.Length < prefix.Length)
        {
            return false;
        }

        int from = 0;
        while (true)
        {
            int underscore = prefix.IndexOf('_', from);
            int length = (underscore < 0 ? prefix.Length : underscore) - from;
            if (!name.AsSpan(from, length).Equals(prefix.AsSpan(from, length), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (underscore < 0)
            {
                return true;
            }

            if (name[underscore] is not ('_' or ' '))
            {
                return false;
            }

            from = underscore + 1;
        }
    }
}
