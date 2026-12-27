using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// Splits the lines of a table into cells and rows, as Asciidoctor's <c>parse_table</c> does: PSV with cell specifiers, CSV and
/// DSV. A table has at most <see cref="MaxColumns"/> columns; cells past them are dropped, and so is a last row that is not
/// full.
/// </summary>
internal sealed class TableParser
{
    /// <summary>The most columns a table can have.</summary>
    public const int MaxColumns = 1000;

    /// <summary>The most characters that repeating cells (<c>3*|</c>) can add to one table.</summary>
    private const int RepeatBudget = 1 << 20;

    private readonly string _text;
    private readonly string _delimiter;
    private readonly Format _format;
    private readonly List<TableColumn> _columns = [];
    private readonly List<TableRowData> _rows = [];
    private readonly Queue<CellSpec> _specs = new();
    private readonly Dictionary<int, int> _covered = [];
    private readonly Dictionary<int, int> _rowSpanned = [];
    private List<Line> _buffer = [];
    private List<TableCellData> _row = [];
    private int _columnCount = -1;
    private int _nextColumn;
    private int _visits;
    private int _closedRows;
    private int _advances = -1;
    private int _rowStart;
    private int _openLine;
    private int _openAt;
    private int _quotes;
    private char _first;
    private int _repeated;
    private bool _open;

    private TableParser(string text, Format format, string delimiter)
    {
        _text = text;
        _format = format;
        _delimiter = delimiter;
    }

    private enum Format
    {
        Psv,
        Csv,
        Dsv,
    }

    /// <summary>A cell specifier, such as <c>2+^.^h|</c>.</summary>
    private readonly record struct CellSpec(int Columns, int Rows, int Repeat, char Style)
    {
        public static CellSpec Single => new(1, 1, 1, '\0');
    }

    /// <summary>Parses the content lines of a table block.</summary>
    /// <param name="text">The source.</param>
    /// <param name="lines">The lines between the delimiters.</param>
    /// <param name="opening">The first character of the delimiter line.</param>
    /// <param name="metadata">The attributes of the table.</param>
    /// <param name="nested">Whether the table is in an AsciiDoc cell, where <c>!</c> separates the cells.</param>
    public static TableData Parse(string text, List<Line> lines, char opening, BlockMetadata metadata, bool nested)
    {
        string? name = metadata.Get("format");
        Format format = name switch
        {
            "csv" or "tsv" => Format.Csv,
            "dsv" => Format.Dsv,
            "psv" => Format.Psv,
            _ => opening == ',' ? Format.Csv : opening == ':' ? Format.Dsv : Format.Psv,
        };
        string standard = name == "tsv" ? "\t" : format switch { Format.Csv => ",", Format.Dsv => ":", _ => nested ? "!" : "|" };
        string? separator = metadata.Get("separator");
        string delimiter = string.IsNullOrEmpty(separator) ? standard : separator == "\\t" ? "\t" : separator;

        var parser = new TableParser(text, format, delimiter);
        if (metadata.Get("cols") is { } cols)
        {
            parser.Columns(cols);
        }

        bool header = parser.Run(lines.Where(line => !LineRules.IsLineComment(text.AsSpan(line.Start, line.Length))).ToList(), metadata);
        if (header && parser._rows.Count > 0)
        {
            parser._rows[0].IsHeader = true;
        }

        return new TableData(parser._columns, parser._rows);
    }

    /// <summary>The <c>cols</c> attribute: a number of columns, or a list of column specifiers.</summary>
    private void Columns(string cols)
    {
        string records = cols.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (int.TryParse(records, out int count))
        {
            for (int column = 0; column < Math.Min(count, MaxColumns); column++)
            {
                _columns.Add(new TableColumn(ColumnAlignment.Left, '\0'));
            }
        }
        else
        {
            foreach (string record in records.Split(records.Contains(',') ? ',' : ';'))
            {
                ColumnSpec(record);
                if (_columns.Count >= MaxColumns)
                {
                    break;
                }
            }
        }

        if (_columns.Count > 0)
        {
            _columnCount = _columns.Count;
        }
    }

