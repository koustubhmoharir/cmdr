using System.Collections.Immutable;
using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// Tables. The render model has no spans, so a spanned cell's text is in its first column and the columns it covers are empty.
/// A further copy of a repeated cell shows its text with no source offsets. A cell is one run; the blocks of an AsciiDoc cell
/// are shown one after the other in it, a blank between them.
/// </summary>
internal sealed partial class Emitter
{
    /// <summary>The most cells of a table that is drawn as one; a larger one is shown as written.</summary>
    private const int MaxTableCells = 200_000;

    /// <summary>The cells of the table being drawn and of the tables inside its cells.</summary>
    private long _tableCells;

    /// <summary>Whether copies of AsciiDoc cells have added all that may be added to the document.</summary>
    private bool _copiesFull;

    private void Table(TableNode node)
    {
        TableData table = node.Table;
        int columns = table.Columns.Count;
        if (columns == 0 || table.Rows.Count == 0 || (long)columns * table.Rows.Count > MaxTableCells)
        {
            AsWritten(node);
            return;
        }

        _tableCells = (long)columns * table.Rows.Count;
        _inlines.StartBlock();
        var rows = ImmutableArray.CreateBuilder<TableRowModel>(table.Rows.Count);
        foreach (TableRowData row in table.Rows)
        {
            rows.Add(Row(node, row));
        }

        bool pipes = _text.AsSpan(node.Start, node.End - node.Start).Contains("|===", StringComparison.Ordinal);
        var sourceCells = table.Rows.Select(row =>
        {
            var cells = new TableSourceCell?[columns];
            foreach (var cell in row.Cells)
            {
                if (!pipes || cell.Column >= columns || cell.IsCopy || cell.Blocks != null || table.StyleOf(cell, row.IsHeader) == 'a') continue;
                int start = cell.Pieces.Count == 0 ? cell.Position : cell.Pieces[0].Start;
                int end = cell.Pieces.Count == 0 ? start : cell.Pieces[^1].End;
                cells[cell.Column] = new(start, end);
            }
            return ImmutableArray.Create(cells);
        }).ToImmutableArray();
        var model = new TableModel(table.Columns.Select(column => column.Alignment).ToImmutableArray(), rows.MoveToImmutable()) { SourceCells = sourceCells };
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

            cells[cell.Column] = CellRun(node, cell, row.IsHeader, start);
            positions[cell.Column] = cell.IsCopy ? Cell.Synthetic : cell.Position - node.Start;
        }

