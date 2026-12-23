using System.Text;
using Mdedit.Core.Asciidoc;

namespace Scratchpad.Core;

/// <summary>Where a line of a model text is written, which decides what AsciiDoc could read it as.</summary>
internal enum LinePlace
{
    /// <summary>After the marker of a list item.</summary>
    ItemStart,

    /// <summary>After the delimiter of a table cell.</summary>
    CellStart,

    /// <summary>A further line of an item or a cell, at the start of a line of the file.</summary>
    Continuation,

    /// <summary>After the dot of a block title.</summary>
    Caption,
}

/// <summary>
/// Lines that AsciiDoc would read as structure, or whose blanks it would drop, are written with <c>{empty}</c> in them. Three
/// rules, in the order the writer applies them; the reader undoes them in the reverse order.
/// <list type="number">
/// <item>After a term delimiter (<c>::</c>, <c>;;</c>) that a blank or the end of the line follows, so that the line is no
/// description term: everywhere in a further line of a list item and in a caption, and at the end of an item's first line,
/// where Asciidoctor would take the block below the list into the item.</item>
/// <item>Behind a line that ends in a blank.</item>
/// <item>In front of a line that would be read as something else (<see cref="NeedsEmpty"/>).</item>
/// </list>
/// Each rule is reversible: what a rule looks at is the line without the <c>{empty}</c>s already there; where it applies, the
/// writer adds one and the reader removes one.
/// </summary>
internal static class LineText
{
    private const string Empty = "{empty}";

    /// <summary>A line of the model as it is written.</summary>
    /// <param name="line">The line.</param>
    /// <param name="place">Where it is written.</param>
    /// <param name="outermost">Whether it is the text of a list item of level 0.</param>
    public static string Encode(string line, LinePlace place, bool outermost = false)
    {
        line = Terms(line, place, add: true);
        if (EndsInBlank(TrimEmptyEnd(line)))
        {
            line += Empty;
        }

        return NeedsEmpty(TrimEmptyStart(line), place, outermost) ? Empty + line : line;
    }

    /// <summary>The line of the model for a written line without the blanks at its end.</summary>
    public static string Decode(ReadOnlySpan<char> line, LinePlace place, bool outermost = false)
    {
        if (line.StartsWith(Empty) && NeedsEmpty(TrimEmptyStart(line), place, outermost))
        {
            line = line[Empty.Length..];
        }

        if (line.EndsWith(Empty) && EndsInBlank(TrimEmptyEnd(line)))
        {
            line = line[..^Empty.Length];
        }

        return Terms(line.ToString(), place, add: false);
    }

    /// <summary>Adds or removes the <c>{empty}</c> after the term delimiters of a line.</summary>
    private static string Terms(string line, LinePlace place, bool add)
    {
        if (place == LinePlace.CellStart)
        {
            return line;
        }

        StringBuilder? changed = null;
        int copied = 0;
        for (int index = 2; index <= line.Length;)
        {
            if (line[index - 1] is not (':' or ';') || line[index - 2] != line[index - 1])
            {
                index++;
                continue;
            }

            int after = index;
            while (line.AsSpan(after).StartsWith(Empty))
            {
                after += Empty.Length;
            }

            bool atEnd = after == line.Length;
            if ((atEnd || (place != LinePlace.ItemStart && Chars.IsBlank(line[after]))) && (add || after > index))
            {
                changed ??= new StringBuilder(line.Length);
                changed.Append(line, copied, index - copied);
                copied = index;
                if (add)
                {
                    changed.Append(Empty);
                }
                else
                {
                    copied += Empty.Length;
                }
            }

            index = Math.Max(after, index + 1);
        }

        return changed?.Append(line, copied, line.Length - copied).ToString() ?? line;
    }

    /// <summary>
    /// Whether a further line of a list item, without the blanks at its end, is not read as text of the item: it ends the item's
    /// paragraph or is dropped from it.
    /// </summary>
    public static bool BreaksItem(ReadOnlySpan<char> line) =>
        line is "+"
        || line.StartsWith("//")
        || LineRules.Delimiter(line) is not null
        || LineRules.IsBlockAttributes(line)
        || LineRules.ListItem(line) is not null
        || IsDirective(line)
        || IsBlockMacro(line);

    /// <summary>A conditional or include directive, which is carried out wherever its line is.</summary>
    public static bool IsDirective(ReadOnlySpan<char> line) => line.EndsWith("]") && StartsDirective(line);

    private static bool StartsDirective(ReadOnlySpan<char> line)
    {
        if (line.StartsWith("\\"))
        {
            line = line[1..];
        }

        return line.StartsWith("ifdef::") || line.StartsWith("ifndef::") || line.StartsWith("ifeval::")
            || line.StartsWith("endif::") || line.StartsWith("include::");
    }

    private static bool IsBlockMacro(ReadOnlySpan<char> line) =>
        line.EndsWith("]")
        && (line.StartsWith("image::") || line.StartsWith("video::") || line.StartsWith("audio::") || line.StartsWith("toc::"));

    /// <summary>An attribute entry, <c>:name: value</c>.</summary>
    private static bool IsAttributeEntry(ReadOnlySpan<char> line)
    {
        if (line.Length < 3 || line[0] != ':')
        {
            return false;
        }

        int name = line[1] == '!' ? 2 : 1;
        if (name >= line.Length || !Chars.IsWord(line[name]))
        {
            return false;
        }

        int colon = line[name..].IndexOf(':');
        int after = name + colon + 1;
        return colon >= 0 && (after == line.Length || Chars.IsBlank(line[after]));
    }

    private static bool NeedsEmpty(ReadOnlySpan<char> rest, LinePlace place, bool outermost)
    {
        if (rest.IsEmpty || IsEdgeBlank(rest[0]))
        {
            return true;
        }

        return place switch
        {
            // "* * *" is a thematic break.
            LinePlace.ItemStart => outermost && rest is "* *",

            // "|===" ends the table.
            LinePlace.CellStart => rest.Length >= 3 && rest.IndexOfAnyExcept('=') < 0,

            // ".." and more dots start no title.
            LinePlace.Caption => rest[0] == '.' && (rest.Length == 1 || rest[1] is '.' or ' ' or '\t'),

            // A directive is looked for in the whole line of the file, which for a cell can go on with the next cell.
            // The underline of a two-line section title is one under the first line of a list.
            _ => BreaksItem(rest) || StartsDirective(rest) || LineRules.IsBlockTitle(rest) || IsAttributeEntry(rest) || IsUnderline(rest),
        };
    }

    private static bool IsUnderline(ReadOnlySpan<char> line) =>
        line.Length >= 2 && line[0] is '=' or '-' or '~' or '^' or '+' && line.IndexOfAnyExcept(line[0]) < 0;

    /// <summary>A character that some AsciiDoc processor drops from the ends of a cell or a line.</summary>
    private static bool IsEdgeBlank(char c) => char.IsWhiteSpace(c) || c is '\0' or '\uFEFF';

    private static bool EndsInBlank(ReadOnlySpan<char> line) => !line.IsEmpty && IsEdgeBlank(line[^1]);

    private static ReadOnlySpan<char> TrimEmptyStart(ReadOnlySpan<char> line)
    {
        while (line.StartsWith(Empty))
        {
            line = line[Empty.Length..];
        }

        return line;
    }

    private static ReadOnlySpan<char> TrimEmptyEnd(ReadOnlySpan<char> line)
    {
        while (line.EndsWith(Empty))
        {
            line = line[..^Empty.Length];
        }

        return line;
    }
}
