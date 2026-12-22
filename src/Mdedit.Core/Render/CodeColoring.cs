using System.Collections.Immutable;

namespace Mdedit.Core.Render;

/// <summary>Sets the tokens of the cells of a code block.</summary>
internal static class CodeColoring
{
    /// <summary>
    /// The code runs with their tokens set. The lines are joined with line feeds and given to the colorizer once; each cell takes
    /// the token of the span that covers its first character. Without a colorizer, or a language, or when the colorizer returns
    /// null, the runs are returned as they are, every token <see cref="CodeToken.None"/>.
    /// </summary>
    /// <param name="colorizer">The colorizer, or null.</param>
    /// <param name="runs">The runs of the code block, one per line, whose cells are the line's characters.</param>
    /// <param name="languageId">The normalized language, or null when the block has none.</param>
    public static ImmutableArray<Run> Apply(ICodeColorizer? colorizer, ImmutableArray<Run> runs, string? languageId)
    {
        if (colorizer is null || languageId is null)
        {
            return runs;
        }

        string code = string.Join('\n', runs.Select(run => string.Concat(run.Cells.Select(cell => cell.Text))));
        IReadOnlyList<CodeSpan>? spans = colorizer.Colorize(code, languageId);
        if (spans is null)
        {
            return runs;
        }

        var tokens = new CodeToken[code.Length];
        foreach (CodeSpan span in spans)
        {
            int to = Math.Min(code.Length, span.Start + span.Length);
            for (int index = Math.Max(0, span.Start); index < to; index++)
            {
                tokens[index] = span.Token;
            }
        }

        var colored = ImmutableArray.CreateBuilder<Run>(runs.Length);
        int position = 0;
        foreach (Run run in runs)
        {
            var cells = ImmutableArray.CreateBuilder<Cell>(run.Cells.Length);
            foreach (Cell cell in run.Cells)
            {
                cells.Add(cell with { Style = cell.Style with { Token = tokens[position] } });
                position += cell.Text.Length;
            }

            colored.Add(run with { Cells = cells.MoveToImmutable() });
            position++;
        }

        return colored.MoveToImmutable();
    }
}
