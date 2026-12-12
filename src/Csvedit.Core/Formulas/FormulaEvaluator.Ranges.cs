namespace Csvedit.Core.Formulas;

public static partial class FormulaEvaluator
{
    private static bool IsFold(string name, int index) => name is "SUM" or "MIN" or "MAX" or "AVERAGE" or "COUNT"
        or "COUNTA" or "COUNTBLANK" or "AND" or "OR" or "CONCAT" || name == "TEXTJOIN" && index >= 2;

    // null continues a fold, a value completes it (including decisive Boolean values and errors).
    private static FormulaValue? Accumulate(string name, Arguments args, FormulaValue value, bool range)
    {
        if (value == FormulaValue.Unavailable) return value;
        if (name is "AND" or "OR")
        {
            var test = Logical(value);
            if (test.Kind == FormulaValueKind.Error) args.Unknown ??= test;
            else if (test.Boolean == (name == "OR")) return test;
            return null;
        }
        if (name is "COUNTA" or "COUNTBLANK")
        {
            if (value.IsEmpty == (name == "COUNTBLANK")) args.Count++;
            return null;
        }
        if (name == "COUNT")
        {
            if (!value.IsEmpty && value.ToNumber().IsNumeric) args.Count++;
            return null;
        }
        if (value.Kind == FormulaValueKind.Error) return value;
        if (name is "CONCAT" or "TEXTJOIN")
        {
            if (name == "TEXTJOIN" && args.Values[1].Boolean && value.IsEmpty) return null;
            var builder = args.Joined ??= new();
            if (name == "TEXTJOIN" && args.Count > 0) builder.Append(args.Values[0].ToText());
            builder.Append(value.ToText());
            args.Count++;
            if (builder.Length > FormulaValue.MaxTextLength) return FormulaValue.ValueError;
            return null;
        }
        if (value.IsEmpty) return null;
        var number = value.ToNumber();
        if (!number.IsNumeric) return range ? null : FormulaValue.ValueError;
        if (name is "MIN" or "MAX")
        {
            var op = name == "MIN" ? FormulaTokenKind.Less : FormulaTokenKind.Greater;
            if (args.Count == 0 || Compare(op, number, args.Total).Boolean) args.Total = number;
        }
        else
        {
            args.Total = FormulaMath.Binary(FormulaTokenKind.Plus, args.Total, number);
            if (!args.Total.IsNumeric) return args.Total;
        }
        args.Count++;
        return null;
    }

    private static FormulaValue Finish(string name, Arguments args) => name switch
    {
        "AND" or "OR" => args.Unknown ?? Bool(name == "AND"),
        "CONCAT" or "TEXTJOIN" => FormulaValue.FromText(args.Joined?.ToString() ?? ""),
        "COUNTA" or "COUNTBLANK" or "COUNT" => FormulaValue.FromInteger(args.Count),
        "SUM" => args.Total,
        _ when args.Count == 0 => FormulaValue.NotAvailable,
        "AVERAGE" => FormulaMath.Binary(FormulaTokenKind.Divide, args.Total, FormulaValue.FromInteger(args.Count)),
        _ => args.Total,
    };

    private static bool ReferenceArgument(string name, int index) =>
        name != "COUNTBLANK" && FormulaFunctions.RequiresReference(name, index) || name == "XLOOKUP" && index == 3;

    private readonly record struct Rect(int Left, int Width, long Top, long Height)
    {
        internal long Length => Width * Height;
    }

    private readonly partial struct Evaluation
    {
        private Rect? Resolve(FormulaNode node)
        {
            if (node is ReferenceNode cell)
            {
                int col = cells.PositionOf(cell.Endpoint.Column);
                return col < 0 ? null : new Rect(col, 1, cell.Endpoint.Row!.Value.Resolve(row), 1);
            }
            if (node is not RangeNode range) return null;
            int x = cells.PositionOf(range.First.Column), y = cells.PositionOf(range.Last.Column);
            if (x < 0 || y < 0) return null;
            long start = range.First.Row?.Resolve(row) ?? 1, end = range.Last.Row?.Resolve(row) ?? cells.RowCount;
            long top = Math.Max(1, Math.Min(start, end));
            long bottom = Math.Min(cells.RowCount, Math.Max(start, end));
            return new Rect(Math.Min(x, y), Math.Abs(x - y) + 1, top, Math.Max(0, bottom - top + 1));
        }

        private FormulaValue At(Rect rect, long index)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ReadCell(cells.View[rect.Left + (int)(index % rect.Width)], rect.Top + index / rect.Width);
        }

