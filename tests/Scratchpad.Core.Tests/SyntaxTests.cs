using Mdedit.Core;
using Mdedit.Core.Render;

namespace Scratchpad.Core.Tests;

/// <summary>The AsciiDoc parser that shows the content sees the blocks that the model has.</summary>
public class SyntaxTests
{
    /// <summary>Texts with no inline markup, which are shown as they are.</summary>
    private static readonly string[] Plain =
    [
        "word", "two words", "- z", ". a", "1. one", "a. two", "// c", "////", "[x]", "[source]", ".Title", "====",
        "ifdef::x[]", "include::a.adoc[]", "a|b", "|", "|===", "= t", "term:: def", "", "  in", "end  ", "\U0001F600", "e\u0301",
    ];

    private static string Bare(string text) =>
        string.Concat(text.Replace("{empty}", string.Empty, StringComparison.Ordinal).Where(c => !char.IsWhiteSpace(c)));

    private static List<RenderBlock> Within(RenderDocument document, Pad pad, int index)
    {
        int start = pad.Header.Length + pad.Blocks.Take(index).Sum(block => block.Source.Length);
        int end = start + pad.Blocks[index].Source.Length;
        return [.. document.Blocks.Where(block => block.Start >= start && block.Start < end)];
    }

    [Fact]
    public void Kinds_items_and_cells_of_nasty_texts()
    {
        for (int seed = 0; seed < 3000; seed++)
        {
            Pad pad = new RandomPads(seed).Pad();

            // What a text block holds is any AsciiDoc; only the blocks that the model has parts of are compared.
            foreach (TextBlock content in pad.Blocks.OfType<TextBlock>())
            {
                pad = pad.With(content with { Content = "text", Caption = null });
            }

            RenderDocument document = AsciidocSyntax.Instance.Parse(pad.Text);
            for (int index = 0; index < pad.Blocks.Length; index++)
            {
                List<RenderBlock> shown = Within(document, pad, index);
                string message = $"seed {seed}, block {index}\n{pad.Text}";
                if (pad.Blocks[index] is ListBlock list)
                {
                    List<RenderBlock> items = [.. shown.Where(block => block.Containers.Any(container => container.Kind == ContainerKind.BulletItem))];
                    Assert.True(list.Items.Length == items.Count, $"items {items.Count} {message}");
                    foreach ((ListItem item, RenderBlock block) in list.Items.Zip(items))
                    {
                        Assert.True(item.Level == block.Containers[^1].BulletDepth, "level " + message);
                        Assert.True(Bare(item.Text) == Bare(document.Text[block.Start..block.End]), $"item {Bare(item.Text)} / {Bare(document.Text[block.Start..block.End])} {message}");
                    }
                }
                else if (pad.Blocks[index] is GridBlock { Rows.Length: > 0 } grid)
                {
                    TableModel table = Assert.Single(shown, block => block.Kind == BlockKind.Table).Table!;
                    Assert.True(grid.ColumnWidths.Length == table.Alignments.Length, "columns " + table.Alignments.Length + message);
                    Assert.True(grid.Rows.Length == table.Rows.Length, "rows " + table.Rows.Length + message);
                    Assert.True(grid.HasHeader == table.Rows[0].IsHeader, "header " + message);
                }
            }
        }
    }

    [Fact]
    public void Item_and_cell_texts_as_shown()
    {
        for (int seed = 0; seed < 3000; seed++)
        {
            Pad pad = new RandomPads(seed, Plain).Pad();
            RenderDocument document = AsciidocSyntax.Instance.Parse(pad.Text);
            for (int index = 0; index < pad.Blocks.Length; index++)
            {
                List<RenderBlock> shown = Within(document, pad, index);
                string message = $"seed {seed}, block {index}\n{pad.Text}";
                if (pad.Blocks[index] is ListBlock list)
                {
                    IEnumerable<string> items = shown
                        .Where(block => block.Containers.Any(container => container.Kind == ContainerKind.BulletItem))
                        .Select(block => Bare(string.Concat(block.Runs.SelectMany(run => run.Cells).Select(cell => cell.Text))));
                    Assert.True(list.Items.Select(item => Bare(item.Text)).SequenceEqual(items), $"{string.Join('¦', list.Items.Select(item => Bare(item.Text)))} / {string.Join('¦', items)} {message}");
                }
                else if (pad.Blocks[index] is GridBlock { Rows.Length: > 0 } grid)
                {
                    TableModel table = Assert.Single(shown, block => block.Kind == BlockKind.Table).Table!;
                    IEnumerable<string> cells = table.Rows.SelectMany(row => row.Cells)
                        .Select(run => Bare(string.Concat(run.Cells.Select(cell => cell.Text))));
                    Assert.True(grid.Rows.SelectMany(row => row).Select(Bare).SequenceEqual(cells), $"{string.Join('¦', grid.Rows.SelectMany(row => row).Select(Bare))} / {string.Join('¦', cells)} {message}");
                }
            }
        }
    }
}
