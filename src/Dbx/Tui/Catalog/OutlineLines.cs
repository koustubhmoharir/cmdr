using System.Globalization;
using Dbx.Core.Catalog;
using Dbx.Core.Language;
using Shared.Tui;

namespace Dbx.Tui;

/// <summary>
/// The lines below an object's line: its metadata, its sections and their tables, the definition text, and the status lines. Each
/// builder is pure: it gives the lines of its part from the data it is given, in the layout of the outline. Indents: a line under an
/// object starts four columns in (under the object's name), and a section's content six (under the section's name).
/// </summary>
internal static class OutlineLines
{
    /// <summary>The widest a table cell may be, in columns; a longer value is cut with an ellipsis.</summary>
    public const int MaxCellWidth = 40;

    private const string OpenGlyph = "▾";
    private const string ClosedGlyph = "▸";
    private const string Separator = "  ";
    private const string NotAvailable = " — not available from this provider";
    private const int ChildIndent = 4;
    private const int FoldIndent = 2;
    private const int ContentIndent = 6;

    /// <summary>The symbol of an object's kind: the completion's table or view symbol.</summary>
    /// <param name="kind">The kind of the object.</param>
    public static string KindSymbol(CatalogObjectKind kind) => kind is CatalogObjectKind.View or CatalogObjectKind.MaterializedView
        ? CompletionKinds.Of(CompletionItemKind.View).Symbol
        : CompletionKinds.Of(CompletionItemKind.Table).Symbol;

    /// <summary>The fold glyph of a line: open or closed.</summary>
    /// <param name="expanded">True when the line is open.</param>
    public static string Fold(bool expanded) => expanded ? OpenGlyph : ClosedGlyph;

    /// <summary>A status line: a listing or details message, with its role. Depth 0 for the listing, 1 under an object.</summary>
    /// <param name="depth">The depth of the line.</param>
    /// <param name="obj">The object the status is about; null for the listing.</param>
    /// <param name="text">The text of the status.</param>
    /// <param name="role">The role of the text: <see cref="OutlineRole.Message"/> or <see cref="OutlineRole.Error"/>.</param>
    public static OutlineLine Status(int depth, CatalogObjectRef? obj, string text, OutlineRole role) =>
        new(OutlineLineKind.Message, depth, obj, null, false, false, Spans(depth == 0 ? 0 : ChildIndent, Span(text, role)), null);

    /// <summary>The metadata lines of an object: each key padded to the longest key, then the value's first line.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="entries">The metadata, in stored order.</param>
    public static List<OutlineLine> Metadata(CatalogObjectRef obj, IReadOnlyList<MetadataEntry> entries)
    {
        var lines = new List<OutlineLine>();
        if (entries.Count == 0)
        {
            return lines;
        }

        int keyWidth = entries.Max(entry => TextWidth.Columns(entry.Key));
        foreach (MetadataEntry entry in entries)
        {
            // A value of more than one line shows its first line and an ellipsis. Trimming first keeps a trailing new line from counting.
            string value = entry.Value.Trim();
            int cut = value.IndexOfAny(['\r', '\n']);
            string shown = cut < 0 ? value : value[..cut] + "…";
            lines.Add(Line(OutlineLineKind.Metadata, 1, obj, null, false, false,
                Spans(ChildIndent, Span(TextWidth.Fit(entry.Key, keyWidth) + Separator, OutlineRole.Dim), Span(shown, OutlineRole.Value)),
                null));
        }

        return lines;
    }

