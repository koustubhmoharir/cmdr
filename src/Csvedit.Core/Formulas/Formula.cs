using System.Collections.Immutable;

namespace Csvedit.Core.Formulas;

/// <summary>An immutable expression bound to column identities and to absolute rows or relative row offsets.</summary>
public sealed class Formula
{
    /// <summary>The owner, if it survived the most recent column rewrite.</summary>
    internal ColumnId? OwnColumn { get; }

    /// <summary>The root of the expression tree.</summary>
    internal FormulaNode Root { get; }

    /// <summary>The original text length, used to estimate the size of the bound expression.</summary>
    internal int TextLength { get; }

    /// <summary>Creates a formula with its bound owner and expression.</summary>
    internal Formula(ColumnId? ownColumn, FormulaNode root, int textLength)
    {
        OwnColumn = ownColumn;
        Root = root;
        TextLength = textLength;
    }
}

/// <summary>An immutable part of a formula expression.</summary>
internal abstract record FormulaNode
{
    /// <summary>Pushes children in reverse source order so the first child is visited next.</summary>
    internal void PushChildren(Stack<FormulaNode> pending)
    {
        switch (this)
        {
            case GroupNode group:
                pending.Push(group.Inner);
                break;
            case UnaryNode unary:
                pending.Push(unary.Operand);
                break;
            case BinaryNode binary:
                pending.Push(binary.Right);
                pending.Push(binary.Left);
                break;
            case CallNode call:
                for (int index = call.Arguments.Length - 1; index >= 0; index--)
                {
                    pending.Push(call.Arguments[index]);
                }

                break;
        }
    }
}

/// <summary>A literal and its source spelling, when the spelling matters for exact numeric round trips.</summary>
/// <param name="Value">The literal value.</param>
/// <param name="NumberText">The original number token, or null for a non-number.</param>
internal sealed record LiteralNode(FormulaValue Value, string? NumberText = null) : FormulaNode
{
    /// <summary>The literal for a broken reference.</summary>
    internal static LiteralNode BrokenReference { get; } = new(FormulaValue.ReferenceError);
}

/// <summary>An endpoint, with its original column marker and optional row.</summary>
/// <param name="Column">The column identity.</param>
/// <param name="AbsoluteColumn">True when the column was entered with a dollar marker.</param>
/// <param name="Row">The row address, or null for a whole-column endpoint.</param>
internal readonly record struct FormulaEndpoint(ColumnId Column, bool AbsoluteColumn, FormulaRow? Row);

/// <summary>An absolute row number or an offset from the row being evaluated.</summary>
/// <param name="Absolute">True when the row was entered with a dollar marker.</param>
/// <param name="Value">The row number or offset.</param>
internal readonly record struct FormulaRow(bool Absolute, long Value)
{
    /// <summary>Resolves the address without overflowing a row number plus a relative offset.</summary>
    internal long Resolve(int row) => Absolute ? Value : row + Value;

    /// <summary>True when this endpoint stays above the formula on every data row.</summary>
    internal bool AlwaysAbove => !Absolute && Value < 0;
}

/// <summary>A single cell reference.</summary>
/// <param name="Endpoint">The cell address.</param>
internal sealed record ReferenceNode(FormulaEndpoint Endpoint) : FormulaNode;

/// <summary>A rectangle or whole-column range with endpoints in source order.</summary>
/// <param name="First">The first endpoint.</param>
/// <param name="Last">The last endpoint.</param>
internal sealed record RangeNode(FormulaEndpoint First, FormulaEndpoint Last) : FormulaNode;

/// <summary>A parenthesized expression.</summary>
/// <param name="Inner">The enclosed expression.</param>
internal sealed record GroupNode(FormulaNode Inner) : FormulaNode;

/// <summary>A unary sign and its operand.</summary>
/// <param name="Operator">The sign token.</param>
/// <param name="Operand">The expression after the sign.</param>
internal sealed record UnaryNode(FormulaTokenKind Operator, FormulaNode Operand) : FormulaNode;

/// <summary>A binary operator and its operands.</summary>
/// <param name="Operator">The operator token.</param>
/// <param name="Left">The left operand.</param>
/// <param name="Right">The right operand.</param>
internal sealed record BinaryNode(FormulaTokenKind Operator, FormulaNode Left, FormulaNode Right) : FormulaNode;

/// <summary>A call with its canonical function name and arguments in source order.</summary>
/// <param name="Name">The uppercase function name.</param>
/// <param name="Arguments">The arguments.</param>
internal sealed record CallNode(string Name, ImmutableArray<FormulaNode> Arguments) : FormulaNode;