    /// <summary>One column specifier, <c>3*^.^2e</c>: repetition, alignment, width, style.</summary>
    private void ColumnSpec(string record)
    {
        if (record.Length == 0)
        {
            _columns.Add(new TableColumn(ColumnAlignment.Left, '\0'));
            return;
        }

        int index = 0;
        int repeat = 1;
        int digits = Digits(record, 0);
        if (digits > 0 && digits < record.Length && record[digits] == '*')
        {
            repeat = Number(record.AsSpan(0, digits));
            index = digits + 1;
        }

        ColumnAlignment alignment = AlignmentAt(record, ref index);
        index += Digits(record, index);
        if (index < record.Length && record[index] is '%' or '~')
        {
            index++;
        }

        char style = index < record.Length && char.IsAsciiLetterLower(record[index]) ? record[index++] : '\0';
        if (index != record.Length)
        {
            return;
        }

        for (int column = 0; column < repeat && _columns.Count < MaxColumns; column++)
        {
            _columns.Add(new TableColumn(alignment, style));
        }
    }

    private static int Digits(ReadOnlySpan<char> text, int from)
    {
        int index = from;
        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            index++;
        }

        return index - from;
    }

    private static int Number(ReadOnlySpan<char> digits) =>
        digits.IsEmpty ? 1 : int.TryParse(digits, out int number) ? Math.Clamp(number, 1, MaxColumns) : MaxColumns;

    /// <summary>Reads an alignment such as <c>&gt;</c>, <c>.^</c> or <c>^.&gt;</c> and returns the horizontal one.</summary>
    private static ColumnAlignment AlignmentAt(ReadOnlySpan<char> text, ref int index)
    {
        ColumnAlignment alignment = ColumnAlignment.Left;
        if (index < text.Length && text[index] is '<' or '^' or '>')
        {
            alignment = text[index] switch { '^' => ColumnAlignment.Center, '>' => ColumnAlignment.Right, _ => ColumnAlignment.Left };
            index++;
        }

        if (index + 1 < text.Length && text[index] == '.' && text[index + 1] is '<' or '^' or '>')
        {
            index += 2;
        }

        return alignment;
    }

    /// <summary>Whether all of <paramref name="token"/> is a cell specifier.</summary>
    private static bool TrySpec(ReadOnlySpan<char> token, out CellSpec spec)
    {
        spec = CellSpec.Single;
        int index = 0;
        int operation = token.IndexOfAny('*', '+');
        if (operation > 0)
        {
            ReadOnlySpan<char> count = token[..operation];
            int dot = count.IndexOf('.');
            ReadOnlySpan<char> columns = dot < 0 ? count : count[..dot];
            ReadOnlySpan<char> rows = dot < 0 ? default : count[(dot + 1)..];
            if (Digits(columns, 0) != columns.Length || Digits(rows, 0) != rows.Length)
            {
                return false;
            }

            spec = token[operation] == '+'
                ? CellSpec.Single with { Columns = Number(columns), Rows = Number(rows) }
                : CellSpec.Single with { Repeat = Number(columns) };
            index = operation + 1;
        }

        AlignmentAt(token, ref index);
        if (index < token.Length && char.IsAsciiLetterLower(token[index]))
        {
            spec = spec with { Style = token[index] };
            index++;
        }

        return index == token.Length;
    }

    private bool Run(List<Line> lines, BlockMetadata metadata)
    {
        int next = 0;
        while (next < lines.Count && lines[next].IsEmpty)
        {
            next++;
        }

        bool header = metadata.HasOption("header");
        bool implicitHeader = !header && next == 0 && !metadata.HasOption("noheader");
        int index = -1;
        int boundary = -1;
        while (next < lines.Count)
        {
            Line line = lines[next++];
            index++;
            int cursor = line.Start;
            bool beyondFirst = index > 0;
            bool empty = beyondFirst && line.IsEmpty;
            if (empty)
            {
                boundary += boundary >= 0 ? 1 : 0;
            }
            else if (_format == Format.Psv)
            {
                if (_text.AsSpan(line.Start, line.Length).StartsWith(_delimiter))
                {
                    cursor += _delimiter.Length;
                    CloseOpenCell(CellSpec.Single, line, line.Start);
                    boundary = -1;
                }
                else if (SpecAtStart(line, out CellSpec spec, out int after))
                {
                    CloseOpenCell(spec, line, after - _delimiter.Length);
                    cursor = after;
                    boundary = -1;
                }
                else if (boundary >= 0 && boundary == index)
                {
                    implicitHeader = false;
                    boundary = -1;
                }
            }

            if (!beyondFirst && implicitHeader)
            {
                if (next < lines.Count && lines[next].IsEmpty)
                {
                    boundary = 1;
                }
                else
                {
                    implicitHeader = false;
                }
            }

            if (!empty)
            {
                if (_advances < 0 && !_open && _buffer.Count == 0 && _row.Count == 0)
                {
                    _openLine = line.Start;
                }

                if (_format == Format.Csv && boundary >= 0 && index == 0 && HasUnclosedQuote(line, cursor))
                {
                    implicitHeader = false;
                    boundary = -1;
                }

                Cells(line, cursor);
            }
            else if (_format != Format.Psv && !_open)
            {
                continue;
            }

            if (_open)
            {
                if (next >= lines.Count)
                {
                    CloseCell(endOfLine: true, position: line.End, line);
                }
            }
            else
            {
                while (next < lines.Count && lines[next].IsEmpty)
                {
                    next++;
                }
            }
        }

        return header || implicitHeader;
    }

    /// <summary><c>2+| …</c> at the start of a line: a specifier and the delimiter after it.</summary>
    private bool SpecAtStart(Line line, out CellSpec spec, out int after)
    {
        spec = default;
        after = 0;
        ReadOnlySpan<char> content = _text.AsSpan(line.Start, line.Length);
        int delimiter = content.IndexOf(_delimiter);
        if (delimiter < 0 || !TrySpec(content[..delimiter].TrimStart(" \t"), out spec))
        {
            return false;
        }

        after = line.Start + delimiter + _delimiter.Length;
        return true;
    }

    private bool HasUnclosedQuote(Line line, int cursor)
    {
        ReadOnlySpan<char> rest = _text.AsSpan(cursor, Math.Max(0, line.End - cursor)).Trim();
        return !rest.IsEmpty && rest[0] == '"' && rest.Count('"') % 2 == 1;
    }

    /// <summary>The cells that end on a line, from <paramref name="cursor"/>, and what is left of the last one.</summary>
    private void Cells(Line line, int cursor)
    {
        int end = Math.Max(cursor, line.End);
        int from = cursor;
        while (true)
        {
            int found = _text.AsSpan(from, end - from).IndexOf(_delimiter);
            if (found < 0)
            {
                Append(line, cursor, end);
                if (_format == Format.Psv || (_format == Format.Csv && _first == '"' && _quotes % 2 == 1))
                {
                    _open = true;
                }
                else
                {
                    CloseCell(endOfLine: true, position: end, line);
                }

                return;
            }

            int delimiter = from + found;
            int after = delimiter + _delimiter.Length;
            if (_format == Format.Csv)
            {
                Count(cursor, delimiter);
                if (_first == '"' && _quotes % 2 == 1)
                {
                    // The delimiter is inside quotes: part of the cell.
                    AddPiece(line, cursor, after);
                    from = cursor = after;
                    if (cursor >= end)
                    {
                        _open = true;
                        return;
                    }

                    continue;
                }

                AddPiece(line, cursor, delimiter);
            }
            else if (delimiter > cursor && _text[delimiter - 1] == '\\')
            {
                // An escaped delimiter is part of the cell, without its backslash.
                AddPiece(line, cursor, delimiter - 1);
                AddPiece(line, delimiter, after);
                from = cursor = after;
                if (cursor >= end)
                {
                    _open = true;
                    return;
                }

                continue;
            }
            else if (_format == Format.Psv)
            {
                int text = SpecAtEnd(cursor, delimiter, out CellSpec spec);
                _specs.Enqueue(spec);
                AddPiece(line, cursor, text);
            }
            else
            {
                AddPiece(line, cursor, delimiter);
            }

            CloseCell(endOfLine: false, position: delimiter, line);
            _openLine = line.Start;
            _openAt = delimiter;
            from = cursor = after;
            if (cursor >= end)
            {
                // The line ends with a delimiter: a cell is open after it.
                _open = true;
                return;
            }
        }
    }

    /// <summary>A specifier after blanks at the end of the text before a delimiter; returns where the text ends.</summary>
    private int SpecAtEnd(int from, int to, out CellSpec spec)
    {
        spec = CellSpec.Single;
        int token = to;
        while (token > from && !Chars.IsBlank(_text[token - 1]))
        {
            token--;
        }

        return token > from && token < to && TrySpec(_text.AsSpan(token, to - token), out spec) ? token : Reset(out spec, to);

        static int Reset(out CellSpec spec, int end)
        {
            spec = CellSpec.Single;
            return end;
        }
    }

    private void Append(Line line, int from, int to)
    {
        Count(from, to);
        AddPiece(line, from, to);
    }

    /// <summary>Counts the quotes of a CSV cell, and notes its first character.</summary>
    private void Count(int from, int to)
    {
        if (_format != Format.Csv)
        {
            return;
        }

        for (int index = from; index < to; index++)
        {
            if (_first == '\0' && !Chars.IsSpace(_text[index]))
            {
                _first = _text[index];
            }

            _quotes += _text[index] == '"' ? 1 : 0;
        }
    }

    private void AddPiece(Line line, int from, int to)
    {
        if (to > from)
        {
            _buffer.Add(new Line(from, to, line.Break));
        }
    }

    private void CloseOpenCell(CellSpec spec, Line line, int delimiter)
    {
        _specs.Enqueue(spec);
        if (_open)
        {
            CloseCell(endOfLine: true, position: delimiter, line);
        }

        _openLine = line.Start;
        _openAt = delimiter;
        _advances++;
    }

    private void CloseCell(bool endOfLine, int position, Line line)
    {
        CellSpec spec = _format == Format.Psv && _specs.Count > 0 ? _specs.Dequeue() : CellSpec.Single;
        List<Line> pieces = Trim(_buffer);
        if (_format == Format.Csv)
        {
            pieces = Unquote(pieces);
        }

        // An empty cell is on the line that opened it, though a delimiter on a later line can be what closes it.
        if (_format == Format.Psv && pieces.Count == 0 && _openAt >= 0 && _openAt < position &&
            _text.IndexOf('\n', _openAt, position - _openAt) is >= 0 and var lineEnd)
        {
            position = lineEnd > 0 && _text[lineEnd - 1] == '\r' ? lineEnd - 1 : lineEnd;
        }

        _buffer = [];
        _quotes = 0;
        _first = '\0';
        for (int copy = 1; copy <= spec.Repeat; copy++)
        {
            if (copy > 1)
            {
                _repeated += 1 + pieces.Sum(piece => piece.Length);
                if (_repeated > RepeatBudget)
                {
                    break;
                }
            }

            AddCell(spec, pieces, position, line, isCopy: copy > 1);
            int status = RowStatus();
            if (status >= 0 && (_columnCount != -1 || _advances > 0 || (endOfLine && copy == spec.Repeat)))
            {
                CloseRow(drop: status > 0);
            }
        }

        _open = false;
    }

    private void AddCell(CellSpec spec, List<Line> pieces, int position, Line line, bool isCopy)
    {
        if (_row.Count == 0)
        {
            int previous = _rows.Count > 0 ? _rows[^1].Start : -1;
            // A source offset of the row: rows that repeats make of one cell start at the same one.
            _rowStart = _openLine > previous ? _openLine : Math.Max(_openAt, previous);
        }

        while (_covered.GetValueOrDefault(_nextColumn) > _closedRows)
        {
            _nextColumn++;
        }

        int column = _nextColumn;
        _nextColumn = Math.Min(MaxColumns, column + spec.Columns);
        _visits += spec.Columns;
        if (_columnCount == -1)
        {
            for (int added = 0; added < spec.Columns && _columns.Count < MaxColumns; added++)
            {
                _columns.Add(new TableColumn(ColumnAlignment.Left, '\0'));
            }
        }

        if (spec.Rows > 1)
        {
            for (int row = 1; row < spec.Rows; row++)
            {
                _rowSpanned[_closedRows + row] = _rowSpanned.GetValueOrDefault(_closedRows + row) + spec.Columns;
            }

            for (int covered = column; covered < _nextColumn; covered++)
            {
                _covered[covered] = _closedRows + spec.Rows;
            }
        }

        if (column < MaxColumns)
        {
            _row.Add(new TableCellData(column, pieces, spec.Style, position) { IsCopy = isCopy });
        }
    }

    /// <summary>Whether the row is still short (-1), full (0) or has too many cells (1).</summary>
    private int RowStatus() => _columnCount == -1 ? 0 : (_visits + _rowSpanned.GetValueOrDefault(_closedRows)).CompareTo(_columnCount);

    private void CloseRow(bool drop)
    {
        if (!drop)
        {
            _rows.Add(new TableRowData { Start = _rowStart, Cells = _row });
        }

        if (_columnCount == -1)
        {
            _columnCount = Math.Clamp(_visits, 1, MaxColumns);
        }

        _visits = 0;
        _row = [];
        _nextColumn = 0;
        _closedRows++;
    }

    /// <summary>The pieces without the white space at the start of the first and the end of the last.</summary>
    private List<Line> Trim(List<Line> pieces)
    {
        int first = 0;
        int last = pieces.Count - 1;
        Line head = default;
        while (first <= last)
        {
            head = pieces[first];
            while (head.Start < head.End && Chars.IsSpace(_text[head.Start]))
            {
                head = head with { Start = head.Start + 1 };
            }

            if (!head.IsEmpty)
            {
                break;
            }

            first++;
        }

        if (first > last)
        {
            return [];
        }

        pieces[first] = head;
        while (true)
        {
            Line tail = pieces[last];
            while (tail.End > tail.Start && Chars.IsSpace(_text[tail.End - 1]))
            {
                tail = tail with { End = tail.End - 1 };
            }

            if (!tail.IsEmpty)
            {
                pieces[last] = tail;
                return pieces.GetRange(first, last - first + 1);
            }

            last--;
        }
    }

    /// <summary>A CSV cell without its enclosing quotes and with each run of quotes as one.</summary>
    private List<Line> Unquote(List<Line> pieces)
    {
        if (pieces.Count == 0 || !pieces.Any(piece => _text.AsSpan(piece.Start, piece.Length).Contains('"')))
        {
            return pieces;
        }

        Line head = pieces[0];
        Line tail = pieces[^1];
        if (_text[head.Start] == '"' && _text[tail.End - 1] == '"' && (pieces.Count > 1 || head.Length > 1))
        {
            pieces[0] = head with { Start = head.Start + 1 };
            pieces[^1] = pieces[^1] with { End = pieces[^1].End - 1 };
            pieces = Trim(pieces);
        }

        var result = new List<Line>(pieces.Count);
        bool quoted = false;
        foreach (Line piece in pieces)
        {
            int from = piece.Start;
            for (int index = piece.Start; index < piece.End; index++)
            {
                bool quote = _text[index] == '"';
                if (quote && quoted)
                {
                    if (index > from)
                    {
                        result.Add(piece with { Start = from, End = index });
                    }

                    from = index + 1;
                }

                quoted = quote;
            }

            if (piece.End > from)
            {
                result.Add(piece with { Start = from });
            }
        }

        return result;
    }
}