        ImmutableArray<Run> runs = ImmutableArray.Create(cells);
        return new TableRowModel(row.IsHeader, start, runs, ImmutableArray.Create(positions), SourceLength.ContentEnds(_text, node.Start, node.End, runs));
    }

    private Run CellRun(TableNode node, TableCellData cell, bool isHeader, int rowStart)
    {
        (int Spans, int Links) found = _inlines.Found;
        var atoms = new List<Atom>();
        CellAtoms(atoms, node.Table, node.Attributes, cell, isHeader, InlineStyle.None, repeated: false);
        var builder = new RunBuilder(node.Start);
        InlineStyle flags = isHeader ? InlineStyle.Strong : InlineStyle.None;
        Write(builder, new InlineText([.. atoms]), new CellStyle(StyleRole.Body, flags), keepIndent: false);
        ImmutableArray<Cell> cells = builder.Finish()[0].Cells;
        if (cell.IsCopy)
        {
            // The first copy alone maps the source, and has its spans and links.
            _inlines.Forget(found);
            cells = cells.Select(shown => shown with { Offset = Cell.Synthetic, LinkId = -1 }).ToImmutableArray();
        }

        return new Run(cells, rowStart);
    }

    /// <summary>Adds what a cell of <paramref name="table"/> shows.</summary>
    /// <param name="atoms">The atoms of the drawn cell so far.</param>
    /// <param name="table">The table the cell is in.</param>
    /// <param name="attributes">The attributes at the table.</param>
    /// <param name="cell">The cell.</param>
    /// <param name="isHeader">Whether the cell is in a header row.</param>
    /// <param name="outer">The styles of the cells around the table.</param>
    /// <param name="repeated">Whether the table is inside a copy of a repeated cell.</param>
    private void CellAtoms(
        List<Atom> atoms,
        TableData table,
        DocumentAttributes attributes,
        TableCellData cell,
        bool isHeader,
        InlineStyle outer,
        bool repeated)
    {
        char style = table.StyleOf(cell, isHeader);
        InlineStyle flags = outer | (isHeader ? InlineStyle.Strong : InlineStyle.None) | style switch
        {
            's' or 'h' => InlineStyle.Strong,
            'e' => InlineStyle.Emphasis,
            'm' or 'l' => InlineStyle.Code,
            _ => InlineStyle.None,
        };

        // The text of a copy of a cell of inline text is bounded where the table is read; blocks can hold tables that repeat
        // cells of their own, so their copies count against what may be added.
        bool copy = repeated || cell.IsCopy;
        bool counted = repeated || (cell.IsCopy && cell.Blocks is not null);
        if (counted && _copiesFull)
        {
            return;
        }

        int before = atoms.Count;
        if (cell.Blocks is { } blocks)
        {
            Flatten(atoms, blocks, flags, copy);
        }
        else
        {
            var options = new InlineOptions
            {
                Attributes = attributes,
                Subs = style == 'l' ? Substitutions.None : Substitutions.Normal,
                Repeated = copy,
            };
            AddLeaf(atoms, _inlines.Parse(cell.Pieces, options), flags);
        }

        if (counted && !_catalog.TryExpand(atoms.Count - before))
        {
            atoms.RemoveRange(before, atoms.Count - before);
            _copiesFull = true;
        }
    }

    /// <summary>Adds the text of the leaf blocks of an AsciiDoc cell. Delimiter lines are not text.</summary>
    private void Flatten(List<Atom> atoms, List<Node> nodes, InlineStyle flags, bool repeated)
    {
        foreach (Node node in nodes)
        {
            switch (node)
            {
                case TextNode text:
                    AddLeaf(atoms, CellText(text, flags, repeated), text.Flags | flags);
                    break;
                case CodeNode code:
                    AddLeaf(atoms, CellCode(code, flags, repeated), flags | InlineStyle.Code);
                    break;
                case RawNode raw:
                    AddLeaf(atoms, Written(raw.Lines, flags, StyleRole.Html), flags);
                    break;
                case IncludeNode include:
                    AddLeaf(atoms, IncludeLabel(include), flags);
                    break;
                case ContainerNode container:
                    Flatten(atoms, container.Children, flags, repeated);
                    break;
                case TableNode table:
                    NestedTable(atoms, table, flags, repeated);
                    break;
            }
        }
    }

    private InlineText CellText(TextNode node, InlineStyle flags, bool repeated)
    {
        var options = new InlineOptions
        {
            Attributes = node.Attributes,
            Bibliography = node.Bibliography,
            BlockImage = node.BlockImage,
            Subs = BlockSubstitutions.Resolve(node.Subs, Substitutions.Normal),
            Repeated = repeated,
        };
        InlineText parsed = _inlines.Parse(node.Lines, options);
        var atoms = new List<Atom>(parsed.Count);
        if (node.Checkbox is { } checkbox)
        {
            for (int offset = checkbox.Start; offset < checkbox.End; offset++)
            {
                atoms.Add(Atom.Source(_text[offset], offset) with { Role = StyleRole.TaskBox });
            }

            atoms.Add(Blank(flags));
        }

        if (node.Prefix is { } prefix)
        {
            atoms.AddRange(prefix.Select(c => Blank(flags) with { Char = c, Match = c }));
        }

        for (int index = 0; index < parsed.Count; index++)
        {
            atoms.Add(parsed[index]);
        }

        return new InlineText([.. atoms]);
    }

    private InlineText CellCode(CodeNode code, InlineStyle flags, bool repeated)
    {
        Substitutions subs = BlockSubstitutions.Resolve(code.Subs, Substitutions.Verbatim);
        InlineStyle style = flags | InlineStyle.Code;
        if ((subs & Formatting) == 0)
        {
            return Written(code.Lines, style, StyleRole.Body);
        }

        var options = new InlineOptions { Attributes = code.Attributes, Subs = subs, KeepIndent = true, Repeated = repeated };
        return _inlines.Parse(code.Lines, options);
    }

    /// <summary>Lines as written, a line break between two.</summary>
    private InlineText Written(List<Line> lines, InlineStyle flags, StyleRole role)
    {
        var atoms = new List<Atom>();
        for (int index = 0; index < lines.Count; index++)
        {
            if (index > 0)
            {
                atoms.Add(Atom.Source('\n', lines[index - 1].Break) with { Flags = flags, Role = role });
            }

            for (int offset = lines[index].Start; offset < lines[index].End; offset++)
            {
                atoms.Add(Atom.Source(_text[offset], offset) with { Flags = flags, Role = role });
            }
        }

        return new InlineText([.. atoms]);
    }

    private void NestedTable(List<Atom> atoms, TableNode node, InlineStyle flags, bool repeated)
    {
        TableData table = node.Table;
        _tableCells += (long)table.Columns.Count * table.Rows.Count;
        if (_tableCells > MaxTableCells)
        {
            AddLeaf(atoms, Written(SourceLines(node), flags, StyleRole.Html), flags);
            return;
        }

        foreach (TableRowData row in table.Rows)
        {
            foreach (TableCellData cell in row.Cells)
            {
                CellAtoms(atoms, table, node.Attributes, cell, row.IsHeader, flags, repeated);
            }
        }
    }

    /// <summary>
    /// Adds the shown characters of one leaf in the styles <paramref name="flags"/>, without the blanks at its ends, after a
    /// blank when the cell has text already.
    /// </summary>
    private static void AddLeaf(List<Atom> atoms, InlineText text, InlineStyle flags)
    {
        int from = 0;
        int to = text.Count;
        while (from < to && (text[from].IsHidden || IsLineBlank(text[from])))
        {
            from++;
        }

        while (to > from && (text[to - 1].IsHidden || IsLineBlank(text[to - 1])))
        {
            to--;
        }

        if (from >= to)
        {
            return;
        }

        if (atoms.Count > 0)
        {
            atoms.Add(Blank(InlineStyle.None));
        }

        for (int index = from; index < to; index++)
        {
            if (!text[index].IsHidden)
            {
                // A cell is one run: its line breaks are blanks.
                atoms.Add(text[index] with { HardBreak = false, Flags = text[index].Flags | flags });
            }
        }
    }

    /// <summary>A generated blank.</summary>
    private static Atom Blank(InlineStyle flags) =>
        Atom.Source(' ', Atom.Generated) with { Flags = flags };

    /// <summary>The source lines of a node.</summary>
    private List<Line> SourceLines(Node node)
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

        return lines;
    }

    /// <summary>A table that is not drawn as one: its lines, dim.</summary>
    private void AsWritten(TableNode node) => Raw(node, SourceLines(node), node.Start, node.End);
}
