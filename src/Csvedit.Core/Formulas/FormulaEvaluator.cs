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
}

/// <summary>Evaluates a bound formula against a cell source.</summary>
public static class FormulaEvaluator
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

    /// <summary>A node to evaluate or resume after evaluating one of its operands.</summary>
    /// <param name="Node">The node being evaluated.</param>
    /// <param name="Stage">Zero to start, or the operand position to resume after.</param>
    /// <param name="Saved">The left operand, running total or text argument.</param>
    /// <param name="Start">The truncated start position for MID.</param>
    private readonly record struct Step(FormulaNode Node, int Stage = 0, FormulaValue Saved = default, double Start = 0);

    /// <summary>Reusable evaluation storage for one job, with a range cache scoped to the current formula.</summary>
    internal sealed class Workspace
    {
        private readonly Stack<Step> _pending = new();
        private readonly Dictionary<RangeNode, (long Seed, FormulaValue Result)>? _ranges;
        private Formula? _formula;

        /// <summary>Creates scratch storage with optional memoization for fixed ranges.</summary>
        internal Workspace(bool cacheInvariantRanges)
        {
            if (cacheInvariantRanges) _ranges = new(ReferenceEqualityComparer.Instance);
        }

        /// <summary>Evaluates a cell and releases references in the stack even when evaluation exits early.</summary>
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
            finally
            {
                _pending.Clear();
            }
        }
    }

    /// <summary>The context for evaluating one formula cell.</summary>
    private readonly struct Evaluation(
        ColumnId? ownColumn, int row, IFormulaCells cells, CancellationToken cancellationToken,
        Dictionary<RangeNode, (long Seed, FormulaValue Result)>? ranges)
    {
        /// <summary>Evaluates one scalar expression without using the call stack for expression nesting.</summary>
        internal FormulaValue ValueOf(FormulaNode root, Stack<Step> pending)
        {
            pending.Push(new(root));
            FormulaValue value = FormulaValue.Blank;
            while (pending.TryPop(out Step step))
            {
                if (step.Stage == 0)
                {
                    value = StartNode(step.Node, pending);
                }
                else
                {
                    value = step.Node switch
                    {
                        UnaryNode unary => EvaluateUnary(unary, value),
                        BinaryNode binary => EvaluateBinary(binary, step, value, pending),
                        CallNode call when call.Name == "SUM" => ContinueSum(call, step.Stage, Add(step.Saved, value.ToNumber()), pending),
                        CallNode call => TextFunction(call, step, value, pending),
                        _ => throw new InvalidOperationException("The formula step cannot be resumed."),
                    };
                }

                if (value.Kind == FormulaValueKind.Error)
                {
                    return value;
                }
            }

            return value;
        }

        /// <summary>Reads a leaf or schedules the first operand of an expression.</summary>
        private FormulaValue StartNode(FormulaNode node, Stack<Step> pending)
        {
            switch (node)
            {
                case LiteralNode literal:
                    return literal.Value;
                case ReferenceNode reference:
                    return ReadReference(reference.Endpoint);
                case GroupNode group:
                    pending.Push(new(group.Inner));
                    break;
                case UnaryNode unary:
                    pending.Push(new(unary, 1));
                    pending.Push(new(unary.Operand));
                    break;
                case BinaryNode binary:
                    pending.Push(new(binary, 1));
                    pending.Push(new(binary.Left));
                    break;
                case CallNode call when call.Name == "SUM":
                    return ContinueSum(call, 0, FormulaValue.FromNumber(0), pending);
                case CallNode call:
                    pending.Push(new(call, 1));
                    pending.Push(new(call.Arguments[0]));
                    break;
                default:
                    throw new InvalidOperationException("A range requires SUM.");
            }

            return FormulaValue.Blank;
        }

        /// <summary>Reads a single cell or returns #REF! when the column no longer exists.</summary>
        private FormulaValue ReadReference(FormulaEndpoint endpoint) => cells.PositionOf(endpoint.Column) < 0
            ? FormulaValue.ReferenceError
            : ReadCell(endpoint.Column, endpoint.Row!.Value.Resolve(row));

        /// <summary>Reads an in-bounds cell. The owner's current and future rows are blank.</summary>
        private FormulaValue ReadCell(ColumnId column, long target) =>
            target < 1 || target > cells.RowCount ? FormulaValue.Blank : ReadCell(column, (int)target);

        /// <summary>Reads a known data row unless it reaches the owner's current or future rows.</summary>
        private FormulaValue ReadCell(ColumnId column, int target) =>
            column == ownColumn && target >= row
                ? FormulaValue.Blank
                : cells.Cell(column, target);

        /// <summary>Evaluates a sign after converting the operand to a number.</summary>
        private static FormulaValue EvaluateUnary(UnaryNode node, FormulaValue operand)
        {
            FormulaValue value = operand.ToNumber();
            return node.Operator == FormulaTokenKind.Minus && value.Kind != FormulaValueKind.Error
                ? FormulaValue.FromNumber(-value.Number)
                : value;
        }

        /// <summary>Evaluates and coerces the left operand before evaluating the right operand.</summary>
        private static FormulaValue EvaluateBinary(BinaryNode node, Step step, FormulaValue operand, Stack<Step> pending)
        {
            bool concat = node.Operator == FormulaTokenKind.Concat;
            FormulaValue value = concat ? operand : operand.ToNumber();
            if (value.Kind == FormulaValueKind.Error)
            {
                return value;
            }

            if (step.Stage == 1)
            {
                pending.Push(new(node, 2, value));
                pending.Push(new(node.Right));
                return FormulaValue.Blank;
            }

            return concat
                ? Concatenate(step.Saved.ToText(), value.ToText())
                : Arithmetic(node.Operator, step.Saved.Number, value.Number);
        }

        /// <summary>Concatenates two strings within the text length limit.</summary>
        private static FormulaValue Concatenate(string left, string right) => left.Length > FormulaValue.MaxTextLength - right.Length
            ? FormulaValue.ValueError
            : FormulaValue.FromText(left + right);

        /// <summary>Performs numeric arithmetic with formula errors for zero division and non-finite results.</summary>
        private static FormulaValue Arithmetic(FormulaTokenKind op, double left, double right) => op switch
        {
            FormulaTokenKind.Plus => FormulaValue.FromNumber(left + right),
            FormulaTokenKind.Minus => FormulaValue.FromNumber(left - right),
            FormulaTokenKind.Multiply => FormulaValue.FromNumber(left * right),
            FormulaTokenKind.Divide when right == 0 => FormulaValue.DivideByZero,
            FormulaTokenKind.Divide => FormulaValue.FromNumber(left / right),
            FormulaTokenKind.Power => FormulaValue.FromNumber(Math.Pow(left, right)),
            _ => throw new ArgumentOutOfRangeException(nameof(op)),
        };

        /// <summary>Evaluates LEN, LEFT, RIGHT and MID, coercing each argument in order.</summary>
        private static FormulaValue TextFunction(CallNode call, Step step, FormulaValue operand, Stack<Step> pending)
        {
            if (step.Stage == 1)
            {
                if (call.Name == "LEN")
                {
                    return FormulaValue.FromNumber(operand.ToText().Length);
                }

                if (call.Arguments.Length == 1)
                {
                    return LeftOrRight(call.Name, operand.ToText(), 1);
                }

                pending.Push(new(call, 2, operand));
                pending.Push(new(call.Arguments[1]));
                return FormulaValue.Blank;
            }

            FormulaValue number = operand.ToNumber();
            if (number.Kind == FormulaValueKind.Error)
            {
                return number;
            }

            double argument = Math.Truncate(number.Number);
            if (step.Stage == 3)
            {
                string text = step.Saved.ToText();
                return Slice(text, Math.Min(step.Start - 1, text.Length), argument);
            }

            if (call.Name != "MID")
            {
                return LeftOrRight(call.Name, step.Saved.ToText(), argument);
            }

            if (argument < 1)
            {
                return FormulaValue.ValueError;
            }

            pending.Push(new(call, 3, step.Saved, argument));
            pending.Push(new(call.Arguments[2]));
            return FormulaValue.Blank;
        }

        /// <summary>Takes the requested number of code units from the indicated end of the text.</summary>
        private static FormulaValue LeftOrRight(string name, string text, double count) =>
            Slice(text, name == "RIGHT" ? Math.Max(0, text.Length - count) : 0, count);

        /// <summary>Returns a substring in UTF-16 code units, dropping any half pair left at a cut.</summary>
        private static FormulaValue Slice(string text, double start, double count)
        {
            if (count < 0)
            {
                return FormulaValue.ValueError;
            }

            int first = (int)start;
            int end = first + (int)Math.Min(count, text.Length - first);
            if (first < end && SplitsPair(text, first))
            {
                first++;
            }

            if (first < end && SplitsPair(text, end))
            {
                end--;
            }

            return FormulaValue.FromText(text[first..end]);
        }

        /// <summary>Checks whether the boundary is between the two halves of a surrogate pair.</summary>
        private static bool SplitsPair(string text, int index) =>
            index > 0 && index < text.Length && char.IsHighSurrogate(text[index - 1]) && char.IsLowSurrogate(text[index]);

        /// <summary>Adds the arguments from left to right, returning the first error.</summary>
        private FormulaValue ContinueSum(CallNode call, int index, FormulaValue total, Stack<Step> pending)
        {
            for (; index < call.Arguments.Length && total.Kind != FormulaValueKind.Error; index++)
            {
                FormulaNode argument = call.Arguments[index];
                if (argument is not RangeNode range)
                {
                    pending.Push(new(call, index + 1, total));
                    pending.Push(new(argument));
                    return FormulaValue.Blank;
                }

                total = SumRange(range, total);
            }

            return total;
        }

        /// <summary>
        /// Adds cells sequentially in row-major view order: the top row first and each row from left to right.
        /// Skips non-numeric text and propagates the first cell or addition error.
        /// </summary>
        private FormulaValue SumRange(RangeNode range, FormulaValue total)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<ColumnId> view = cells.View;
            int firstColumn = cells.PositionOf(range.First.Column);
            int lastColumn = cells.PositionOf(range.Last.Column);
            if (firstColumn < 0 || lastColumn < 0)
            {
                return FormulaValue.ReferenceError;
            }

            long firstRow = range.First.Row?.Resolve(row) ?? 1;
            long lastRow = range.Last.Row?.Resolve(row) ?? cells.RowCount;
            int left = Math.Min(firstColumn, lastColumn);
            int right = Math.Max(firstColumn, lastColumn);
            long top = Math.Max(1, Math.Min(firstRow, lastRow));
            long bottom = Math.Min(cells.RowCount, Math.Max(firstRow, lastRow));
            if (top > bottom) return total;

            if (ranges is not null && IsInvariant(range, left, right))
            {
                // A subtotal added afterward can round differently or mask an earlier overflow.
                long seed = BitConverter.DoubleToInt64Bits(total.Number);
                if (ranges.TryGetValue(range, out var cached))
                {
                    if (cached.Seed == seed) return cached.Result;
                }
                else
                {
                    FormulaValue result = SumCells(total, view, left, right, top, bottom);
                    ranges.Add(range, (seed, result));
                    return result;
                }
            }

            return SumCells(total, view, left, right, top, bottom);
        }

        /// <summary>Checks for a fixed rectangle that excludes the formula's column.</summary>
        private bool IsInvariant(RangeNode range, int left, int right)
        {
            bool fixedRows = (range.First.Row is null && range.Last.Row is null)
                || (range.First.Row is { Absolute: true } && range.Last.Row is { Absolute: true });
            if (!fixedRows || ownColumn is not { } owner) return fixedRows;

            int position = cells.PositionOf(owner);
            return position < left || position > right;
        }

        /// <summary>Walks a resolved rectangle with the incoming running total.</summary>
        private FormulaValue SumCells(FormulaValue total, IReadOnlyList<ColumnId> view, int left, int right, long top, long bottom)
        {
            for (long target = top; target <= bottom; target++)
            {
                for (int column = left; column <= right; column++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    FormulaValue cell = ReadCell(view[column], (int)target);
                    FormulaValue number = cell.ToNumber();
                    if (cell.Kind == FormulaValueKind.Text && number.Kind == FormulaValueKind.Error)
                    {
                        continue;
                    }

                    total = Add(total, number);
                    if (total.Kind == FormulaValueKind.Error)
                    {
                        return total;
                    }
                }
            }

            return total;
        }

        /// <summary>Adds a converted value to a finite running total, propagating errors.</summary>
        private static FormulaValue Add(FormulaValue total, FormulaValue value) => value.Kind == FormulaValueKind.Error
            ? value
            : FormulaValue.FromNumber(total.Number + value.Number);
    }
}
