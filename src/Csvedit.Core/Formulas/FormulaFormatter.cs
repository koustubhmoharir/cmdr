using System.Globalization;
using System.Text;

namespace Csvedit.Core.Formulas;

/// <summary>A formula's A1 text and the data row used to show its relative references.</summary>
/// <param name="Text">The formula text.</param>
/// <param name="Row">The row the text is shown as.</param>
public readonly record struct FormulaDisplay(string Text, int Row);

/// <summary>Displays a bound formula in the current view.</summary>
public static class FormulaFormatter
{
    /// <summary>
    /// Formats with uppercase names and no whitespace outside strings.
    /// It preserves explicit parentheses, range endpoint order, dollar markers
    /// and numeric literal spelling. Row numbers are written without leading zeros.
    /// It moves the display row down just far enough for all surviving relative references to have positive rows.
    /// The display row always fits in an int. A relative reference can resolve past int.MaxValue, in which case
    /// the formatter writes the full resolved number and the parser refuses that text.
    /// </summary>
    public static FormulaDisplay Format(Formula formula, IReadOnlyList<ColumnId> view, int row)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(row, 1);
        var writer = new Writer(view);
        // A negative offset comes from subtracting two positive int rows, so its first usable row fits in an int.
        int displayRow = (int)Math.Max(row, writer.FirstRow(formula.Root));
        writer.Write(formula.Root, displayRow);
        return new(writer.Text, displayRow);
    }

    /// <summary>Finds view positions and writes the expression to a single buffer.</summary>
    private sealed class Writer(IReadOnlyList<ColumnId> view)
    {
        /// <summary>The formula text being built, starting with the leading equals sign.</summary>
        private readonly StringBuilder _text = new("=");

        /// <summary>The written formula.</summary>
        internal string Text => _text.ToString();

        /// <summary>Finds the first display row allowed by the relative references that still exist.</summary>
        internal long FirstRow(FormulaNode root)
        {
            long firstRow = 1;
            var pending = new Stack<FormulaNode>();
            pending.Push(root);
            while (pending.TryPop(out FormulaNode? node))
            {
                long minimum = node switch
                {
                    ReferenceNode reference when reference.Endpoint.Column.PositionIn(view) >= 0 => FirstEndpointRow(reference.Endpoint),
                    RangeNode range when range.First.Column.PositionIn(view) >= 0 && range.Last.Column.PositionIn(view) >= 0
                        => Math.Max(FirstEndpointRow(range.First), FirstEndpointRow(range.Last)),
                    _ => 1,
                };
                firstRow = Math.Max(firstRow, minimum);
                node.PushChildren(pending);
            }

            return firstRow;
        }

        /// <summary>Finds the first display row where an endpoint can be written with a positive row number.</summary>
        private static long FirstEndpointRow(FormulaEndpoint endpoint) =>
            endpoint.Row is { AlwaysAbove: true } address ? 1 - address.Value : 1;

        /// <summary>Writes an expression in canonical A1 form.</summary>
        internal void Write(FormulaNode node, int row)
        {
            var pending = new Stack<(FormulaNode? Node, string? Punctuation)>();
            pending.Push((node, default));
            while (pending.TryPop(out var item))
            {
                if (item.Node is { } expression)
                {
                    WriteNode(expression, row, pending);
                }
                else
                {
                    _text.Append(item.Punctuation);
                }
            }
        }

        /// <summary>Writes the start of a node and schedules its remaining nodes and punctuation.</summary>
        private void WriteNode(FormulaNode node, int row, Stack<(FormulaNode?, string?)> pending)
        {
            switch (node)
            {
                case LiteralNode literal when literal.Value.Kind == FormulaValueKind.Text:
                    _text.Append('"').Append(literal.Value.ToText().Replace("\"", "\"\"")).Append('"');
                    break;
                case LiteralNode literal:
                    _text.Append(literal.NumberText ?? literal.Value.ToText());
                    break;
                case ReferenceNode reference:
                    int position = reference.Endpoint.Column.PositionIn(view);
                    if (position < 0)
                    {
                        WriteBrokenReference();
                    }
                    else
                    {
                        WriteEndpoint(reference.Endpoint, position, row);
                    }

                    break;
                case RangeNode range:
                    int first = range.First.Column.PositionIn(view);
                    int last = range.Last.Column.PositionIn(view);
                    if (first < 0 || last < 0)
                    {
                        WriteBrokenReference();
                    }
                    else
                    {
                        WriteEndpoint(range.First, first, row);
                        _text.Append(':');
                        WriteEndpoint(range.Last, last, row);
                    }

                    break;
                case GroupNode group:
                    _text.Append('(');
                    pending.Push((null, ")"));
                    pending.Push((group.Inner, default));
                    break;
                case UnaryNode unary:
                    if (unary.Operator == FormulaTokenKind.Percent)
                    {
                        pending.Push((null, "%"));
                        pending.Push((unary.Operand, default));
                    }
                    else
                    {
                        _text.Append(Symbol(unary.Operator));
                        pending.Push((unary.Operand, default));
                    }
                    break;
                case BinaryNode binary:
                    pending.Push((binary.Right, default));
                    pending.Push((null, Symbol(binary.Operator)));
                    pending.Push((binary.Left, default));
                    break;
                case CallNode call:
                    _text.Append(call.Name).Append('(');
                    pending.Push((null, ")"));
                    for (int index = call.Arguments.Length - 1; index >= 0; index--)
                    {
                        pending.Push((call.Arguments[index], default));
                        if (index > 0)
                        {
                            pending.Push((null, ","));
                        }
                    }

                    break;
            }
        }

        /// <summary>Writes a broken reference in place of a missing cell or range.</summary>
        private void WriteBrokenReference() => _text.Append(FormulaValue.ReferenceError.ToText());

        /// <summary>Writes an endpoint using the current view position and the chosen display row.</summary>
        private void WriteEndpoint(FormulaEndpoint endpoint, int position, int row)
        {
            if (endpoint.AbsoluteColumn)
            {
                _text.Append('$');
            }

            Span<char> letters = stackalloc char[7];
            int start = letters.Length;
            for (long column = (long)position + 1; column > 0; column = (column - 1) / 26)
            {
                letters[--start] = (char)('A' + (column - 1) % 26);
            }

            _text.Append(letters[start..]);
            if (endpoint.Row is { } address)
            {
                if (address.Absolute)
                {
                    _text.Append('$');
                }

                _text.Append(address.Resolve(row).ToString(CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Returns the character for an operator used in the expression tree.</summary>
        private static string Symbol(FormulaTokenKind kind) => kind switch
        {
            FormulaTokenKind.Plus => "+",
            FormulaTokenKind.Minus => "-",
            FormulaTokenKind.Multiply => "*",
            FormulaTokenKind.Divide => "/",
            FormulaTokenKind.Power => "^",
            FormulaTokenKind.Concat => "&",
            FormulaTokenKind.Equal => "=",
            FormulaTokenKind.NotEqual => "<>",
            FormulaTokenKind.Less => "<",
            FormulaTokenKind.LessEqual => "<=",
            FormulaTokenKind.Greater => ">",
            FormulaTokenKind.GreaterEqual => ">=",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }
}