        private FormulaValue? FoldRange(string name, Arguments args, RangeNode range)
        {
            if (Resolve(range) is not { } rect) return FormulaValue.ReferenceError;
            // A subtotal would change floating-point rounding. Reuse a sum only for the same incoming value.
            var seed = args.Total;
            int owner = ownColumn is { } id ? cells.PositionOf(id) : -1;
            bool cache = ranges != null && name == "SUM" && range.First.Row?.Absolute != false
                && range.Last.Row?.Absolute != false && (owner < rect.Left || owner >= rect.Left + rect.Width);
            if (cache && ranges!.TryGetValue(range, out var cached) && cached.Seed == seed)
            {
                args.Total = cached.Result;
                return null;
            }
            for (long i = 0; i < rect.Length; i++)
                if (Accumulate(name, args, At(rect, i), true) is { } done) return done;
            if (cache) ranges![range] = (seed, args.Total);
            return null;
        }

        private FormulaValue ReferenceFunction(CallNode call, FormulaValue[] a, Stack<Step> pending)
        {
            string name = call.Name;
            if (a.Length == 0)
                return name == "ROW" ? FormulaValue.FromInteger(row) : ownColumn is { } owner
                    ? FormulaValue.FromInteger(cells.PositionOf(owner) + 1) : FormulaValue.ReferenceError;

            bool lookup = name is "MATCH" or "XLOOKUP";
            if (Resolve(call.Arguments[lookup ? 1 : 0]) is not { } source) return FormulaValue.ReferenceError;
            ColumnId column = cells.View[source.Left];
            switch (name)
            {
                case "ROW": return FormulaValue.FromInteger(source.Top);
                case "COLUMN": return FormulaValue.FromInteger(source.Left + 1);
                case "ROWS": return FormulaValue.FromInteger(source.Height);
                case "COLUMNS": return FormulaValue.FromInteger(source.Width);
                case "COLUMNTYPE":
                    return column == ownColumn ? FormulaValue.ReferenceError : FormulaValue.FromText(cells.ColumnType(column).ToString());
                case "RAW":
                    return column.IsFormula ? FormulaValue.ReferenceError :
                        source.Top < 1 || source.Top > cells.RowCount ? FormulaValue.Blank : cells.Raw(column, (int)source.Top);
                case "INDEX":
                    var x = a.Length == 3 ? a[2] : FormulaValue.FromInteger(1);
                    if (!x.IsNumeric || !a[1].IsNumeric) return FormulaValue.ValueError;
                    long r = (long)a[1].Number, c = (long)x.Number;
                    if (r < 1 || c < 1 || c > source.Width || r > source.Height) return FormulaValue.ReferenceError;
                    return At(source, (r - 1) * source.Width + c - 1);
            }

            Rect target = source;
            if (name == "XLOOKUP" || name == "SUMIF" && a.Length == 3)
            {
                if (Resolve(call.Arguments[2]) is not { } dest) return FormulaValue.ReferenceError;
                if (dest.Width != source.Width || dest.Height != source.Height) return FormulaValue.ValueError;
                target = dest;
            }
            if (lookup && source.Width > 1 && source.Height > 1) return FormulaValue.ValueError;
            var (op, criterion) = lookup ? (FormulaTokenKind.Equal, a[0]) : Criteria(a[1]);
            var total = FormulaValue.FromInteger(0);
            for (long i = 0; i < source.Length; i++)
            {
                var v = At(source, i);
                if (v.Kind == FormulaValueKind.Error) return v;
                if (!Compare(op, v, criterion).Boolean) continue;
                if (name == "MATCH") return FormulaValue.FromInteger(i + 1);
                if (name == "XLOOKUP") return At(target, i);
                if (name == "COUNTIF") total = FormulaValue.FromInteger(total.Integer + 1);
                else
                {
                    var add = a.Length == 3 ? At(target, i) : v;
                    if (add.Kind == FormulaValueKind.Error) return add;
                    if (!add.IsEmpty && add.ToNumber() is { IsNumeric: true } number)
                        total = FormulaMath.Binary(FormulaTokenKind.Plus, total, number);
                    if (!total.IsNumeric) return total;
                }
            }
            if (!lookup) return total;
            if (a.Length != 4) return FormulaValue.NotAvailable;
            pending.Push(new(call.Arguments[3]));
            return default;
        }
    }

    private static (FormulaTokenKind, FormulaValue) Criteria(FormulaValue criterion)
    {
        if (criterion.Kind != FormulaValueKind.Text) return (FormulaTokenKind.Equal, criterion);
        string text = criterion.ToText();
        foreach (var (prefix, op) in CriteriaOperators)
        {
            if (!text.StartsWith(prefix, StringComparison.Ordinal)) continue;
            string operand = text[prefix.Length..];
            var value = FormulaNumber.TryParse(operand, out _) ? FormulaMath.Literal(operand)
                : bool.TryParse(operand, out bool b) ? Bool(b) : FormulaValue.FromText(operand);
            return (op, value);
        }
        return (FormulaTokenKind.Equal, criterion);
    }

    private static readonly (string, FormulaTokenKind)[] CriteriaOperators =
    [
        ("<>", FormulaTokenKind.NotEqual), ("<=", FormulaTokenKind.LessEqual), (">=", FormulaTokenKind.GreaterEqual),
        ("<", FormulaTokenKind.Less), (">", FormulaTokenKind.Greater), ("=", FormulaTokenKind.Equal),
    ];
}
