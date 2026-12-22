using System.Globalization;
using System.Text;

namespace Scratchpad.Core.Tests;

/// <summary>Comparison of models, written out as text.</summary>
internal static class PadAssert
{
    public static string Describe(PadBlock block)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{block.GetType().Name} #{block.Id} {Quoted(block.Caption)} {block.X},{block.Y} {block.Width}x{block.Height}");
        switch (block)
        {
            case TextBlock content:
                text.Append(' ').Append(Quoted(content.Content));
                break;
            case ListBlock list:
                foreach (ListItem item in list.Items)
                {
                    text.Append(CultureInfo.InvariantCulture, $" {item.Level}:{Quoted(item.Text)}");
                }

                break;
            case GridBlock grid:
                text.Append(CultureInfo.InvariantCulture, $" [{string.Join(',', grid.ColumnWidths.Select(width => width?.ToString(CultureInfo.InvariantCulture) ?? "~"))}] {grid.HasHeader}");
                foreach (var row in grid.Rows)
                {
                    text.Append(" (").AppendJoin(' ', row.Select(Quoted)).Append(')');
                }

                break;
        }

        return text.ToString();
    }

    private static string Quoted(string? text) =>
        text is null ? "null" : "'" + string.Concat(text.Select(c => c is >= ' ' and < '\u007f' && c != '\\' && c != '\''
            ? c.ToString() : "\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture))) + "'";

    public static void Equal(IEnumerable<PadBlock> expected, IEnumerable<PadBlock> actual) =>
        Assert.Equal(expected.Select(Describe), actual.Select(Describe));

    public static Pad Read(string text)
    {
        PadReadResult result = PadReader.Read(text);
        Assert.True(result.Success, $"line {result.Error?.Line}: {result.Error?.Message}\n{text}");
        Assert.Equal(text, result.Pad.Text);
        return result.Pad;
    }
}
