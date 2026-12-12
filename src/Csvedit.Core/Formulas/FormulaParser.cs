using System.Collections.Immutable;

namespace Csvedit.Core.Formulas;

/// <summary>The result of binding formula text, with a refusal when parsing fails.</summary>
/// <param name="Formula">The bound formula on success.</param>
/// <param name="Message">The refusal message, or null on success.</param>
/// <param name="Position">The zero-based UTF-16 position of the problem, or null on success.</param>
public readonly record struct FormulaParseResult(Formula? Formula, string? Message, int? Position);

/// <summary>Parses the formula language and binds references to the entry view.</summary>
public static class FormulaParser
{
    /// <summary>The maximum formula length in UTF-16 code units, including the leading equals sign.</summary>
    public const int MaxLength = 8_192;

    /// <summary>Parses text entered on a one-based data row, checking the ordering rule against the owner's view position.</summary>
    public static FormulaParseResult Parse(string text, IReadOnlyList<ColumnId> view, ColumnId ownColumn, int row)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentOutOfRangeException.ThrowIfLessThan(row, 1);
        if (text.Length > MaxLength)
        {
            return new(null, "A formula can contain at most 8,192 characters.", MaxLength);
        }

        if (text.Length == 0 || text[0] != '=')
        {
            return new(null, "Start a formula with =.", 0);
        }

        int ownPosition = ownColumn.PositionIn(view);
        if (ownPosition < 0)
        {
            return new(null, "The formula column is outside this view.", 0);
        }