    /// <summary>
    /// The lines of an expanded object whose details are loaded: its metadata, then its sections in order (Columns, Indexes, Keys,
    /// then Definition for a view or materialized view).
    /// </summary>
    /// <param name="obj">The object.</param>
    /// <param name="kind">The kind of the object, from the listing: it decides whether the definition is shown.</param>
    /// <param name="details">The loaded details.</param>
    /// <param name="expanded">The sections that are open.</param>
    public static List<OutlineLine> Details(CatalogObjectRef obj, CatalogObjectKind kind, CatalogDetails details, IReadOnlySet<CatalogSection> expanded)
    {
        var lines = Metadata(obj, details.Metadata);

        if (details.Columns is null)
        {
            lines.Add(NotAvailableLine(obj, CatalogSection.Columns, "Columns" + NotAvailable));
        }
        else
        {
            AddTable(lines, obj, CatalogSection.Columns, "Columns", ColumnTable(details), expanded);
        }

        if (details.Indexes is null)
        {
            lines.Add(NotAvailableLine(obj, CatalogSection.Indexes, "Indexes" + NotAvailable));
        }
        else
        {
            AddTable(lines, obj, CatalogSection.Indexes, "Indexes", IndexTable(details.Indexes), expanded);
        }

        if (details.Keys is null)
        {
            lines.Add(NotAvailableLine(obj, CatalogSection.Keys, "Keys" + NotAvailable));
        }
        else
        {
            AddTable(lines, obj, CatalogSection.Keys, "Keys", KeyTable(details.Keys), expanded);
        }

        if (kind is CatalogObjectKind.View or CatalogObjectKind.MaterializedView)
        {
            AddDefinition(lines, obj, details.Definition, expanded.Contains(CatalogSection.Definition));
        }

        return lines;
    }

    /// <summary>
    /// The rows of a section's table, each cell's full value, in the order the outline draws them. The search reads these rather than the
    /// cut text. Empty for a section that is not available or has no rows.
    /// </summary>
    /// <param name="details">The loaded details of the object.</param>
    /// <param name="section">The section: Columns, Indexes or Keys. The definition is not a table.</param>
    public static IReadOnlyList<string[]> SectionRows(CatalogDetails details, CatalogSection section) => section switch
    {
        CatalogSection.Columns when details.Columns is not null => ColumnTable(details).Rows,
        CatalogSection.Indexes when details.Indexes is { } indexes => IndexTable(indexes).Rows,
        CatalogSection.Keys when details.Keys is { } keys => KeyTable(keys).Rows,
        _ => [],
    };

    /// <summary>
    /// The lines of a view's definition as the outline draws them: a new line is <c>\n</c> or <c>\r\n</c>, and a tab is four spaces, so the
    /// layout does not depend on the terminal's tab stops.
    /// </summary>
    /// <param name="definition">The definition text.</param>
    public static IReadOnlyList<string> DefinitionLines(string definition) =>
        definition.Replace("\r\n", "\n").Split('\n').Select(text => text.Replace("\t", "    ")).ToList();

    private static void AddDefinition(List<OutlineLine> lines, CatalogObjectRef obj, string? definition, bool expanded)
    {
        if (definition is null)
        {
            lines.Add(NotAvailableLine(obj, CatalogSection.Definition, "Definition — not available"));
            return;
        }

        lines.Add(SectionLine(obj, CatalogSection.Definition, "Definition", canFold: true, expanded));
        if (!expanded)
        {
            return;
        }

        foreach (string text in DefinitionLines(definition))
        {
            lines.Add(Line(OutlineLineKind.Text, 2, obj, CatalogSection.Definition, false, false,
                Spans(ContentIndent, Span(text, OutlineRole.Value)), null));
        }
    }

    // A section line with a count. An empty table cannot fold, and a table with items is folded open or closed.
    private static void AddTable(List<OutlineLine> lines, CatalogObjectRef obj, CatalogSection section, string name, Table table, IReadOnlySet<CatalogSection> expanded)
    {
        if (table.Rows.Count == 0)
        {
            lines.Add(SectionLine(obj, section, name + " (0)", canFold: false, expanded: false));
            return;
        }

        bool open = expanded.Contains(section);
        lines.Add(SectionLine(obj, section, name + " (" + table.Rows.Count.ToString(CultureInfo.InvariantCulture) + ")", canFold: true, open));
        if (open)
        {
            lines.AddRange(TableLines(obj, section, table));
        }
    }

