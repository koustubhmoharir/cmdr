using System.Collections.Immutable;

namespace Csvedit.Core.Formulas;

/// <summary>Updates a formula's column identities after a column operation.</summary>
public static class FormulaRewriter
{
    /// <summary>
    /// Maps the owner and each reference endpoint. A missing endpoint replaces its cell or entire range with #REF!.
    /// The caller removes definitions whose owners were deleted.
    /// </summary>
    public static Formula Rewrite(Formula formula, Func<ColumnId, ColumnId?> map) =>
        new(formula.OwnColumn is { } own ? map(own) : null, RewriteNode(formula.Root, map), formula.TextLength);

    /// <summary>Rewrites the column references in one expression.</summary>
    private static FormulaNode RewriteNode(FormulaNode root, Func<ColumnId, ColumnId?> map)
    {
        var pending = new Stack<FormulaNode>();
        var source = new Stack<FormulaNode>();
        var rewritten = new Stack<FormulaNode>();
        pending.Push(root);
        while (pending.TryPop(out FormulaNode? node))
        {
            // Reverse the traversal so descendants can be rebuilt before their parents.
            source.Push(node);
            node.PushChildren(pending);
        }

        while (source.TryPop(out FormulaNode? node))
        {
            rewritten.Push(node switch
            {
                ReferenceNode reference => map(reference.Endpoint.Column) is { } column
                    ? new ReferenceNode(reference.Endpoint with { Column = column })
                    : LiteralNode.BrokenReference,
                RangeNode range => RewriteRange(range, map),
                GroupNode => new GroupNode(rewritten.Pop()),
                UnaryNode unary => new UnaryNode(unary.Operator, rewritten.Pop()),
                BinaryNode binary => new BinaryNode(binary.Operator, rewritten.Pop(), rewritten.Pop()),
                CallNode call => new CallNode(call.Name, PopArguments(rewritten, call.Arguments.Length)),
                _ => node,
            });
        }

        return rewritten.Pop();
    }

    /// <summary>Collects rebuilt arguments in their original order.</summary>
    private static ImmutableArray<FormulaNode> PopArguments(Stack<FormulaNode> rewritten, int count)
    {
        var arguments = ImmutableArray.CreateBuilder<FormulaNode>(count);
        for (int index = 0; index < count; index++)
        {
            arguments.Add(rewritten.Pop());
        }

        return arguments.MoveToImmutable();
    }

    /// <summary>Remaps both endpoints and breaks the range if either one has been deleted.</summary>
    private static FormulaNode RewriteRange(RangeNode range, Func<ColumnId, ColumnId?> map)
    {
        ColumnId? first = map(range.First.Column);
        ColumnId? last = map(range.Last.Column);
        return first.HasValue && last.HasValue
            ? new RangeNode(range.First with { Column = first.Value }, range.Last with { Column = last.Value })
            : LiteralNode.BrokenReference;
    }
}