        try
        {
            return new(new Formula(ownColumn, new Parser(text, view, ownPosition, row).Read(), text.Length), null, null);
        }
        catch (Refusal refusal)
        {
            return new(null, refusal.Message, refusal.Position);
        }
    }

    /// <summary>Reports a refusal from inside the parser.</summary>
    private sealed class Refusal(string message, int position) : Exception(message)
    {
        /// <summary>The zero-based position of the problem token.</summary>
        internal int Position { get; } = position;
    }

    /// <summary>The token reader and binding context for a single parse.</summary>
    private sealed class Parser(string text, IReadOnlyList<ColumnId> view, int ownPosition, int row)
    {
        /// <summary>The scanner for the formula text.</summary>
        private readonly FormulaLexer _lexer = new(text);

        /// <summary>The first unconsumed token.</summary>
        private FormulaToken _current;

        /// <summary>Reads the expression after the leading equals sign and requires the end of input.</summary>
        internal FormulaNode Read()
        {
            _lexer.Next();
            _current = _lexer.Next();
            var parents = new Stack<Frame>();
            var frame = new Frame();
            while (true)
            {
                FormulaToken token = _current;
                if (frame.NeedsOperand && !(token.Kind == FormulaTokenKind.Close && frame.IsEmptyCall))
                {
                    Take();
                    switch (token.Kind)
                    {
                        case FormulaTokenKind.Plus or FormulaTokenKind.Minus:
                            frame.Operators.Push((token.Kind, true));
                            break;
                        case FormulaTokenKind.Open:
                            parents.Push(frame);
                            frame = new Frame();
                            break;
                        case FormulaTokenKind.Word when _current.Kind == FormulaTokenKind.Open:
                            string name = Slice(token).ToString().ToUpperInvariant();
                            if (!FormulaFunctions.TryGet(name, out var signature))
                                throw Problem(token, "Unknown function");
                            Take();
                            parents.Push(frame);
                            frame = new Frame(name, token.Position, signature);
                            break;
                        default:
                            frame.Add(ReadAtom(token, frame.AcceptsRange));
                            break;
                    }

                    continue;
                }

                if (token.Kind == FormulaTokenKind.Percent)
                {
                    if (frame.Operands.Peek() is RangeNode) throw Problem(token, "A range cannot be used with");
                    Take();
                    frame.Reduce(6);
                    frame.Add(new UnaryNode(FormulaTokenKind.Percent, frame.Operands.Pop()));
                    continue;
                }

                int precedence = Precedence(token.Kind);
                if (precedence > 0)
                {
                    if (frame.Operands.Peek() is RangeNode)
                    {
                        throw Problem(token, "A range cannot be used with");
                    }

                    Take();
                    frame.Reduce(precedence);
                    frame.Operators.Push((token.Kind, false));
                    frame.NeedsOperand = true;
                }
                else if (token.Kind == FormulaTokenKind.Comma && frame.Name is not null)
                {
                    Take();
                    frame.FinishArgument();
                }
                else if (token.Kind == FormulaTokenKind.Close && parents.TryPop(out Frame? parent))
                {
                    Take();
                    parent.Add(frame.Close());
                    frame = parent;
                }
                else if (parents.Count == 0)
                {
                    Require(FormulaTokenKind.End, "Unexpected token");
                    return frame.FinishExpression();
                }
                else
                {
                    throw Problem(token, "Expected ) before");
                }
            }
        }

        /// <summary>Reads a literal or reference after its first token has been consumed.</summary>
        private FormulaNode ReadAtom(FormulaToken token, bool allowRange)
        {
            switch (token.Kind)
            {
                case FormulaTokenKind.Number:
                    string spelling = Slice(token).ToString();
                    FormulaValue number = FormulaMath.Literal(spelling);
                    if (number.Kind != FormulaValueKind.Error)
                        return new LiteralNode(number, spelling);
                    throw Problem(token, "Expected a finite number at");
                case FormulaTokenKind.String:
                    return new LiteralNode(FormulaValue.FromText(Slice(token)[1..^1].ToString().Replace("\"\"", "\"")));
                case FormulaTokenKind.BrokenReference:
                    return LiteralNode.BrokenReference;
                case FormulaTokenKind.Word:
                    if (Slice(token).Equals("TRUE", StringComparison.OrdinalIgnoreCase)) return new LiteralNode(FormulaValue.FromBoolean(true));
                    if (Slice(token).Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return new LiteralNode(FormulaValue.FromBoolean(false));
                    return ReadReference(token, allowRange);
                default:
                    throw Problem(token, "Expected an expression at");
            }
        }

        /// <summary>The pending operators, operands and arguments at one parenthesis level.</summary>
        private sealed class Frame(string? name = null, int position = 0, FormulaFunctions.Signature signature = default)
        {
            /// <summary>The accumulated arguments, allocated only for a function call.</summary>
            private ImmutableArray<FormulaNode>.Builder? _arguments;

            /// <summary>The function name, or null for an ordinary expression.</summary>
            internal string? Name => name;

            /// <summary>The operators awaiting operands or reduction.</summary>
            internal Stack<(FormulaTokenKind Kind, bool Unary)> Operators { get; } = new();

            /// <summary>The operands of the current expression.</summary>
            internal Stack<FormulaNode> Operands { get; } = new();

            /// <summary>True when the next token must start an operand.</summary>
            internal bool NeedsOperand { get; set; } = true;

            /// <summary>True at the start of a direct SUM argument.</summary>
            internal bool AcceptsRange => name is not null && FormulaFunctions.AllowsRange(name, _arguments?.Count ?? 0) && Operators.Count == 0 && Operands.Count == 0;

            /// <summary>True immediately after a function's opening parenthesis.</summary>
            internal bool IsEmptyCall => name is not null && _arguments is null && Operators.Count == 0 && Operands.Count == 0;

            /// <summary>Adds the next operand.</summary>
            internal void Add(FormulaNode operand)
            {
                Operands.Push(operand);
                NeedsOperand = false;
            }

            /// <summary>Reduces operators at or above the given precedence to maintain left associativity.</summary>
            internal void Reduce(int precedence)
            {
                while (Operators.TryPeek(out var op) && (op.Unary ? 7 : Precedence(op.Kind)) >= precedence)
                {
                    Operators.Pop();
                    FormulaNode right = Operands.Pop();
                    Operands.Push(op.Unary ? new UnaryNode(op.Kind, right) : new BinaryNode(op.Kind, Operands.Pop(), right));
                }
            }

            /// <summary>Completes and returns the current expression.</summary>
            internal FormulaNode FinishExpression()
            {
                Reduce(1);
                return Operands.Pop();
            }

            /// <summary>Completes one function argument and starts the next.</summary>
            internal void FinishArgument()
            {
                FormulaNode argument = FinishExpression();
                int index = _arguments?.Count ?? 0;
                if (name is not null && FormulaFunctions.RequiresReference(name, index))
                {
                    bool broken = argument is LiteralNode literal && literal.Value.Equals(FormulaValue.ReferenceError);
                    bool valid = argument is ReferenceNode || argument is RangeNode && FormulaFunctions.AllowsRange(name, index) || broken;
                    if (name == "RAW" && argument is ReferenceNode raw)
                        valid = !raw.Endpoint.Column.IsFormula;
                    if (name == "COLUMNTYPE" && argument is RangeNode range)
                        valid = range.First.Column == range.Last.Column;
                    if (!valid) throw new Refusal($"{name} requires a reference for argument {index + 1}.", position);
                }
                (_arguments ??= ImmutableArray.CreateBuilder<FormulaNode>()).Add(argument);
                NeedsOperand = true;
            }

            /// <summary>Closes a group or validates and closes a function call.</summary>
            internal FormulaNode Close()
            {
                if (name is null)
                {
                    return new GroupNode(FinishExpression());
                }

                if (!NeedsOperand)
                {
                    FinishArgument();
                }
                else if (_arguments is not null)
                {
                    throw new Refusal($"{name} has an empty argument.", position);
                }

                int count = _arguments?.Count ?? 0;
                if (count < signature.Minimum || count > signature.Maximum || signature.Even && count % 2 != 0)
                {
                    throw new Refusal($"{name} has the wrong number of arguments.", position);
                }

                return new CallNode(name, _arguments?.ToImmutable() ?? ImmutableArray<FormulaNode>.Empty);
            }
        }

        /// <summary>
        /// Reads a cell or range. A range that includes the owner must have two relative endpoints above it.
        /// An absolute endpoint would include its own row when the formula is evaluated on that absolute row.
        /// </summary>
        private FormulaNode ReadReference(FormulaToken token, bool allowRange)
        {
            (FormulaEndpoint first, int firstPosition) = Bind(token);
            if (_current.Kind != FormulaTokenKind.Colon)
            {
                if (first.Row is not { } address)
                {
                    throw Problem(token, "Expected a cell or range at");
                }

                if (firstPosition == ownPosition && !address.Absolute && !address.AlwaysAbove)
                {
                    throw new Refusal($"{Slice(token)} must refer to an earlier row of this column.", token.Position);
                }

                return new ReferenceNode(first);
            }

            FormulaToken colon = Take();
            if (!allowRange)
            {
                throw Problem(colon, "A range is not allowed at");
            }

            FormulaToken lastToken = Require(FormulaTokenKind.Word, "Expected a range endpoint at");
            (FormulaEndpoint last, int lastPosition) = Bind(lastToken);
            if (first.Row.HasValue != last.Row.HasValue)
            {
                throw Problem(lastToken, "Mismatched range endpoint");
            }

            if (Math.Max(firstPosition, lastPosition) == ownPosition
                && (first.Row?.AlwaysAbove != true || last.Row?.AlwaysAbove != true))
            {
                FormulaToken problem = first.Row?.AlwaysAbove != true ? token : lastToken;
                throw new Refusal($"{Slice(problem)} makes the range reach its own column at or below the current row.", problem.Position);
            }

            return new RangeNode(first, last);
        }

        /// <summary>Binds a contiguous A1 endpoint and checks the horizontal ordering rule.</summary>
        private (FormulaEndpoint Endpoint, int Position) Bind(FormulaToken token)
        {
            ReadOnlySpan<char> word = Slice(token);
            bool absoluteColumn = word[0] == '$';
            int index = absoluteColumn ? 1 : 0;
            int lettersStart = index;
            long column = 0;
            while (index < word.Length && char.IsAsciiLetter(word[index]))
            {
                if (column <= int.MaxValue)
                {
                    column = column * 26 + char.ToUpperInvariant(word[index]) - 'A' + 1;
                }

                index++;
            }

            if (index == lettersStart)
            {
                throw Problem(token, "Invalid reference");
            }

            FormulaRow? address = null;
            if (index < word.Length)
            {
                bool absoluteRow = word[index] == '$';
                if (absoluteRow)
                {
                    index++;
                }

                long target = 0;
                foreach (char digit in word[index..])
                {
                    if (!char.IsAsciiDigit(digit))
                    {
                        throw Problem(token, "Invalid row in");
                    }

                    // Keep validating the token after it exceeds the row limit without growing the accumulator further.
                    if (target <= int.MaxValue)
                    {
                        target = target * 10 + (digit - '0');
                    }
                }

                if (target == 0)
                {
                    throw Problem(token, "Invalid row in");
                }

                if (target > int.MaxValue)
                {
                    throw new Refusal($"{word} is past the last row.", token.Position);
                }

                address = new FormulaRow(absoluteRow, absoluteRow ? target : target - row);
            }

            if (column > view.Count)
            {
                throw new Refusal($"{word} is outside this view.", token.Position);
            }

            int position = (int)column - 1;
            if (position > ownPosition)
            {
                throw new Refusal($"{word} is right of this column.", token.Position);
            }

            return (new FormulaEndpoint(view[position], absoluteColumn, address), position);
        }

        /// <summary>Gets the precedence of a binary operator, or zero for other tokens.</summary>
        private static int Precedence(FormulaTokenKind kind) => kind switch
        {
            FormulaTokenKind.Equal or FormulaTokenKind.NotEqual or FormulaTokenKind.Less or FormulaTokenKind.LessEqual or FormulaTokenKind.Greater or FormulaTokenKind.GreaterEqual => 1,
            FormulaTokenKind.Concat => 2,
            FormulaTokenKind.Plus or FormulaTokenKind.Minus => 3,
            FormulaTokenKind.Multiply or FormulaTokenKind.Divide => 4,
            FormulaTokenKind.Power => 5,
            _ => 0,
        };

        /// <summary>Consumes the current token when it is of the expected kind.</summary>
        private FormulaToken Require(FormulaTokenKind kind, string message) =>
            _current.Kind == kind ? Take() : throw Problem(_current, message);

        /// <summary>Consumes and returns the current token.</summary>
        private FormulaToken Take()
        {
            FormulaToken token = _current;
            _current = _lexer.Next();
            return token;
        }

        /// <summary>Gets the source span covered by a token.</summary>
        private ReadOnlySpan<char> Slice(FormulaToken token) => text.AsSpan(token.Position, token.Length);

        /// <summary>Builds a refusal that identifies the problem token.</summary>
        private Refusal Problem(FormulaToken token, string message) => new(
            token.Kind == FormulaTokenKind.End ? $"{message} the end of the formula." : $"{message} \"{Slice(token)}\".",
            token.Position);
    }
}
