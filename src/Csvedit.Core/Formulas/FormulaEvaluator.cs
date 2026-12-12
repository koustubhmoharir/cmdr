namespace Csvedit.Core.Formulas;

/// <summary>The current view and data cells available to the formula evaluator.</summary>
public interface IFormulaCells
{
    /// <summary>The displayed column identities, in order.</summary>
    IReadOnlyList<ColumnId> View { get; }

    /// <summary>The number of data rows.</summary>
    int RowCount { get; }

    /// <summary>
    /// Returns the zero-based view position, or -1 for a column absent from the view.
    /// Implementations should answer in constant time, for example from a dictionary built once per view.
    /// </summary>
    int PositionOf(ColumnId column);

    /// <summary>
    /// Reads a cell on a one-based row within the data. The caller supplies blank for empty or missing fields
    /// and supplies #VALUE! for a truncated file cell.
    /// </summary>
    FormulaValue Cell(ColumnId column, int row);

    /// <summary>Unconverted file text.</summary>
    FormulaValue Raw(ColumnId column, int row) => Cell(column, row);

    /// <summary>Effective classification of the column, independent of the current row.</summary>
    CsvColumnType ColumnType(ColumnId column) => CsvColumnType.Text;

    /// <summary>One clock reading shared by all evaluations of the calculation.</summary>
    DateTimeOffset Now => DateTimeOffset.Now;
}

/// <summary>Evaluates a bound formula against a cell source.</summary>
public static partial class FormulaEvaluator
{
    /// <summary>
    /// Evaluates the formula on the given one-based data row. Rows outside the data read as blank without
    /// calling the cell source. A reference to the owner at or below the current row also reads as blank.
    /// </summary>
    public static FormulaValue Evaluate(Formula formula, int row, IFormulaCells cells, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(row, 1);
        cancellationToken.ThrowIfCancellationRequested();
        return new Evaluation(formula.OwnColumn, row, cells, cancellationToken, ranges: null)
            .ValueOf(formula.Root, new Stack<Step>());
    }

    // All continuations live on this stack, including lazy branches. Even a maximum-length
    // chain of nested functions does not consume the process call stack.
    private readonly record struct Step(FormulaNode Node, int Stage = 0, FormulaValue Saved = default, Arguments? Args = null);

    private sealed class Arguments(int length)
    {
        internal readonly FormulaValue[] Values = new FormulaValue[length];
        internal FormulaValue Total = FormulaValue.FromInteger(0);
        internal long Count;
        internal FormulaValue? Unknown;
        internal System.Text.StringBuilder? Joined;
    }

    private sealed class RangeCache() : Dictionary<RangeNode, (FormulaValue Seed, FormulaValue Result)>(ReferenceEqualityComparer.Instance);

    internal sealed class Workspace(bool cacheInvariantRanges)
    {
        private readonly Stack<Step> _pending = new();
        private readonly RangeCache? _ranges = cacheInvariantRanges ? new() : null;
        private Formula? _formula;

        internal FormulaValue Evaluate(Formula formula, int row, IFormulaCells cells, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (_formula != formula)
            {
                _ranges?.Clear();
                _formula = formula;
            }
            try
            {
                return new Evaluation(formula.OwnColumn, row, cells, cancellation, _ranges).ValueOf(formula.Root, _pending);
            }
            finally { _pending.Clear(); }
        }
    }

