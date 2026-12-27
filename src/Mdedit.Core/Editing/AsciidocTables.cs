using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

/// <summary>Conservative source ranges for ordinary, single-line AsciiDoc table cells.</summary>
public static class AsciidocTables
{
    public sealed record Cell(int Start, int End);
    public sealed record Table(IReadOnlyList<IReadOnlyList<Cell>> Rows, int Closing, string LineBreak);

    /// <summary>Parses only tables whose physical rows match the rendered rows and have no cell specifiers.</summary>
    public static Table? Parse(string text, RenderBlock block)
    {
        if (block.Table is not { } model || block.Containers.Length != 0) return null;
        int first = text.IndexOf("|===", block.Start, block.End - block.Start, StringComparison.Ordinal);
        if (first < 0 || !string.IsNullOrWhiteSpace(text[block.Start..first])) return null;
        int openingEnd = text.IndexOf('\n', first);
        if (openingEnd < 0) return null;
        var rows = new List<IReadOnlyList<Cell>>();
        int p = openingEnd + 1;
        while (p < block.End)
        {
            int end = text.IndexOf('\n', p);
            if (end < 0 || end > block.End) end = block.End;
            int contentEnd = end > p && text[end - 1] == '\r' ? end - 1 : end;
            string line = text[p..contentEnd];
            if (line.Trim() == "|===")
                return rows.Count == model.Rows.Length && rows.All(r => r.Count == model.Alignments.Length)
                    ? new(rows, p, LineEnding.Of(text)) : null;
            if (string.IsNullOrWhiteSpace(line)) { p = end + 1; continue; }
            if (!line.StartsWith('|')) return null;
            var pipes = new List<int>();
            for (int i = 0; i < line.Length; i++)
            {
                if (line[i] != '|') continue;
                int slashes = 0;
                for (int j = i - 1; j >= 0 && line[j] == '\\'; j--) slashes++;
                if (slashes % 2 != 0) continue;
                if (i > 0 && !char.IsWhiteSpace(line[i - 1])) return null;
                pipes.Add(i);
            }
            var cells = new List<Cell>();
            for (int i = 0; i < pipes.Count; i++)
            {
                int a = p + pipes[i] + 1, b = p + (i + 1 < pipes.Count ? pipes[i + 1] : line.Length);
                while (a < b && char.IsWhiteSpace(text[a])) a++;
                while (b > a && char.IsWhiteSpace(text[b - 1])) b--;
                cells.Add(new(a, b));
            }
            rows.Add(cells);
            p = end + 1;
        }
        return null;
    }

    /// <summary>
    /// Pasted or committed text as the one line that a cell holds. A value copied from a cell or a line often ends in a line
    /// break, which is dropped; null when there is any other one.
    /// </summary>
    public static string? OneLine(string text)
    {
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        return lines is [_] or [_, ""] ? lines[0] : null;
    }

    /// <summary>
    /// Keeps a cell's text apart from the delimiter after it, after an edit of <paramref name="old"/> that replaced the cell's
    /// source up to <paramref name="end"/>: AsciiDoc can read what stands right before a pipe as the specifier of the next
    /// cell. Text written before what the cell already ended with is left as it is.
    /// </summary>
    public static AsciidocPlan Separate(AsciidocPlan plan, string old, Cell cell, int end)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(cell);

        int Delimiter(string text) => cell.End + text.Length - old.Length;
        if (plan.Refusal is not null || plan.Text == old) return plan;
        int at = Delimiter(plan.Text);
        if (at <= cell.Start || at >= plan.Text.Length || plan.Text[at] != '|' || char.IsWhiteSpace(plan.Text[at - 1]) ||
            end < cell.End && plan.Text.AsSpan(0, at).EndsWith(old.AsSpan(end, cell.End - end))) return plan;
        return plan with
        {
            Text = plan.Text.Insert(at, " "),
            Literal = plan.Literal?.Insert(Delimiter(plan.Literal), " "),
            Insertions = plan.Insertions.Count == 0 ? [] : [.. plan.Insertions, (at, " ", SourceOrigin.Generated)],
        };
    }

    /// <summary>
    /// Whether an edit at an offset leaves the shape of the table there as it was: its lines and delimiters, and every cell but
    /// the one of the offset. True where the offset is in no table.
    /// </summary>
    /// <param name="before">The document before the edit.</param>
    /// <param name="after">The document after it.</param>
    /// <param name="at">The caret before the edit.</param>
    public static bool KeepsShape(RenderDocument before, RenderDocument after, int at)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        int index = -1;
        for (int i = 0; i < before.Blocks.Length && index < 0; i++)
            if (before.Blocks[i] is { Kind: BlockKind.Table } block && block.Start <= at && at <= block.End) index = i;
        if (index < 0) return true;
        RenderBlock old = before.Blocks[index];
        if (old.Table is not { } table || table.SourceCells.IsDefaultOrEmpty || !IsClosed(before.Text, old)) return true;
        if (after.Blocks.Length != before.Blocks.Length || after.Blocks[index] is not { Kind: BlockKind.Table, Table: { } now } changed ||
            now.SourceCells.IsDefault || now.SourceCells.Length != table.SourceCells.Length) return false;

        // Each line's delimiters, and whether a blank is before them, as a delimiter needs.
        static string Skeleton(string source) => string.Join('\n', source.Split('\n').Select(line => line.StartsWith("|===", StringComparison.Ordinal)
            ? line : string.Concat(line.Select((c, i) => c != '|' || i > 0 && line[i - 1] == '\\' ? "" : i == 0 || line[i - 1] is ' ' or '\t' ? "|" : "!"))));
        if (Skeleton(before.Text[old.Start..old.End]) != Skeleton(after.Text[changed.Start..changed.End])) return false;

        for (int row = 0; row < table.SourceCells.Length; row++)
        {
            var (one, other) = (table.SourceCells[row], now.SourceCells[row]);
            if (one.Length != other.Length) return false;
            for (int column = 0; column < one.Length; column++)
            {
                if (one[column] is not { } cell || cell.Start <= at && at <= cell.End + 1) continue;
                if (other[column] is not { } read || !before.Text.AsSpan(cell.Start, cell.End - cell.Start)
                    .SequenceEqual(after.Text.AsSpan(read.Start, read.End - read.Start))) return false;
            }
        }
        return true;
    }

    /// <summary>Whether a table has its closing delimiter: one that is being written has no shape to keep yet.</summary>
    internal static bool IsClosed(string text, RenderBlock block) =>
        text.AsSpan(block.Start, block.End - block.Start).TrimEnd().EndsWith("|===");

    /// <summary>Escapes table delimiters in inserted plain text.</summary>
    public static string Escape(string text) => text.Replace("|", "\\|");
}
