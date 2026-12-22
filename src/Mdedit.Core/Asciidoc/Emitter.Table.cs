using System.Collections.Immutable;
using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// Tables. The render model has no spans, so a spanned cell's text is in its first column and the columns it covers are empty.
/// </summary>
internal sealed partial class Emitter
{
    /// <summary>The most cells of a table that is drawn as one; a larger one is shown as written.</summary>
    private const int MaxTableCells = 200_000;

    private void Table(TableNode node)
    {
        TableData table = node.Table;
        int columns = table.Columns.Count;
        if (columns == 0 || table.Rows.Count == 0 || (long)columns * table.Rows.Count > MaxTableCells)
        {
            AsWritten(node);
            return;
        }

        _inlines.StartBlock();
        var rows = ImmutableArray.CreateBuilder<TableRowModel>(table.Rows.Count);
        foreach (TableRowData row in table.Rows)
        {
            rows.Add(Row(node, row));
        }

        var model = new TableModel(table.Columns.Select(column => column.Alignment).ToImmutableArray(), rows.MoveToImmutable());
        Add(
            node,
            BlockKind.Table,
            node.Start,
            node.End,
            model.Rows.SelectMany(row => row.Cells).ToImmutableArray(),
            table: model,
            spans: Relative(_inlines.Spans, node.Start),
            links: _inlines.Links);
    }

    private TableRowModel Row(TableNode node, TableRowData row)
    {
        int start = row.Start - node.Start;
        int columns = node.Table.Columns.Count;
        var cells = new Run[columns];
        var positions = new int[columns];
        Array.Fill(cells, new Run(ImmutableArray<Cell>.Empty, start));
        Array.Fill(positions, Cell.Synthetic);
        foreach (TableCellData cell in row.Cells)
        {
            if (cell.Column >= columns)
            {
                continue;
            }

            char style = cell.Style != '\0' || row.IsHeader ? cell.Style : node.Table.Columns[cell.Column].Style;
            cells[cell.Column] = CellRun(node, cell, style, row.IsHeader, start);
            positions[cell.Column] = cell.Position - node.Start;
        }

        ImmutableArray<Run> runs = ImmutableArray.Create(cells);
        return new TableRowModel(row.IsHeader, start, runs, ImmutableArray.Create(positions), SourceLength.ContentEnds(_text, node.Start, node.End, runs));
    }

    private Run CellRun(TableNode node, TableCellData cell, char style, bool isHeader, int rowStart)
    {
        InlineStyle flags = style switch
        {
            's' or 'h' => InlineStyle.Strong,
            'e' => InlineStyle.Emphasis,
            'm' or 'l' => InlineStyle.Code,
            _ => InlineStyle.None,
        };
        flags |= isHeader ? InlineStyle.Strong : InlineStyle.None;
        var options = new InlineOptions { Attributes = node.Attributes, Flags = flags, Verbatim = style == 'l' };
        var builder = new RunBuilder(node.Start);
        InlineText text = _inlines.Parse(cell.Pieces, options);

        // A cell is one run: its line breaks are spaces.
        for (int index = 0; index < text.Count; index++)
        {
            text[index].HardBreak = false;
        }

        Write(builder, text, new CellStyle(StyleRole.Body, flags), keepIndent: false);
        return new Run(builder.Finish()[0].Cells, rowStart);
    }

    /// <summary>A table that is not drawn as one: its lines, dim.</summary>
    private void AsWritten(TableNode node)
    {
        var lines = new List<Line>();
        int from = node.Start;
        while (from < node.End)
        {
            int length = _text.AsSpan(from, node.End - from).IndexOfAny('\r', '\n');
            int end = length < 0 ? node.End : from + length;
            lines.Add(new Line(from, end, end));
            from = end + (end + 1 < node.End && _text[end] == '\r' && _text[end + 1] == '\n' ? 2 : 1);
        }

        Raw(node, lines, node.Start, node.End);
    }
}
