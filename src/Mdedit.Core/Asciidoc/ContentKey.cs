using System.Collections.Immutable;
using System.Globalization;
using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// The <see cref="RenderBlock.ContentKey"/> of an AsciiDoc block: a 128-bit hash of everything the layout draws, so that its
/// size does not grow with the block.
/// </summary>
internal struct ContentKey
{
    private ulong _first;
    private ulong _second;

    public static string Of(ImmutableArray<Run> runs, TableModel? table)
    {
        var key = new ContentKey { _first = 14695981039346656037UL, _second = 9650029242287828579UL };
        foreach (Run run in runs)
        {
            key.Add(run);
        }

        if (table is not null)
        {
            foreach (ColumnAlignment alignment in table.Alignments)
            {
                key.Add((int)alignment);
            }

            foreach (TableRowModel row in table.Rows)
            {
                key.Add(row.IsHeader ? 1 : 0);
                key.Add(row.Start);
                foreach (int position in row.Positions)
                {
                    key.Add(position);
                }

                foreach (int end in row.ContentEnds)
                {
                    key.Add(end);
                }
            }
        }

        return string.Create(CultureInfo.InvariantCulture, $"{key._first:x16}{key._second:x16}");
    }

    private void Add(Run run)
    {
        Add(run.Start);
        Add(run.IncludeOffset ?? -1);
        Add(run.Cells.Length);
        foreach (Cell cell in run.Cells)
        {
            Add(cell.Text.Length);
            foreach (char c in cell.Text)
            {
                Add(c);
            }

            Add(cell.Offset);
            Add((int)cell.Style.Role);
            Add((int)cell.Style.Inline);
            Add(cell.Style.HeadingLevel);
            Add((int)cell.Style.Token);
            Add(cell.LinkId);
        }
    }

    private void Add(int value)
    {
        unchecked
        {
            _first = (_first ^ (uint)value) * 1099511628211UL;
            _second = (_second + (uint)value) * 0xff51afd7ed558ccdUL;
            _second ^= _second >> 29;
        }
    }
}
