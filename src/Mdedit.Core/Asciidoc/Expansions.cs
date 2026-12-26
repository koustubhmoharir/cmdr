using System.Collections.Immutable;
using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>Generated text maps to the first character of its source expression.</summary>
internal static class Expansions
{
    internal static ImmutableDictionary<int, int> Find(RenderDocument document)
    {
        var result = ImmutableDictionary.CreateBuilder<int, int>();
        string text = document.Text;
        foreach (RenderBlock block in document.Blocks)
        {
            if (!text.AsSpan(block.Start, block.End - block.Start).Contains('{') && block.Links.IsEmpty) continue;
            foreach (Run run in block.Runs)
            {
                var offsets = new MappedOffsets(run);
                for (int i = 0; i < run.Cells.Length; i++)
                {
                    Cell cell = run.Cells[i];
                    if (!cell.IsMapped) continue;
                    int at = block.Start + cell.Offset;
                    if (at >= text.Length || result.ContainsKey(at)) continue;
                    if (cell.LinkId >= 0 && block.Links[cell.LinkId] is { } link && link.Start == at
                        && (text.AsSpan(at).StartsWith("<<") || text.AsSpan(at).StartsWith("xref:")))
                    {
                        result[at] = link.End;
                    }
                    else if (text[at] == '{' && SourceLength.Of(document, block, run, i, offsets) is int length && length > 1)
                    {
                        result[at] = at + length;
                    }
                }
            }
        }
        return result.ToImmutable();
    }
}