    private readonly partial struct Evaluation(ColumnId? ownColumn, int row, IFormulaCells cells,
        CancellationToken cancellationToken, RangeCache? ranges)
    {
        private readonly DateTimeOffset _now = cells.Now;

        internal FormulaValue ValueOf(FormulaNode root, Stack<Step> pending)
        {
            pending.Push(new(root));
            FormulaValue value = default;
            while (pending.TryPop(out Step step))
            {
                switch (step.Node)
                {
                    case LiteralNode literal:
                        value = literal.Value;
                        break;
                    case ReferenceNode reference:
                        value = ReadReference(reference.Endpoint);
                        break;
                    case GroupNode group:
                        pending.Push(new(group.Inner));
                        break;
                    case UnaryNode unary when step.Stage == 0:
                        pending.Push(new(unary, 1));
                        pending.Push(new(unary.Operand));
                        break;
                    case UnaryNode unary:
                        value = Unary(unary.Operator, value);
                        break;
                    case BinaryNode binary when step.Stage == 0:
                        pending.Push(new(binary, 1));
                        pending.Push(new(binary.Left));
                        break;
                    case BinaryNode binary when step.Stage == 1:
                        if (value.Kind == FormulaValueKind.Error) break;
                        if (IsArithmetic(binary.Operator) && !IsTemporal(value))
                            value = Numeric(value);
                        if (value.Kind == FormulaValueKind.Error) break;
                        pending.Push(new(binary, 2, value));
                        pending.Push(new(binary.Right));
                        break;
                    case BinaryNode binary:
                        value = Binary(binary.Operator, step.Saved, value);
                        break;
                    case CallNode call:
                        value = Call(call, step.Stage, step.Args ?? new Arguments(call.Arguments.Length), value, pending);
                        break;
                    default:
                        return FormulaValue.ReferenceError;
                }

                // A pending read is an engine state. No formula, including IFERROR, may observe it.
                if (value == FormulaValue.Unavailable) return value;
            }
            return value;
        }

        private FormulaValue ReadReference(FormulaEndpoint endpoint) => cells.PositionOf(endpoint.Column) < 0
            ? FormulaValue.ReferenceError : ReadCell(endpoint.Column, endpoint.Row!.Value.Resolve(row));

        private FormulaValue ReadCell(ColumnId column, long target) =>
            target < 1 || target > cells.RowCount || column == ownColumn && target >= row
                ? FormulaValue.Blank : cells.Cell(column, (int)target);

        private static FormulaValue Schedule(CallNode call, int index, Arguments args, Stack<Step> pending)
        {
            pending.Push(new(call, index + 1, Args: args));
            pending.Push(new(call.Arguments[index]));
            return default;
        }

        // Stage n resumes after scalar argument n-1. Ranges are streamed in place and never materialized.
        private FormulaValue Call(CallNode call, int stage, Arguments args, FormulaValue value, Stack<Step> pending)
        {
            string name = call.Name;
            int length = call.Arguments.Length;
            var a = args.Values;
            if (stage != 0)
            {
                int index = stage - 1;
                a[index] = value;
                bool error = value.Kind == FormulaValueKind.Error;
                switch (name)
                {
                    case "IF":
                    case "IFS":
                        var condition = Logical(value);
                        if (condition.Kind == FormulaValueKind.Error) return condition;
                        if (condition.Boolean || name == "IF")
                        {
                            pending.Push(new(call.Arguments[condition.Boolean ? stage : 2]));
                            return default;
                        }
                        if (++stage == length) return FormulaValue.NotAvailable;
                        break;
                    case "IFERROR":
                    case "IFNA":
                        if (!error || stage == length || name == "IFNA" && value != FormulaValue.NotAvailable) return value;
                        break;
                    case "COALESCE":
                        if (!value.IsEmpty) return value;
                        if (stage == length) return FormulaValue.NotAvailable;
                        break;
                    case "TYPE": return FormulaValue.FromText(value.Kind.ToString());
                    case "ISERROR": return Bool(error);
                    case "ISNOTERROR": return Bool(!error);
                    case "ISNA": return Bool(value == FormulaValue.NotAvailable);
                    case "ISBLANK": return Bool(value.IsEmpty);
                    case "ISNUMBER": return Bool(value.IsNumeric);
                    case "ISINTEGER": return Bool(value.Kind == FormulaValueKind.Integer);
                    case "ISDECIMAL": return Bool(value.Kind == FormulaValueKind.Decimal);
                    case "ISLOGICAL": return Bool(value.Kind == FormulaValueKind.Boolean);
                    case "ISTEXT": return Bool(value.Kind == FormulaValueKind.Text);
                    case "ISDATE": return Bool(value.Kind == FormulaValueKind.Date);
                    case "ISDATETIME": return Bool(value.Kind == FormulaValueKind.DateTime);
                    case "NOT":
                        var logical = Logical(value);
                        return logical.Kind == FormulaValueKind.Error ? logical : Bool(!logical.Boolean);
                    default:
                        if (IsFold(name, index))
                        {
                            if (Accumulate(name, args, value, false) is { } result) return result;
                        }
                        else if (error) return value;
                        else if (name == "TEXTJOIN" && index == 1)
                        {
                            a[1] = Logical(value);
                            if (a[1].Kind == FormulaValueKind.Error) return a[1];
                        }
                        else if (name == "MID" && index == 1 && value.ToNumber().Number < 1)
                            return FormulaValue.ValueError;
                        break;
                }
            }

            for (; stage < length; stage++)
            {
                if (ReferenceArgument(name, stage)) continue;
                if (call.Arguments[stage] is RangeNode range)
                {
                    if (FoldRange(name, args, range) is { } result) return result;
                }
                else return Schedule(call, stage, args, pending);
            }
            if (IsFold(name, length - 1)) return Finish(name, args);
            return name switch
            {
                "NA" => FormulaValue.NotAvailable,
                "ROW" or "COLUMN" or "RAW" or "COLUMNTYPE" or "ROWS" or "COLUMNS" or "INDEX" or "MATCH" or "XLOOKUP"
                    or "SUMIF" or "COUNTIF" => ReferenceFunction(call, a, pending),
                "DATE" or "DATETIME" or "PARSEDATE" or "PARSEDATETIME" or "TODAY" or "NOW" or "UTCNOW" or "YEAR"
                    or "MONTH" or "DAY" or "HOUR" or "MINUTE" or "SECOND" or "WEEKDAY" or "DAYOFYEAR" or "DATEONLY"
                    or "EDATE" or "EOMONTH" or "HASOFFSET" or "OFFSETMINUTES" or "WITHOFFSET" or "CONVERTOFFSET"
                    or "UTC" or "REMOVEOFFSET" or "TEXT" => FormulaTemporal.Invoke(name, a, _now),
                "LEN" or "LEFT" or "RIGHT" or "MID" or "UPPER" or "LOWER" or "PROPER" or "TRIM" or "LTRIM" or "RTRIM"
                    or "CLEAN" or "EXACT" or "FIND" or "SEARCH" or "SUBSTITUTE" or "REPLACE" or "REPT" or "TEXTBEFORE"
                    or "TEXTAFTER" or "SPLIT" or "STARTSWITH" or "ENDSWITH" or "CONTAINS" => FormulaText.Invoke(name, a),
                _ => FormulaMath.Invoke(name, a),
            };
        }
    }