    private static OutlineLine SectionLine(CatalogObjectRef obj, CatalogSection section, string text, bool canFold, bool expanded)
    {
        List<OutlineSpan> spans = canFold
            ? Spans(FoldIndent, Span(Fold(expanded), OutlineRole.Fold), Span(" ", OutlineRole.Dim), Span(text, OutlineRole.SectionName))
            : Spans(ChildIndent, Span(text, OutlineRole.SectionName));
        return Line(OutlineLineKind.Section, 1, obj, section, canFold, expanded, spans, null);
    }

    private static OutlineLine NotAvailableLine(CatalogObjectRef obj, CatalogSection section, string text) =>
        Line(OutlineLineKind.Section, 1, obj, section, false, false, Spans(ChildIndent, Span(text, OutlineRole.Message)), null);

    // The table's lines: a header, then one row per item. A column whose cells are all empty is left out, header and all, unless the
    // table keeps it. Each column is as wide as its widest text, at most MaxCellWidth; the last column is not padded.
    private static IEnumerable<OutlineLine> TableLines(CatalogObjectRef obj, CatalogSection section, Table table)
    {
        int[] kept = Enumerable.Range(0, table.Headers.Length)
            .Where(column => table.AlwaysKept?.Contains(column) == true || table.Rows.Any(row => !string.IsNullOrWhiteSpace(row[column])))
            .ToArray();
        int[] widths = kept.Select(column => Math.Min(
            MaxCellWidth,
            Math.Max(TextWidth.Columns(table.Headers[column]), table.Rows.Max(row => TextWidth.Columns(row[column]))))).ToArray();

        var headerSpans = new List<OutlineSpan>();
        for (int i = 0; i < kept.Length; i++)
        {
            headerSpans.Add(Span(Cell(table.Headers[kept[i]], widths[i], last: i == kept.Length - 1), OutlineRole.TableHeader));
        }

        yield return Line(OutlineLineKind.TableHeader, 2, obj, section, false, false, Spans(ContentIndent, [.. headerSpans]), null);

        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            string[] row = table.Rows[rowIndex];
            var spans = new List<OutlineSpan>();
            for (int i = 0; i < kept.Length; i++)
            {
                OutlineRole role = table.Roles?[kept[i]] ?? OutlineRole.Value;
                int column = kept[i];
                string cell = Cell(row[column], widths[i], last: i == kept.Length - 1);
                IReadOnlyList<OutlineSpan>? parts = table.Parts?.Invoke(rowIndex, column);
                if (parts is null)
                {
                    spans.Add(Span(cell, role));
                    continue;
                }

                // Use the existing cell formatting as the source of truth for truncation and padding.
                string cleanCell = TextWidth.Clean(cell);
                string full = TextWidth.Clean(row[column]);
                bool clipped = TextWidth.Columns(row[column]) > widths[i];
                int prefix = clipped ? TextWidth.Truncate(full, widths[i]).Length - 1 : full.Length;
                int remaining = prefix;
                foreach (OutlineSpan part in parts)
                {
                    string cleanPart = TextWidth.Clean(part.Text);
                    int length = Math.Min(remaining, cleanPart.Length);
                    if (length > 0) spans.Add(new OutlineSpan(cleanPart[..length], part.Role));
                    remaining -= length;
                }
                if (prefix < cleanCell.Length) spans.Add(new OutlineSpan(cleanCell[prefix..], OutlineRole.Value));
            }

            var cells = kept.Select(column => (table.Headers[column], row[column])).ToList();
            yield return Line(OutlineLineKind.TableRow, 2, obj, section, false, false, Spans(ContentIndent, [.. spans]), cells);
        }
    }

    private static string Cell(string text, int width, bool last) =>
        last ? TextWidth.Truncate(text, width) : TextWidth.Fit(text, width) + Separator;

    // The null and default columns are always kept: a column without a default or with only NOT NULL cells still says so. The primary-key
    // position is a value, and the name and the type have their own colours; the other cells are values too.
    private static Table ColumnTable(CatalogDetails details)
    {
        IReadOnlyList<CatalogColumn> columns = details.Columns ?? [];
        IReadOnlyDictionary<string, string> positions = KeyPositions(details);
        return new(
            ["pk", "name", "type", "null", "default", "generation", "collation", "metadata"],
            columns.Select(column => new[]
            {
                positions.GetValueOrDefault(column.Name, string.Empty),
                column.Name,
                column.DataType,
                Nullability(column.Nullable),
                column.Default ?? string.Empty,
                column.Generation ?? string.Empty,
                column.Collation ?? string.Empty,
                string.Join("; ", column.Metadata.Select(entry => entry.Key + "=" + entry.Value)),
            }).ToList(),
            new HashSet<int> { 3, 4 },
            [OutlineRole.Value, OutlineRole.ColumnName, OutlineRole.ColumnType, OutlineRole.Value, OutlineRole.Value, OutlineRole.Value, OutlineRole.Value, OutlineRole.Value]);
    }

    // The position of each primary-key column, one-based, with an arrow for its direction: ↑ ascending, ↓ descending, none when the direction
    // is not known. The first primary index gives the order and the directions; without one, the outgoing primary key gives the order only.
    // Names are matched exactly. Empty when the table has neither.
    private static IReadOnlyDictionary<string, string> KeyPositions(CatalogDetails details)
    {
        IReadOnlyList<CatalogKeyColumn> key = CatalogPrimaryKey.Columns(details);
        var positions = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < key.Count; i++)
        {
            string arrow = key[i].Descending switch
            {
                true => "↓",
                false => "↑",
                null => string.Empty,
            };
            positions.TryAdd(key[i].Name, (i + 1).ToString(CultureInfo.InvariantCulture) + arrow);
        }

        return positions;
    }

    private static string Nullability(bool? nullable) => nullable switch
    {
        true => "null",
        false => "not null",
        null => "?",
    };

    private static Table IndexTable(IReadOnlyList<CatalogIndex> indexes) => new(
        ["name", "kind", "unique", "primary", "columns", "include", "filter", "disabled"],
        indexes.Select(index => new[]
        {
            index.Name,
            index.Kind ?? string.Empty,
            index.Unique == true ? "unique" : string.Empty,
            index.Primary == true ? "primary" : string.Empty,
            ColumnText(ColumnParts(index.Columns.Select(column => (column.Name, column.Descending == true)))),
            ColumnText(ColumnParts(index.Includes.Select(name => (name, false)))),
            index.Filter ?? string.Empty,
            index.Disabled == true ? "disabled" : string.Empty,
        }).ToList(),
        Roles: [OutlineRole.Name, OutlineRole.Value, OutlineRole.Value, OutlineRole.Value, OutlineRole.Value, OutlineRole.Value, OutlineRole.Value, OutlineRole.Value],
        Parts: (row, column) => column switch
        {
            4 => ColumnParts(indexes[row].Columns.Select(c => (c.Name, c.Descending == true))),
            5 => ColumnParts(indexes[row].Includes.Select(name => (name, false))),
            _ => null,
        });

    private static Table KeyTable(IReadOnlyList<CatalogKey> keys) => new(
        ["kind", "name", "columns", "references", "on delete", "on update", "definition"],
        keys.Select(key => new[]
        {
            KeyKindText(key),
            key.Name,
            ColumnText(ColumnParts((key.Incoming ? key.ReferencedColumns : key.Columns).Select(name => (name, false)))),
            References(key),
            key.OnDelete ?? string.Empty,
            key.OnUpdate ?? string.Empty,
            key.Definition ?? string.Empty,
        }).ToList(),
        Roles: [OutlineRole.Value, OutlineRole.Name, OutlineRole.Value, OutlineRole.Value, OutlineRole.Value, OutlineRole.Value, OutlineRole.Value],
        Parts: (row, column) => column == 2
            ? ColumnParts((keys[row].Incoming ? keys[row].ReferencedColumns : keys[row].Columns).Select(name => (name, false)))
            : null);

    private static IReadOnlyList<OutlineSpan> ColumnParts(IEnumerable<(string Name, bool Descending)> columns)
    {
        var parts = new List<OutlineSpan>();
        foreach ((string name, bool descending) in columns)
        {
            if (parts.Count > 0) parts.Add(new OutlineSpan(", ", OutlineRole.Value));
            parts.Add(new OutlineSpan(name, OutlineRole.ColumnName));
            if (descending) parts.Add(new OutlineSpan(" desc", OutlineRole.Value));
        }
        return parts;
    }

    private static string ColumnText(IReadOnlyList<OutlineSpan> parts) => string.Concat(parts.Select(part => part.Text));

    private static string KeyKindText(CatalogKey key)
    {
        if (key.Incoming)
        {
            return "← FK";
        }

        return key.Kind switch
        {
            CatalogKeyKind.PrimaryKey => "PK",
            CatalogKeyKind.Unique => "UNIQUE",
            CatalogKeyKind.ForeignKey => "FK",
            CatalogKeyKind.Check => "CHECK",
            _ => "OTHER",
        };
    }

    // The other table of a key with its columns in parentheses. An outgoing key's other table is the one it references, with the referenced
    // columns. An incoming key is held from the referencing side (its Columns are the referencing table's, its ReferencedColumns this
    // table's), so the row shows this table's columns under columns and the referencing table with its own columns here.
    private static string References(CatalogKey key)
    {
        if (key.Referenced is null)
        {
            return string.Empty;
        }

        string table = OutlineFilter.Qualified(key.Referenced);
        IReadOnlyList<string> columns = key.Incoming ? key.Columns : key.ReferencedColumns;
        return columns.Count == 0 ? table : table + " (" + string.Join(", ", columns) + ")";
    }

    // The spans of a line after its indent. Empty spans are dropped, and so are trailing spaces: a padded last cell or an empty
    // value would otherwise leave spaces that nothing shows.
    private static List<OutlineSpan> Spans(int indent, params OutlineSpan[] spans)
    {
        var list = new List<OutlineSpan>(spans.Length + 1);
        if (indent > 0)
        {
            list.Add(new OutlineSpan(new string(' ', indent), OutlineRole.Dim));
        }

        list.AddRange(spans.Where(span => span.Text.Length > 0));
        while (list.Count > 0)
        {
            OutlineSpan last = list[^1];
            string trimmed = last.Text.TrimEnd(' ');
            if (trimmed.Length == 0)
            {
                list.RemoveAt(list.Count - 1);
                continue;
            }

            list[^1] = last with { Text = trimmed };
            break;
        }

        return list;
    }

    private static OutlineSpan Span(string text, OutlineRole role) => new(TextWidth.Clean(text), role);

    private static OutlineLine Line(
        OutlineLineKind kind,
        int depth,
        CatalogObjectRef obj,
        CatalogSection? section,
        bool canFold,
        bool expanded,
        List<OutlineSpan> spans,
        IReadOnlyList<(string Header, string Value)>? cells) =>
        new(kind, depth, obj, section, canFold, expanded, spans, cells);

    /// <summary>
    /// A table: its headers, and one row of cells for each item, in the headers' order. <paramref name="AlwaysKept"/> are the indexes of
    /// the columns that are drawn even when all their cells are empty; null keeps only the columns with a value. <paramref name="Roles"/>
    /// are the roles of the cells by column index, one for each header; null gives every cell a <see cref="OutlineRole.Value"/>.
    /// </summary>
    private sealed record Table(string[] Headers, IReadOnlyList<string[]> Rows, IReadOnlySet<int>? AlwaysKept = null, OutlineRole[]? Roles = null, Func<int, int, IReadOnlyList<OutlineSpan>?>? Parts = null);
}
