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

    /// <summary>Escapes table delimiters in inserted plain text.</summary>
    public static string Escape(string text) => text.Replace("|", "\\|");
}