    private static FormulaValue Bool(bool value) => FormulaValue.FromBoolean(value);
    private static bool IsTemporal(FormulaValue v) => v.Kind is FormulaValueKind.Date or FormulaValueKind.DateTime;
    private static bool IsArithmetic(FormulaTokenKind op) => op is FormulaTokenKind.Plus or FormulaTokenKind.Minus
        or FormulaTokenKind.Multiply or FormulaTokenKind.Divide or FormulaTokenKind.Power;

    internal static FormulaValue Logical(FormulaValue v)
    {
        if (v.Kind is FormulaValueKind.Error or FormulaValueKind.Boolean) return v;
        if (v.IsNumeric) return Bool(v.Number != 0);
        if (v.IsEmpty) return Bool(false);
        return bool.TryParse(v.ToText().Trim(), out bool b) ? Bool(b) : FormulaValue.ValueError;
    }

    private static FormulaValue Numeric(FormulaValue v) => v.Kind == FormulaValueKind.Boolean
        ? FormulaValue.FromInteger(v.Boolean ? 1 : 0) : v.IsEmpty ? FormulaValue.FromInteger(0) : v.ToNumber();

    private static FormulaValue Unary(FormulaTokenKind op, FormulaValue v)
    {
        var n = Numeric(v);
        if (n.Kind == FormulaValueKind.Error || op == FormulaTokenKind.Plus) return n;
        return op == FormulaTokenKind.Percent
            ? FormulaMath.Binary(FormulaTokenKind.Divide, n, FormulaValue.FromInteger(100))
            : FormulaMath.Binary(FormulaTokenKind.Minus, FormulaValue.FromInteger(0), n);
    }

    private static FormulaValue Binary(FormulaTokenKind op, FormulaValue x, FormulaValue y)
    {
        if (y.Kind == FormulaValueKind.Error) return y;
        if (op == FormulaTokenKind.Concat) return FormulaValue.FromText(x.ToText() + y.ToText());
        if (!IsArithmetic(op)) return Compare(op, x, y);
        if (IsTemporal(x) || IsTemporal(y)) return FormulaTemporal.Binary(op, x, y);
        y = Numeric(y);
        return y.Kind == FormulaValueKind.Error ? y : FormulaMath.Binary(op, x, y);
    }

    private static FormulaValue Compare(FormulaTokenKind op, FormulaValue x, FormulaValue y)
    {
        int order;
        if (x.IsNumeric && y.IsNumeric)
        {
            static decimal Exact(FormulaValue v) => v.Kind == FormulaValueKind.Integer ? v.Integer : v.Decimal;
            order = x.Kind == FormulaValueKind.Number || y.Kind == FormulaValueKind.Number
                ? x.Number.CompareTo(y.Number) : Exact(x).CompareTo(Exact(y));
        }
        else if (IsTemporal(x) && IsTemporal(y))
        {
            if (x.Offset.HasValue != y.Offset.HasValue) return FormulaValue.ValueError;
            order = (x.Temporal.Ticks - x.Offset.GetValueOrDefault().Ticks)
                .CompareTo(y.Temporal.Ticks - y.Offset.GetValueOrDefault().Ticks);
        }
        else if (x.Kind != y.Kind)
        {
            return op is FormulaTokenKind.Equal or FormulaTokenKind.NotEqual ? Bool(op == FormulaTokenKind.NotEqual) : FormulaValue.ValueError;
        }
        else order = string.Compare(x.ToText(), y.ToText(), StringComparison.OrdinalIgnoreCase);
        return Bool(op switch
        {
            FormulaTokenKind.Equal => order == 0,
            FormulaTokenKind.NotEqual => order != 0,
            FormulaTokenKind.Less => order < 0,
            FormulaTokenKind.LessEqual => order <= 0,
            FormulaTokenKind.Greater => order > 0,
            FormulaTokenKind.GreaterEqual => order >= 0,
            _ => throw new ArgumentOutOfRangeException(nameof(op)),
        });
    }
}
