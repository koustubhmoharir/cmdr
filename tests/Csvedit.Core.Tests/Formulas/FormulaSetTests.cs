using Csvedit.Core.Formulas;

namespace Csvedit.Core.Tests.Formulas;

/// <summary>Verifies immutable formula definitions, placement and reference rewrites.</summary>
public sealed class FormulaSetTests
{
    /// <summary>Inserts at specific positions, changes definitions and removes columns without changing older sets.</summary>
    [Fact]
    public void EditsKeepOlderSetsAndOrderWithinEachGap()
    {
        FormulaSet first = InsertConstant(FormulaSet.Empty, 1, 0);
        FormulaSet second = InsertConstant(first, -1, 0);
        FormulaSet third = InsertConstant(second, 1, 0);
        FormulaSet fourth = InsertConstant(third, 1, 1);
        FormulaSet renamed = fourth.Rename(2, "New name");
        var view = new ColumnMap(3, renamed.Placements);
        FormulaSet replaced = renamed.ReplaceFormula(2, Bind("=B1+2", view, 2));
        FormulaSet removed = replaced.WithoutFormulas([0, 3]);

        Assert.Empty(FormulaSet.Empty.Columns);
        Assert.Equal<(int, int)>([(0, 1)], first.Placements);
        Assert.Equal<(int, int)>([(1, -1), (2, 1), (3, 1), (0, 1)], fourth.Placements);
        Assert.Equal("Formula 2", fourth.Columns[1].Name);
        Assert.Equal("New name", renamed.Columns[1].Name);
        Assert.Equal("=1", Display(renamed, 3, 2));
        Assert.Equal("=B1+2", Display(removed, 3, 2));
        Assert.Equal<(int, int)>([(1, -1), (2, 1)], removed.Placements);
        Assert.Equal(4, removed.NextId);
        Assert.True(removed.Revision > replaced.Revision);
        Assert.True(replaced.Revision > renamed.Revision);
        Assert.NotEqual(renamed.Revision, fourth.Rename(2, "Other name").Revision);
        Assert.Same(removed, removed.Rename(2, "New name"));
        Assert.Same(removed, removed.ReplaceFormula(2, removed.Columns[1].Formula));
        Assert.Same(removed, removed.WithoutFormulas([0]));
    }

    /// <summary>Inserts file columns after the preceding gap and shifts references to the original file columns.</summary>
    [Fact]
    public void InsertFileColumnsMovesFileReferencesAndGaps()
    {
        FormulaSet set = InsertConstant(FormulaSet.Empty, -1, 0);
        set = InsertConstant(set, 0, 0);
        set = InsertConstant(set, 0, 1);
        set = InsertConstant(set, 1, 0);
        set = InsertConstant(set, 2, 0);
        set = WithFormula(set, 3, 4, "=B1+$E$1+SUM(C1:G1)+F1");

        FormulaSet shifted = set.AfterInsertFileColumns(1, 2);

        Assert.Equal<(int, int)>([(0, -1), (1, 0), (2, 0), (3, 3), (4, 4)], shifted.Placements);
        Assert.Equal("=B1+$G$1+SUM(C1:I1)+H1", Display(shifted, 5, 4));
        Assert.Equal("=B1+$E$1+SUM(C1:G1)+F1", Display(set, 3, 4));
        Assert.Equal(set.NextId, shifted.NextId);
        Assert.True(shifted.Revision > set.Revision);
    }

    /// <summary>Moves deleted gaps left in order, removes owners and breaks single references and ranges.</summary>
    [Fact]
    public void DeleteFileColumnsMovesGapsAndBreaksReferencesToDeletedColumns()
    {
        FormulaSet set = InsertConstant(FormulaSet.Empty, -1, 0);
        set = InsertConstant(set, 0, 0);
        set = InsertConstant(set, 1, 0);
        set = InsertConstant(set, 2, 0);
        set = InsertConstant(set, 2, 1);
        set = InsertConstant(set, 3, 0);
        set = InsertConstant(set, 4, 0);
        set = WithFormula(set, 5, 3, "=F1");
        set = WithFormula(set, 5, 6, "=B1+D1+G1+E1+SUM(E1:K1)+SUM(C1:F1)+SUM(G1:K1)+SUM(I:K)+SUM(D:K)");

        FormulaSet shifted = set.AfterDeleteFileColumns([0, 2, 3], [3]);

        Assert.Equal<(int, int)>([(0, -1), (1, -1), (2, 0), (4, 0), (5, 0), (6, 1)], shifted.Placements);
        Assert.Equal("=#REF!+C1+#REF!+D1+SUM(D1:G1)+SUM(#REF!)+SUM(#REF!)+SUM(#REF!)+SUM(C:G)", Display(shifted, 2, 6));
        Assert.Equal("=F1", Display(set, 5, 3));
        Assert.Equal(set.NextId, shifted.NextId);
        Assert.True(shifted.Revision > set.Revision);
    }

    /// <summary>Removes formula columns without shifting file identities or moving the surviving gaps.</summary>
    [Fact]
    public void RemoveOnlyFormulasBreaksReferencesToTheirIdentities()
    {
        FormulaSet set = InsertConstant(FormulaSet.Empty, 0, 0);
        set = InsertConstant(set, 1, 0);
        set = WithFormula(set, 2, 1, "=A1+B1+C1+SUM(B:C)");

        FormulaSet removed = set.WithoutFormulas([0]);

        Assert.Equal<(int, int)>([(1, 1)], removed.Placements);
        Assert.Equal("=A1+#REF!+B1+SUM(#REF!)", Display(removed, 2, 1));
        FormulaSet emptied = removed.WithoutFormulas([1]);
        Assert.Empty(emptied.Columns);
        Assert.Equal(2, emptied.NextId);
    }

    /// <summary>Inserts a constant formula, which only needs its owner in the parse view.</summary>
    private static FormulaSet InsertConstant(FormulaSet set, int gap, int index)
    {
        int id = set.NextId;
        Formula formula = Assert.IsType<Formula>(FormulaParser.Parse("=1", [ColumnId.Formula(id)], ColumnId.Formula(id), 1).Formula);
        return set.Insert(gap, index, $"Formula {id}", formula);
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
        FormulaFormatter.Format(set.Columns.Single(column => column.Id == id).Formula, new ColumnMap(fileColumns, set.Placements).View, 1).Text;
}
