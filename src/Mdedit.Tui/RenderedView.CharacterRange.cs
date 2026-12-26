using Mdedit.Core.Render;

namespace Mdedit.Tui;

internal sealed partial class RenderedView
{
    /// <summary>A grapheme or a generated expression. Skip invisible marks at either edge.</summary>
    internal SourceRange? CharacterRange(bool backward)
    {
        if (!HasCursor) return null;
        int line = _line, cell = _cell;
        if (backward)
        {
            if (PrevStop(line, cell) is not { } previous || Built.BaseOffset(previous.Line) != Built.BaseOffset(line)) return null;
            (line, cell) = previous;
        }
        var cells = Built.Line(line).Cells;
        if (cell >= cells.Length || !cells[cell].IsMapped) return null;
        int from = OffsetOf(line, cell);
        return new SourceRange(from, from + SourceCells.Length(_document, from));
    }
}
