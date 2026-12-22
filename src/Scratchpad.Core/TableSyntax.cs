using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Mdedit.Core.Asciidoc;

namespace Scratchpad.Core;

/// <summary>
/// Reads a table as Asciidoctor does, for the part that a grid can keep: cells without specifiers, separated by <c>|</c>,
/// with <c>\|</c> for the character.
/// </summary>
internal static class TableSyntax
{
    private const string Specifier = "Cell specifiers such as 2+| and a| are not supported";

    /// <summary>Reads the lines <c>[from, to)</c> between the delimiters.</summary>
    public static GridBlock Read(SourceLines lines, int from, int to, int attributeLine, List<AttributeEntry> entries)
    {
        foreach (AttributeEntry entry in entries)
        {
            if (entry.Name is "format" or "separator")
            {
                throw new PadSyntaxException(attributeLine, $"The table attribute {entry.Name} is not supported");
            }
        }

        AttributeEntry? cols = entries.Find(entry => entry.Name == "cols");
        ImmutableArray<int?> widths = cols is null ? default : Widths(cols.Value, attributeLine);

        var cells = new List<string>();
        var cell = new List<(int Line, string Text)>();
        var piece = new StringBuilder();
        bool open = false;
        int lineStartCells = 0;

        // The number of cells before the second line that starts with a delimiter.
        int firstRow = -1;

        int first = from;
        while (first < to && lines.IsBlank(first))
        {
            first++;
        }

        for (int index = first; index < to; index++)
        {
            ReadOnlySpan<char> line = lines.Content(index);
            if (line.IsEmpty)
            {
                if (open)
                {
                    cell.Add((index, string.Empty));
                }

                continue;
            }

            if (LineRules.IsLineComment(line))
            {
                throw new PadSyntaxException(index, "A comment is not supported in a block");
            }

            if (LineText.IsDirective(line))
            {
                throw new PadSyntaxException(index, "A conditional or include directive is not supported in a block");
            }

            if (line[0] == '|' && ++lineStartCells == 2)
            {
                firstRow = cells.Count + (open ? 1 : 0);
            }

            int delimiter = line.IndexOf('|');
            if (delimiter > 0 && IsStartSpecifier(line[..delimiter]))
            {
                throw new PadSyntaxException(index, Specifier);
            }

            int at = 0;
            while (delimiter >= 0)
            {
                ReadOnlySpan<char> before = line[at..delimiter];
                if (before.EndsWith("\\"))
                {
                    piece.Append(before[..^1]).Append('|');
                }
                else
                {
                    if (EndsInSpecifier(before))
                    {
                        throw new PadSyntaxException(index, Specifier);
                    }

                    piece.Append(before);
                    if (open)
                    {
                        cell.Add((index, piece.ToString()));
                        cells.Add(Cell(cell));
                        cell.Clear();
                    }
                    else if (piece.ToString().AsSpan().ContainsAnyExcept(' ', '\t'))
                    {
                        throw new PadSyntaxException(index, "Text before the first cell of a table is not supported");
                    }

                    piece.Clear();
                    open = true;
                }

                at = delimiter + 1;
                int found = line[at..].IndexOf('|');
                delimiter = found < 0 ? -1 : at + found;
            }

            if (!open)
            {
                throw new PadSyntaxException(index, "Text before the first cell of a table is not supported");
            }

            piece.Append(line[at..]);
            cell.Add((index, piece.ToString()));
            piece.Clear();
        }

        if (open)
        {
            cells.Add(Cell(cell));
        }

        if (widths.IsDefault)
        {
            int count = firstRow < 0 ? cells.Count : firstRow;
            if (count == 0)
            {
                throw new PadSyntaxException(from - 1, "The table has no cells");
            }

            if (count > PadLimits.MaxColumns)
            {
                throw new PadSyntaxException(from - 1, "The table has too many columns");
            }

            widths = [.. new int?[count]];
        }

        if (cells.Count % widths.Length != 0)
        {
            throw new PadSyntaxException(to, "The last row of the table is not full");
        }

        var rows = ImmutableArray.CreateBuilder<ImmutableArray<string>>(cells.Count / widths.Length);
        for (int start = 0; start < cells.Count; start += widths.Length)
        {
            rows.Add([.. cells.GetRange(start, widths.Length)]);
        }

        return new GridBlock { ColumnWidths = widths, Rows = rows.MoveToImmutable(), HasHeader = HasHeader(lines, from, to, entries) };
    }

