using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Csvedit.Core.Tests.Document;
using TempFolder = Csvedit.Core.Tests.Document.TempFolder;

namespace Csvedit.Core.Tests.Formulas;

/// <summary>Checks basic-mode classification, dependency windows and snapshot reads.</summary>
public sealed class BasicFormulaJobTests
{
    [Fact]
    public void DistantPageUsesFirstHundredTypedResultsForColumnType()
    {
        using var directory = new TempFolder();
        var options = new DocumentOptions { MemorySnapshotLimit = 1 };
        using CsvDocument document = FormulaTestDocument.Open(directory.File("typed.csv"), new PostQueue(),
            string.Concat(Enumerable.Repeat("0007\n", 300)), options);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1,
            "=IF(ROW()<=100,A1,RAW(A1))", "=COLUMNTYPE(B1)", "=TYPE(B1)");
        var snapshot = document.Snapshot();
        var rules = FormulaRules.Classify(snapshot.Formulas, map);
        var page = FormulaPageJobs.Evaluate(snapshot, map, rules, 256, 299, rules.Keys, options, default);
        Assert.Equal("0007", page.Cell(0, 299).ToText());
        Assert.Equal("Integer", page.Cell(1, 299).ToText());
        Assert.Equal("Text", page.Cell(2, 299).ToText());
    }

    [Fact]
    public void MixedRangesEvaluateGapsAndPlanOnlyApplicableDependencies()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        var options = new DocumentOptions { MemorySnapshotLimit = 1 };
        using CsvDocument document = FormulaTestDocument.Open(directory.File("mixed.csv"), queue,
            string.Concat(Enumerable.Range(1, 600).Select(row => $"{row}\n")), options);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1", "=1");
        Formula dependent = Assert.IsType<Formula>(FormulaParser.Parse("=B$500", map.View, ColumnId.Formula(1), 1).Formula);
        Formula constant = Assert.IsType<Formula>(FormulaParser.Parse("=7", map.View, ColumnId.Formula(1), 1).Formula);
        FormulaSet set = document.Formulas.SetRange(1, 0, 599, null)
            .SetRange(1, 0, 0, constant).SetRange(1, 300, 300, dependent);
        document.EditFormulas(set);
        DocumentSnapshot snapshot = document.Snapshot();
        var rules = FormulaRules.Classify(snapshot.Formulas, map);
        var reads = new List<(ColumnId, int)>();
        FormulaPageJobs.Page first = FormulaPageJobs.Evaluate(snapshot, map, rules, 0, 255, [1], options, default,
            (column, row) => reads.Add((column, row)));
        Assert.Equal(7, first.Cell(1, 0).Number);
        Assert.Equal(FormulaValue.Blank, first.Cell(1, 1));
        Assert.Empty(reads);
        FormulaPageJobs.Page second = FormulaPageJobs.Evaluate(snapshot, map, rules, 256, 511, [1], options, default);
        Assert.Equal("500", second.Cell(1, 300).ToText());
        Assert.Equal(FormulaValue.Blank, second.Cell(1, 299));
        FormulaJobs.Outcome full = FormulaJobs.Evaluate(snapshot, map, options, default);
        Assert.Equal(first.Values[1], full.Values![1][..256]);
        Assert.Equal(second.Values[1], full.Values[1][256..512]);
    }

    [Fact]
    public void AnyStoredDefinitionMakesTheColumnStored()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = FormulaTestDocument.Open(directory.File("classification.csv"), queue, "1\n2\n");
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1");
        Formula stored = FormulaParser.Parse("=SUM(A:A)", map.View, ColumnId.Formula(0), 1).Formula!;
        document.EditFormulas(document.Formulas.SetRange(0, 1, 1, stored));
        Assert.Equal("whole-column range", FormulaRules.Classify(document.Formulas, map)[0].Reason);
    }

    /// <summary>Checks relative bounds, fixed reads, stored reasons and reach inherited from earlier columns.</summary>
    [Theory]
    [InlineData("=1", "=A300", 0, null)]
    [InlineData("=1", "=A44", 256, null)]
    [InlineData("=1", "=A556", 256, null)]
    [InlineData("=1", "=A43", 0, "reach exceeds 256 rows")]
    [InlineData("=1", "=A$7+$B$900", 0, null)]
    [InlineData("=A44", "=C$1", 0, null)]
    [InlineData("=A44", "=C300", 256, null)]
    [InlineData("=A44", "=C301", 0, "reach exceeds 256 rows")]
    [InlineData("=A44", "=SUM(C299:C300)", 0, "reach exceeds 256 rows")]
    [InlineData("=1", "=D299", 0, "references its own column")]
    [InlineData("=1", "=D$7", 0, "references its own column")]
    [InlineData("=1", "=SUM(D298:D299)", 0, "references its own column")]
    [InlineData("=1", "=SUM(A:A)", 0, "whole-column range")]
    [InlineData("=1", "=SUM(A$7:A$9)", 0, "range with a fixed row")]
    [InlineData("=1", "=SUM(A299:A$9)", 0, "range with a fixed row")]
    [InlineData("=1", "=SUM(B299:A44)", 256, null)]
    [InlineData("=1", "=SUM(A44:B300)", 0, "range spans more than 256 rows")]
    [InlineData("=1", "=SUM(A43:B44)", 0, "range reaches beyond 256 rows")]
    [InlineData("=SUM(A:A)", "=C900", 0, null)]
    [InlineData("=SUM(A:A)", "=$C$7", 0, null)]
    [InlineData("=SUM(A:A)", "=SUM(C295:C302)", 0, null)]
    public void ClassifiesFormulaShapes(string dependency, string formula, int reach, string? reason)
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = FormulaTestDocument.Open(directory.File("rules.csv"), queue, "1,2\n");
        ColumnMap map = FormulaTestDocument.Install(document, 2, 300, dependency, formula);

        FormulaRules.Rule rule = FormulaRules.Classify(document.Formulas, map)[1];
        Assert.Equal(reason, rule.Reason);
        Assert.Equal(reach, rule.Reach);
    }

    /// <summary>Checks that row windows follow the view, including columns inside a reversed range.</summary>
    [Fact]
    public void KeepsRelativeAndAbsoluteWindowsPerReferencedColumn()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = FormulaTestDocument.Open(directory.File("windows.csv"), queue, "1,2\n");
        ColumnMap map = FormulaTestDocument.Install(document, 2, 300, "=A290", "=SUM(C303:A299,C$700,$B$5)");
        FormulaRules.Rule rule = FormulaRules.Classify(document.Formulas, map)[1];

        Assert.Equal(13, rule.Reach);
        FormulaRules.RowWindow[] expected =
        [
            new(ColumnId.File(0), false, -1, 3),
            new(ColumnId.File(1), false, -1, 3),
            new(ColumnId.Formula(0), false, -1, 3),
            new(ColumnId.Formula(0), true, 700, 700),
            new(ColumnId.File(1), true, 5, 5),
        ];
        Assert.True(rule.Windows.ToHashSet().SetEquals(expected));
    }

    /// <summary>Counts snapshot reads and checks that distant fixed rows never expand into a single hull.</summary>
    [Fact]
    public void ReadsOnlyTheNeededWindows()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        var options = new DocumentOptions { MemorySnapshotLimit = 1 };
        string csv = string.Concat(Enumerable.Range(0, 1100).Select(row => $"{row}\n"));
        using CsvDocument document = FormulaTestDocument.Open(directory.File("reads.csv"), queue, csv, options);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 300, "=A305", "=B$901+B298", "=C$1001");
        Dictionary<int, FormulaRules.Rule> rules = FormulaRules.Classify(document.Formulas, map);
        var reads = new List<(ColumnId Column, int Row)>();

        FormulaPageJobs.Page page = FormulaPageJobs.Evaluate(document.Snapshot(), map, rules, 256, 511, rules.Keys,
            options, default, (column, row) => reads.Add((column, row)));

        Assert.Equal(Enumerable.Range(259, 258).Concat([905, 1003]),
            reads.Where(read => !read.Column.IsFormula).Select(read => read.Row));
        Assert.Equal(257, reads.Count(read => read == (ColumnId.Formula(0), 900)));
        Assert.Equal(256, reads.Count(read => read == (ColumnId.Formula(1), 1000)));
        Assert.All(page.Values[2], value => Assert.Equal(1908, value.Number));
    }

    /// <summary>Checks truncation, empty and missing fields and propagation of an unavailable stored dependency.</summary>
    [Fact]
    public void ReadsSnapshotFieldsAndPropagatesUnavailableValues()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        var options = new DocumentOptions { MemorySnapshotLimit = 1 };
        string truncated = new('x', CsvLimits.MaxFieldChars + 1);
        using CsvDocument document = FormulaTestDocument.Open(directory.File("fields.csv"), queue, $"1,{truncated}\n2,\n3\n4,text\n", options);
        ColumnMap map = FormulaTestDocument.Install(document, 2, 1, "=B1", "=SUM(A:A)", "=LEN(D1)", "=SUM(C1:D1)");
        Dictionary<int, FormulaRules.Rule> rules = FormulaRules.Classify(document.Formulas, map);

        FormulaPageJobs.Page page = FormulaPageJobs.Evaluate(document.Snapshot(), map, rules, 0, 3, [0, 2, 3], options, default);

        Assert.Equal([FormulaValue.ValueError, FormulaValue.Blank, FormulaValue.Blank, FormulaValue.FromText("text")], page.Values[0]);
        Assert.All(page.Values[2], value => Assert.Equal(FormulaValue.Unavailable, value));
        Assert.Equal(FormulaValue.ValueError, page.Cell(3, 0));
        Assert.All(page.Values[3].Skip(1), value => Assert.Equal(FormulaValue.Unavailable, value));
    }
}
