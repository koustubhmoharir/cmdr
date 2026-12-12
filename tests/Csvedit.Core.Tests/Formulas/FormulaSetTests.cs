using Csvedit.Core.Formulas;

namespace Csvedit.Core.Tests.Formulas;

/// <summary>Verifies immutable formula definitions, placement and reference rewrites.</summary>
public sealed class FormulaSetTests
{
    /// <summary>Inserts at specific positions, changes definitions and removes columns without changing older sets.</summary>
    [Fact]
    public void EditsKeepOlderSetsAndFormulaAreaOrder()
    {
        FormulaSet first = InsertConstant(FormulaSet.Empty);
        FormulaSet second = InsertConstant(first, 0);
        FormulaSet third = InsertConstant(second, 1);
        FormulaSet fourth = InsertConstant(third, 2);
        FormulaSet renamed = fourth.Rename(2, "New name");
        var view = new ColumnMap(3, renamed.Placements);
        FormulaSet replaced = renamed.ReplaceFormula(2, Bind("=B1+2", view, 2));
        FormulaSet removed = replaced.WithoutFormulas([0, 3]);

        Assert.Empty(FormulaSet.Empty.Columns);
        Assert.Equal<int>([0], first.Placements);
        Assert.Equal<int>([1, 2, 3, 0], fourth.Placements);
        Assert.Equal("Formula 2", fourth.Columns[1].Name);
        Assert.Equal("New name", renamed.Columns[1].Name);
        Assert.Equal("=1", Display(renamed, 3, 2));
        Assert.Equal("=B1+2", Display(removed, 3, 2));
        Assert.Equal<int>([1, 2], removed.Placements);
        Assert.Equal(4, removed.NextId);
        Assert.True(removed.Revision > replaced.Revision);
        Assert.True(replaced.Revision > renamed.Revision);
        Assert.NotEqual(renamed.Revision, fourth.Rename(2, "Other name").Revision);
        Assert.Same(removed, removed.Rename(2, "New name"));
        Assert.Same(removed, removed.ReplaceFormula(2, removed.Columns[1].FormulaAt(0)!));
        Assert.Same(removed, removed.WithoutFormulas([0]));
    }

    /// <summary>Inserts file columns and shifts references to the original file columns.</summary>
    [Fact]
    public void InsertFileColumnsMovesFileReferences()
    {
        FormulaSet set = InsertConstant(FormulaSet.Empty);
        set = InsertConstant(set);
        set = InsertConstant(set);
        set = InsertConstant(set);
        set = InsertConstant(set);
        set = WithFormula(set, 3, 4, "=B1+$E$1+SUM(C1:G1)+F1");

        FormulaSet shifted = set.AfterInsertFileColumns(1, 2);

        Assert.Equal<int>([0, 1, 2, 3, 4], shifted.Placements);
        Assert.Equal("=D1+$G$1+SUM(E1:I1)+H1", Display(shifted, 5, 4));
        Assert.Equal("=B1+$E$1+SUM(C1:G1)+F1", Display(set, 3, 4));
        Assert.Equal(set.NextId, shifted.NextId);
        Assert.True(shifted.Revision > set.Revision);
    }

    /// <summary>Removes owners and breaks single references and ranges.</summary>
    [Fact]
    public void DeleteFileColumnsBreaksReferencesToDeletedColumns()
    {
        FormulaSet set = InsertConstant(FormulaSet.Empty);
        set = InsertConstant(set);
        set = InsertConstant(set);
        set = InsertConstant(set);
        set = InsertConstant(set);
        set = InsertConstant(set);
        set = InsertConstant(set);
        set = WithFormula(set, 5, 3, "=F1");
        set = WithFormula(set, 5, 6, "=B1+D1+G1+E1+SUM(E1:K1)+SUM(C1:F1)+SUM(G1:K1)+SUM(I:K)+SUM(D:K)");

        FormulaSet shifted = set.AfterDeleteFileColumns([0, 2, 3], [3]);

        Assert.Equal<int>([0, 1, 2, 4, 5, 6], shifted.Placements);
        Assert.Equal("=A1+#REF!+D1+B1+SUM(B1:G1)+SUM(#REF!)+SUM(D1:G1)+SUM(#REF!)+SUM(#REF!)", Display(shifted, 2, 6));
        Assert.Equal("=F1", Display(set, 5, 3));
        Assert.Equal(set.NextId, shifted.NextId);
        Assert.True(shifted.Revision > set.Revision);
    }

