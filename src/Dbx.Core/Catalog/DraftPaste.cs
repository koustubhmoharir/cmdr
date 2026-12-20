namespace Dbx.Core.Catalog;

/// <summary>Applies a rectangular block to a draft without mutating the original.</summary>
public static class DraftPaste
{
    public static TableDraft Apply(TableDraft draft, int row, int column, IReadOnlyList<IReadOnlyList<string>> values, int endRow = -1, int endColumn = -1)
    {
        if (row < 0 || column < 0 || column >= 5 || values.Count == 0 || values[0].Count == 0)
            throw new FormatException("Invalid paste position or empty block.");
        int width = values[0].Count;
        if (values.Any(r => r.Count != width)) throw new FormatException("Paste rows have different widths.");
        bool fill = values.Count == 1 && width == 1 && endRow >= 0 && endColumn >= 0;
        int startRow = fill ? Math.Min(row, endRow) : row;
        int startColumn = fill ? Math.Min(column, endColumn) : column;
        int height = fill ? Math.Abs(endRow - row) + 1 : values.Count;
        width = fill ? Math.Abs(endColumn - column) + 1 : width;
        if (startColumn < 0 || startColumn + width > 5 || startRow > draft.Columns.Count)
            throw new FormatException("Paste extends beyond the table designer.");
        var columns = draft.Columns.ToList();
        while (columns.Count < startRow + height) columns.Add(new DraftColumn());
        for (int r = 0; r < height; r++)
        for (int c = 0; c < width; c++)
        {
            string value = fill ? values[0][0] : values[r][c];
            var item = columns[startRow + r];
            columns[startRow + r] = (startColumn + c) switch
            {
                0 => item with { Name = value },
                1 => item with { Type = value },
                2 => item with { Nullable = ParseNull(value) },
                3 => item with { Key = ParseKey(value) },
                4 => item with { Default = value },
                _ => throw new FormatException("Invalid column.")
            };
        }
        return draft with { Columns = columns };
    }

    private static bool ParseNull(string value) => value.Trim().ToUpperInvariant() switch
    {
        "NULL" or "TRUE" or "YES" or "1" => true,
        "NOT NULL" or "FALSE" or "NO" or "0" => false,
        _ => throw new FormatException("Nulls must be NULL or NOT NULL.")
    };

    private static int ParseKey(string value)
    {
        value = value.Trim();
        if (value.Length == 0) return 0;
        if (value.Equals("PK", StringComparison.OrdinalIgnoreCase)) return 1;
        if (value.StartsWith("PK ", StringComparison.OrdinalIgnoreCase)) value = value[3..].Trim();
        if (int.TryParse(value, out int key) && key > 0) return key;
        throw new FormatException("Key must be a positive position, PK, or empty.");
    }
}
