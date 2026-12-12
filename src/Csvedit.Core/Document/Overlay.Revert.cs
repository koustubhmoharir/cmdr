namespace Csvedit.Core.Document;

public sealed partial class Overlay
{
    /// <summary>Gets the original value of a revertible edited base cell; null means the original field was missing.</summary>
    public bool TryGetOriginalCell(int row, int column, out string? original)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        original = null;
        if (Resolve(row) is not BaseRowRef baseRef || !_edits.TryGetValue(baseRef.BaseRow, out BaseEdit baseEdit)
            || column >= baseEdit.Fields.Length || baseEdit.Fields[column] is null)
            return false;

        if (!CanRevert(baseEdit.Fields, column, baseEdit.BaseWidth)) return false;
        var record = _base.Record(baseRef.BaseRow);
        original = column < record.Fields.Length ? record.Fields[column] : null;
        return true;
    }

    /// <summary>True when a visible base row has a revertible edit in the file column.</summary>
    public bool CanRevertColumn(int column)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        var ranges = VisibleBaseRanges();
        foreach ((int row, BaseEdit baseEdit) in _edits)
        {
            if (column < baseEdit.Fields.Length && baseEdit.Fields[column] is not null && InRanges(row, ranges)
                && CanRevert(baseEdit.Fields, column, baseEdit.BaseWidth)) return true;
        }
        return false;
    }

    /// <summary>Restores an edited cell of a visible base row to its original value.</summary>
    public void RevertCell(int row, int column)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        if (Resolve(row) is not BaseRowRef baseRef || !_edits.TryGetValue(baseRef.BaseRow, out BaseEdit baseEdit)
            || column >= baseEdit.Fields.Length || baseEdit.Fields[column] is null) return;
        if (!PlanRevert(baseEdit.Fields, column, baseEdit.BaseWidth, out string?[]? after)) return;
        Mutate(() => Apply(new BaseEditChange(baseRef.BaseRow, baseEdit.BaseWidth, baseEdit.Fields, after)));
    }

    /// <summary>Restores edited cells in a file column as one undo step, excluding deleted and inserted rows.</summary>
    public void RevertColumn(int column)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        var ranges = VisibleBaseRanges();
        var changes = new List<(int Row, int Width, string?[] Before, string?[]? After)>();
        foreach ((int row, BaseEdit baseEdit) in _edits)
        {
            if (column < baseEdit.Fields.Length && baseEdit.Fields[column] is not null && InRanges(row, ranges)
                && PlanRevert(baseEdit.Fields, column, baseEdit.BaseWidth, out string?[]? after))
                changes.Add((row, baseEdit.BaseWidth, baseEdit.Fields, after));
        }
        if (changes.Count == 0) return;
        Mutate(() =>
        {
            foreach (var change in changes)
                Apply(new BaseEditChange(change.Row, change.Width, change.Before, change.After));
        });
    }

    private (int First, int Count)[] VisibleBaseRanges() => Pieces.OfType<BasePiece>()
        .Select(piece => (First: piece.FirstRow, piece.Count)).OrderBy(range => range.First).ToArray();

    private static bool CanRevert(string?[] edit, int column, int baseWidth) =>
        column < baseWidth || column == edit.Length - 1 || edit[column] != string.Empty;

    private static bool PlanRevert(string?[] before, int column, int baseWidth, out string?[]? after)
    {
        if (!CanRevert(before, column, baseWidth))
        {
            after = before;
            return false;
        }
        bool missing = column >= baseWidth;
        bool laterField = column < before.Length - 1;
        var result = (string?[])before.Clone();
        result[column] = null;
        int length = result.Length;
        if (missing && !laterField)
        {
            while (length > baseWidth && result[length - 1] is null) length--;
        }
        if (length != result.Length) Array.Resize(ref result, length);
        after = result.All(value => value is null) && result.Length <= baseWidth ? null : result;
        return true;
    }
}