    /// <summary>Removes formula columns without shifting file identities .</summary>
    [Fact]
    public void RemoveOnlyFormulasBreaksReferencesToTheirIdentities()
    {
        FormulaSet set = InsertConstant(FormulaSet.Empty);
        set = InsertConstant(set);
        set = WithFormula(set, 2, 1, "=A1+B1+C1+SUM(B:C)");

        FormulaSet removed = set.WithoutFormulas([0]);

        Assert.Equal<int>([1], removed.Placements);
        Assert.Equal("=A1+B1+#REF!+SUM(#REF!)", Display(removed, 2, 1));
        FormulaSet emptied = removed.WithoutFormulas([1]);
        Assert.Empty(emptied.Columns);
        Assert.Equal(2, emptied.NextId);
    }

    [Fact]
    public void SparseRangesSplitClearAndFillWithoutExpandingRows()
    {
        var formula = Bind("=1", new ColumnMap(0, [0]), 0);
        var other = Bind("=2", new ColumnMap(0, [0]), 0);
        var set = FormulaSet.Empty.Insert(0, "F", formula, 2);
        set = set.SetRange(0, 0, 1_000_000, formula);
        var split = set.SetRange(0, 10, 999_999, other).SetRange(0, 20, 30, null);
        Assert.Equal(4, split.Columns[0].Ranges.Count());
        Assert.Same(formula, split.Columns[0].FormulaAt(1_000_000));
        Assert.Null(split.Columns[0].FormulaAt(25));
        Assert.Same(other, split.Columns[0].FormulaAt(31));
        Assert.Single(set.Columns[0].Ranges);
        Assert.Same(set, set.SetRange(0, 1, 3, formula));
    }

    [Fact]
    public void RowOperationsMoveFormulasAndBlanks()
    {
        var a = Bind("=1", new ColumnMap(0, [0]), 0);
        var b = Bind("=2", new ColumnMap(0, [0]), 0);
        var set = FormulaSet.Empty.Insert(0, "F", a, 1).SetRange(0, 3, 3, b);
        var inserted = set.InsertRows(2, 2);
        Assert.Same(b, inserted.Columns[0].FormulaAt(5));
        Assert.Null(inserted.Columns[0].FormulaAt(3));
        var deleted = inserted.DeleteRows(0, 2);
        Assert.Same(b, deleted.Columns[0].FormulaAt(3));
        Assert.Null(deleted.Columns[0].FormulaAt(0));
        var moved = set.MoveRows(1, 2, 3);
        Assert.Same(b, moved.Columns[0].FormulaAt(1));
        Assert.Same(a, moved.Columns[0].FormulaAt(3));
        Assert.Null(moved.Columns[0].FormulaAt(4));
        var duplicate = set.DuplicateRows(1, 2);
        Assert.Same(a, duplicate.Columns[0].FormulaAt(3));
        Assert.Null(duplicate.Columns[0].FormulaAt(4));
        Assert.Same(b, duplicate.Columns[0].FormulaAt(5));
    }

    [Fact]
    public void RewritesSharedFormulaOnceAcrossRanges()
    {
        var set = InsertConstant(FormulaSet.Empty);
        var formula = Bind("=A1", new ColumnMap(1, set.Placements), 0);
        set = set.SetRange(0, 0, int.MaxValue - 1, null).SetRange(0, 1, 1, formula).SetRange(0, 10, 10, formula);
        var shifted = set.AfterInsertFileColumns(0, 1);
        Assert.Same(shifted.Columns[0].FormulaAt(1), shifted.Columns[0].FormulaAt(10));
        Assert.NotSame(formula, shifted.Columns[0].FormulaAt(1));
    }

    /// <summary>Inserts a constant formula, which only needs its owner in the parse view.</summary>
    private static FormulaSet InsertConstant(FormulaSet set, int? index = null)
    {
        int id = set.NextId;
        Formula formula = Assert.IsType<Formula>(FormulaParser.Parse("=1", [ColumnId.Formula(id)], ColumnId.Formula(id), 1).Formula);
        return set.Insert(index ?? set.Columns.Length, $"Formula {id}", formula);
    }

    /// <summary>Replaces a formula by binding it against the set's view.</summary>
    private static FormulaSet WithFormula(FormulaSet set, int fileColumns, int id, string text) =>
        set.ReplaceFormula(id, Bind(text, new ColumnMap(fileColumns, set.Placements), id));

    /// <summary>Binds and checks a formula entered on the first data row.</summary>
    private static Formula Bind(string text, ColumnMap map, int id)
    {
        FormulaParseResult result = FormulaParser.Parse(text, map.View, ColumnId.Formula(id), 1);
        Assert.Null(result.Message);
        return Assert.IsType<Formula>(result.Formula);
    }

    /// <summary>Formats the specified formula through the current view map.</summary>
    private static string Display(FormulaSet set, int fileColumns, int id) =>
        FormulaFormatter.Format(set.Columns.Single(column => column.Id == id).FormulaAt(0)!, new ColumnMap(fileColumns, set.Placements).View, 1).Text;
}
