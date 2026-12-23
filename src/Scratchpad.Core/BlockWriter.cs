using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace Scratchpad.Core;

/// <summary>Writes a new block, and the changed parts of a block that was read.</summary>
internal static class BlockWriter
{
    /// <summary>
    /// The block with its line breaks as line feeds and an empty caption as none, after a check that the format can hold it.
    /// </summary>
    /// <exception cref="ArgumentException">A value that the format cannot hold.</exception>
    public static PadBlock Checked(PadBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);

        Require(Math.Abs((long)block.X) <= PadLimits.MaxCoordinate && Math.Abs((long)block.Y) <= PadLimits.MaxCoordinate,
            "A coordinate is outside the limits.");
        Require(block.Width is null or >= PadLimits.MinSize and <= PadLimits.MaxSize
            && block.Height is null or >= PadLimits.MinSize and <= PadLimits.MaxSize, "A size is outside the limits.");
        Require(block.Caption is null || block.Caption.AsSpan().IndexOfAny('\r', '\n') < 0, "A caption is one line.");
        if (block.Caption is { Length: 0 })
        {
            block = block with { Caption = null };
        }

        switch (block)
        {
            case TextBlock text:
                Require(text.Content is not null, "The content is null.");
                return text with { Content = Normalized(text.Content!) };

            case ListBlock list:
                Require(!list.Items.IsDefaultOrEmpty, "A list has at least one item.");
                int level = -1;
                foreach (ListItem item in list.Items)
                {
                    Require(item?.Text is not null, "An item or its text is null.");
                    Require(item!.Level >= 0 && item.Level <= level + 1, "A list level jumps.");
                    level = item.Level;
                }

                return list with { Items = [.. list.Items.Select(item => item with { Text = Normalized(item.Text) })] };

            case GridBlock grid:
                ImmutableArray<int?> widths = grid.ColumnWidths;
                Require(!widths.IsDefaultOrEmpty && widths.Length <= PadLimits.MaxColumns, "The number of columns is outside the limits.");
                Require(widths.All(width => width is null or >= 1 and <= PadLimits.MaxSize), "A column width is outside the limits.");
                Require(!grid.Rows.IsDefault, "The rows are missing.");
                Require(grid.Rows.All(row => !row.IsDefault && row.Length == widths.Length && row.All(cell => cell is not null)),
                    "Every row has one text for each column.");
                return grid with { Rows = [.. grid.Rows.Select(row => row.Select(Normalized).ToImmutableArray())] };

            default:
                throw new ArgumentException("Unknown kind of block.", nameof(block));
        }
    }

    /// <summary>The source of a new block, which ends with one line break.</summary>
    public static string Write(PadBlock block, string newline)
    {
        var lines = new List<string>(Head(block));
        lines.AddRange(Construct(block, null, null));
        return string.Join(newline, lines) + newline;
    }

    /// <summary>
    /// The source of a block that was read as <paramref name="old"/>, changed to <paramref name="block"/>. What did not change
    /// is as it was.
    /// </summary>
    public static string Rewrite(PadBlock old, PadBlock block, string newline)
    {
        var lines = new SourceLines(old.Source);
        ReadBlock read = BlockSyntax.Read(lines, 0);

        bool content = ContentChanged(old, block);
        string construct;
        if (content)
        {
            string opening = lines.Raw(read.First).ToString();
            string closing = lines.Raw(read.Last).ToString();
            construct = string.Join(newline, Construct(block, opening, closing));
        }
        else
        {
            construct = old.Source[lines.Offset(read.First)..lines[read.Last].End];
        }

        string attributeLine = lines.Raw(read.AttributeLine).ToString();
        string attributes = Attributes(attributeLine, old, block, content);
        string? caption = read.CaptionLine < 0 ? null : lines.Raw(read.CaptionLine).ToString();
        bool captionFirst = read.CaptionLine >= 0 && read.CaptionLine < read.AttributeLine;
        if (old.Caption != block.Caption)
        {
            caption = block.Caption is null ? null : CaptionLine(block.Caption);
            captionFirst = read.CaptionLine < 0 || captionFirst;
        }

        // Each line of the head keeps the break it had.
        string Break(int line) => line < 0 ? newline : old.Source[lines[line].End..lines[line].Next];
        var source = new StringBuilder();
        if (caption is not null && captionFirst)
        {
            source.Append(caption).Append(Break(read.CaptionLine));
        }

        source.Append(attributes).Append(Break(read.AttributeLine));
        if (caption is not null && !captionFirst)
        {
            source.Append(caption).Append(Break(read.CaptionLine));
        }

        source.Append(construct).Append(old.Source, lines[read.Last].End, old.Source.Length - lines[read.Last].End);
        return source.ToString();
    }

    private static bool ContentChanged(PadBlock old, PadBlock block) => (old, block) switch
    {
        (TextBlock a, TextBlock b) => a.Content != b.Content,
        (ListBlock a, ListBlock b) => !a.Items.SequenceEqual(b.Items),
        (GridBlock a, GridBlock b) => a.HasHeader != b.HasHeader || a.ColumnWidths.Length != b.ColumnWidths.Length
            || a.Rows.Length != b.Rows.Length || !a.Rows.Zip(b.Rows).All(rows => rows.First.SequenceEqual(rows.Second)),
        _ => throw new ArgumentException("A block keeps its kind.", nameof(block)),
    };

    private static IEnumerable<string> Head(PadBlock block)
    {
        var entries = new List<string>();
        if (block is GridBlock { HasHeader: true })
        {
            entries.Add("%header");
        }

        entries.Add(Named("x", block.X));
        entries.Add(Named("y", block.Y));
        if (block.Width is { } width)
        {
            entries.Add(Named("w", width));
        }

        if (block.Height is { } height)
        {
            entries.Add(Named("h", height));
        }

        if (block is GridBlock grid)
        {
            entries.Add($"cols=\"{Columns(grid.ColumnWidths)}\"");
        }

        string attributes = "[" + string.Join(',', entries) + "]";
        return block.Caption is null ? [attributes] : [CaptionLine(block.Caption), attributes];
    }

    private static string CaptionLine(string caption) => "." + LineText.Encode(caption, LinePlace.Caption);

    private static string Named(string name, int value) => name + "=" + value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The value of <c>cols</c>. A single number would be a number of columns, so one width is written <c>1*12</c>.</summary>
    private static string Columns(ImmutableArray<int?> widths) =>
        widths is [{ } only] ? "1*" + only.ToString(CultureInfo.InvariantCulture)
        : string.Join(',', widths.Select(width => width?.ToString(CultureInfo.InvariantCulture) ?? "~"));

    /// <summary>The lines of the construct, with its delimiter lines as they were where they still serve.</summary>
    private static List<string> Construct(PadBlock block, string? opening, string? closing)
    {
        var lines = new List<string>();
        switch (block)
        {
            case TextBlock text:
                string[] content = text.Content.Length == 0 ? [] : text.Content.Split('\n');
                int stars = 3;
                foreach (string line in content)
                {
                    ReadOnlySpan<char> trimmed = line.AsSpan().TrimEnd(" \t\f\v");
                    if (trimmed.Length >= 4 && trimmed.IndexOfAnyExcept('*') < 0)
                    {
                        stars = Math.Max(stars, trimmed.Length);
                    }
                }

                if (opening is null || opening.AsSpan().TrimEnd(" \t\f\v").Length <= stars)
                {
                    opening = closing = new string('*', stars + 1);
                }

                lines.Add(opening);
                lines.AddRange(content);
                lines.Add(closing!);
                break;

            case ListBlock list:
                foreach (ListItem item in list.Items)
                {
                    string[] parts = item.Text.Split('\n');
                    lines.Add(new string('*', item.Level + 1) + " " + LineText.Encode(parts[0], LinePlace.ItemStart, item.Level == 0));
                    lines.AddRange(parts.Skip(1).Select(part => LineText.Encode(part, LinePlace.Continuation)));
                }

                break;

            case GridBlock grid:
                lines.Add(opening ?? "|===");
                for (int row = 0; row < grid.Rows.Length; row++)
                {
                    if (row == 1 && grid.HasHeader)
                    {
                        lines.Add(string.Empty);
                    }

                    Row(lines, grid.Rows[row]);
                }

                lines.Add(closing ?? "|===");
                break;
        }

        return lines;
    }

    private static void Row(List<string> lines, ImmutableArray<string> cells)
    {
        var line = new StringBuilder();
        for (int column = 0; column < cells.Length; column++)
        {
            if (column > 0)
            {
                // The blank keeps the text before it from being read as a specifier of this cell.
                line.Append(' ');
            }

            line.Append('|');
            if (cells[column].Length == 0)
            {
                continue;
            }

            string[] parts = cells[column].Split('\n');
            line.Append(Escaped(LineText.Encode(parts[0], LinePlace.CellStart)));
            foreach (string part in parts.Skip(1))
            {
                lines.Add(line.ToString());
                line.Clear().Append(Escaped(LineText.Encode(part, LinePlace.Continuation)));
            }
        }

        lines.Add(line.ToString());

        static string Escaped(string text) => text.Replace("|", @"\|", StringComparison.Ordinal);
    }

    /// <summary>The attribute line with the values that changed, everything else as it was.</summary>
    private static string Attributes(string line, PadBlock old, PadBlock block, bool content)
    {
        if (old.X != block.X)
        {
            line = SetNumber(line, "x", block.X);
        }

        if (old.Y != block.Y)
        {
            line = SetNumber(line, "y", block.Y);
        }

        if (old.Width != block.Width)
        {
            line = SetNumber(line, "w", block.Width);
        }

        if (old.Height != block.Height)
        {
            line = SetNumber(line, "h", block.Height);
        }

        if (block is not GridBlock grid)
        {
            return line;
        }

        var before = (GridBlock)old;
        List<AttributeEntry> entries = Parse(line);
        AttributeEntry? cols = entries.Find(entry => entry.Name == "cols");

        // A rewritten table always says how many columns it has: a first row on several lines would not.
        if (cols is null ? content || !before.ColumnWidths.SequenceEqual(grid.ColumnWidths)
            : !before.ColumnWidths.SequenceEqual(grid.ColumnWidths))
        {
            string value = Columns(grid.ColumnWidths);
            line = cols is null ? Insert(line, entries[^1].WrittenEnd, $",cols=\"{value}\"")
                : cols.Quoted ? Replace(line, cols.ValueStart, cols.ValueEnd, value)
                : Replace(line, cols.ValueStart, cols.ValueEnd, $"\"{value}\"");
        }

        // A rewritten table says that it has a header: the implicit rule fails for a header of several lines.
        if (content)
        {
            bool explicitHeader = AttributeLine.Options(Parse(line)).Contains("header");
            line = grid.HasHeader && !explicitHeader ? AddHeader(line)
                : !grid.HasHeader && explicitHeader ? RemoveHeader(line)
                : line;
        }

        return line;
    }

    private static List<AttributeEntry> Parse(string line) => AttributeLine.Parse(line.TrimEnd(' ', '\t', '\f', '\v'));

    private static string Replace(string line, int from, int to, string value) => string.Concat(line.AsSpan(0, from), value, line.AsSpan(to));

    private static string Insert(string line, int at, string value) => Replace(line, at, at, value);

    private static string SetNumber(string line, string name, int? number)
    {
        List<AttributeEntry> entries = Parse(line);
        int index = entries.FindIndex(entry => entry.Name == name);
        if (number is null)
        {
            return Remove(line, entries, index);
        }

        string value = number.Value.ToString(CultureInfo.InvariantCulture);
        if (index >= 0)
        {
            return Replace(line, entries[index].ValueStart, entries[index].ValueEnd, value);
        }

        // A new size follows the last of the values that come before it.
        AttributeEntry last = entries.FindLast(entry => entry.Name is "x" or "y" or "w")!;
        return Insert(line, last.WrittenEnd, "," + name + "=" + value);
    }

    /// <summary>Removes an entry with one comma beside it.</summary>
    private static string Remove(string line, List<AttributeEntry> entries, int index)
    {
        AttributeEntry entry = entries[index];
        return index > 0 ? Replace(line, entry.Start - 1, entry.End, string.Empty)
            : Replace(line, entry.Start, entries.Count > 1 ? entry.End + 1 : entry.End, string.Empty);
    }

    private static string AddHeader(string line)
    {
        AttributeEntry first = Parse(line)[0];
        if (first.Name is not null || first.Quoted)
        {
            return Insert(line, first.Start, "%header,");
        }

        return AttributeLine.IsShorthand(first)
            ? Insert(line, first.ValueEnd, "%header")
            : Insert(line, line.LastIndexOf(']'), ",options=header");
    }

    private static string RemoveHeader(string line)
    {
        List<AttributeEntry> entries = Parse(line);
        for (int index = entries.Count - 1; index >= 0; index--)
        {
            AttributeEntry entry = entries[index];
            string value;
            if (entry.Name is "options" or "opts")
            {
                value = string.Join(',', entry.Value.Split(',').Where(option => option.Trim() != "header"));
            }
            else if (index == 0 && AttributeLine.IsShorthand(entry))
            {
                value = WithoutHeader(entry.Value);
            }
            else
            {
                continue;
            }

            // From the last entry to the first, so that the places of those still to come stay right.
            if (value.Length == 0 && entry.Value.Length > 0)
            {
                line = Remove(line, entries, index);
                entries.RemoveAt(index);
            }
            else if (value != entry.Value)
            {
                line = Replace(line, entry.ValueStart, entry.ValueEnd, value);
            }
        }

        return line;
    }

    /// <summary>A shorthand entry without its <c>%header</c> parts.</summary>
    private static string WithoutHeader(string value)
    {
        var kept = new StringBuilder();
        int start = 0;
        for (int index = 1; index <= value.Length; index++)
        {
            if (index == value.Length || value[index] is '#' or '.' or '%')
            {
                if (value.AsSpan(start, index - start) is not "%header")
                {
                    kept.Append(value, start, index - start);
                }

                start = index;
            }
        }

        return kept.ToString();
    }

    private static string Normalized(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new ArgumentException(message);
        }
    }
}