    private static bool HasHeader(SourceLines lines, int from, int to, List<AttributeEntry> entries)
    {
        HashSet<string> options = AttributeLine.Options(entries);
        if (options.Contains("header"))
        {
            return true;
        }

        // Asciidoctor's implicit rule: the first line is right under the delimiter, an empty line follows it, and the next line
        // with text starts a cell.
        if (options.Contains("noheader") || to - from < 2 || lines.IsBlank(from) || !lines.IsBlank(from + 1))
        {
            return false;
        }

        int next = from + 1;
        while (next < to && lines.IsBlank(next))
        {
            next++;
        }

        return next == to || lines.Content(next).StartsWith("|");
    }

    /// <summary>The text of a cell from its pieces, one for each line it is on.</summary>
    private static string Cell(List<(int Line, string Text)> pieces)
    {
        int first = 0;
        int last = pieces.Count - 1;
        while (first <= last && IsSpace(pieces[first].Text))
        {
            first++;
        }

        while (last >= first && IsSpace(pieces[last].Text))
        {
            last--;
        }

        var text = new StringBuilder();
        for (int index = first; index <= last; index++)
        {
            ReadOnlySpan<char> line = pieces[index].Text.AsSpan().TrimEnd(" \t\f\v");
            if (line.IsEmpty)
            {
                throw new PadSyntaxException(pieces[index].Line, "A cell has an empty line");
            }

            if (index == first)
            {
                text.Append(LineText.Decode(line.TrimStart(" \t\f\v"), LinePlace.CellStart));
            }
            else
            {
                text.Append('\n').Append(LineText.Decode(line, LinePlace.Continuation));
            }
        }

        return text.ToString();

        static bool IsSpace(string text) => !text.AsSpan().ContainsAnyExcept(" \t\f\v");
    }

    private static ImmutableArray<int?> Widths(string cols, int line)
    {
        string records = cols.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (records.Length > 0 && !records.AsSpan().ContainsAnyExceptInRange('0', '9'))
        {
            throw new PadSyntaxException(line, "cols with a single number is a number of columns, which is not supported");
        }

        // One column with a width.
        if (records.StartsWith("1*", StringComparison.Ordinal) && !records.Contains(','))
        {
            records = records[2..];
        }

        var widths = ImmutableArray.CreateBuilder<int?>();
        foreach (string record in records.Split(','))
        {
            if (record == "~")
            {
                widths.Add(null);
            }
            else if (int.TryParse(record, NumberStyles.None, CultureInfo.InvariantCulture, out int width)
                && width is >= 1 and <= PadLimits.MaxSize)
            {
                widths.Add(width);
            }
            else
            {
                throw new PadSyntaxException(line, "cols takes only column widths as positive numbers and ~");
            }

            if (widths.Count > PadLimits.MaxColumns)
            {
                throw new PadSyntaxException(line, "The table has too many columns");
            }
        }

        return widths.ToImmutable();
    }

    /// <summary>Whether the text before the first delimiter of a line is a cell specifier.</summary>
    private static bool IsStartSpecifier(ReadOnlySpan<char> text)
    {
        ReadOnlySpan<char> token = text.TrimStart(" \t");
        return !token.IsEmpty && IsSpecifier(token);
    }

    /// <summary>Whether the text before a delimiter ends in blanks and a cell specifier.</summary>
    private static bool EndsInSpecifier(ReadOnlySpan<char> text)
    {
        int blank = text.LastIndexOfAny(' ', '\t');
        return blank >= 0 && blank < text.Length - 1 && IsSpecifier(text[(blank + 1)..]);
    }

    /// <summary>A factor and <c>+</c> or <c>*</c>, an alignment and a style, each optional.</summary>
    private static bool IsSpecifier(ReadOnlySpan<char> token)
    {
        int index = 0;
        int operation = token.IndexOfAny('+', '*');
        if (operation >= 0)
        {
            ReadOnlySpan<char> factor = token[..operation];
            int dot = factor.IndexOf('.');
            bool valid = dot < 0
                ? !factor.IsEmpty && !factor.ContainsAnyExceptInRange('0', '9')
                : !factor[..dot].ContainsAnyExceptInRange('0', '9') && !factor[(dot + 1)..].ContainsAnyExceptInRange('0', '9')
                    && factor.Length > 1;
            if (!valid)
            {
                return false;
            }

            index = operation + 1;
        }

        if (index < token.Length && token[index] is '<' or '^' or '>')
        {
            index++;
            if (index < token.Length && token[index] == '.')
            {
                index++;
                index += index < token.Length && token[index] is '<' or '^' or '>' ? 1 : 0;
            }
        }
        else if (index + 1 < token.Length && token[index] == '.' && token[index + 1] is '<' or '^' or '>')
        {
            index += 2;
        }

        index += index < token.Length && char.IsAsciiLetterLower(token[index]) ? 1 : 0;
        return index == token.Length;
    }
}
