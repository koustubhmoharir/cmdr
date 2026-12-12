using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Csvedit.Core.Tests.Document;
using TempFolder = Csvedit.Core.Tests.Document.TempFolder;

namespace Csvedit.Core.Tests.Formulas;

/// <summary>Checks full-mode evaluation over snapshots of real CSV files.</summary>
public sealed class FullFormulaJobTests
{
    /// <summary>Checks every result, including its kind and payload, against recursive evaluation.</summary>
    [Theory]
    [InlineData(1789)]
    [InlineData(64231)]
    [InlineData(90017)]
    public void RandomDocumentsMatchRecursiveOracle(int seed)
    {
        using var directory = new TempFolder();
        var random = new Random(seed);
        string[] samples = ["", "2", "-1", " 4e1 ", "hello", "😀ab", "0", "a,b", "1.25"];
        for (int example = 0; example < 24; example++)
        {
            var queue = new PostQueue();
            int rowCount = random.Next(1, 31);
            int fileColumns = random.Next(1, 5);
            int formulaCount = random.Next(1, 4);
            int entryRow = random.Next(2, rowCount + 2);
            string[][] table = RandomTable(random, rowCount, fileColumns, samples);
            string csv = string.Join("\n", table.Select(row => string.Join(",", row.Select(field => $"\"{field}\"")))) + "\n";
            string[] texts = Enumerable.Range(0, formulaCount)
                .Select(column => RandomFormula(random, fileColumns + column, entryRow))
                .ToArray();
            using CsvDocument document = FormulaTestDocument.Open(directory.File($"random-{example}.csv"), queue, csv);
            ColumnMap map = FormulaTestDocument.Install(document, fileColumns, entryRow, texts);

            FormulaJobs.Outcome actual = FormulaJobs.Evaluate(document.Snapshot(), map, new(), default);
            Assert.Equal(FormulaEngineState.Ready, actual.State);
            var oracle = new RecursiveOracle(table, map, document.Formulas);
            foreach (FormulaColumn column in document.Formulas.Columns)
            {
                for (int row = 1; row <= rowCount; row++)
                {
                    FormulaValue expected = oracle.Cell(ColumnId.Formula(column.Id), row);
                    FormulaValue evaluated = actual.Values![column.Id][row - 1];
                    Assert.True(expected == evaluated,
                        $"Seed {seed}, example {example}, row {row}, {texts[column.Id]}: expected {expected.Kind} {expected.ToText()}, got {evaluated.Kind} {evaluated.ToText()}.");
                }
            }
        }
    }

    /// <summary>Compares live pages with the full evaluator, including the boundaries of pages and the document.</summary>
    [Theory]
    [InlineData(1789)]
    [InlineData(64231)]
    [InlineData(90017)]
    public void LivePagesMatchFullModeOnRandomDocuments(int seed)
    {
        using var directory = new TempFolder();
        var random = new Random(seed);
        string[] samples = ["", "2", "-1", " 4e1 ", "hello", "😀ab", "0", "a,b", "1.25"];
        var options = new DocumentOptions { MemorySnapshotLimit = 1 };
        for (int example = 0; example < 5; example++)
        {
            var queue = new PostQueue();
            int rows = random.Next(790, 1300);
            int fileColumns = random.Next(1, 5);
            int entry = random.Next(12, rows - 12);
            string[][] table = RandomTable(random, rows, fileColumns, samples);
            string csv = string.Join("\n", table.Select(row => string.Join(",", row.Select(field => $"\"{field}\"")))) + "\n";
            string[] formulas = Enumerable.Range(0, 4)
                .Select(column => RandomFormula(random, fileColumns + column, entry, liveOnly: true)).ToArray();
            using CsvDocument document = FormulaTestDocument.Open(directory.File($"basic-{example}.csv"), queue, csv, options);
            Assert.Equal(FormulaMode.Basic, document.FormulaMode);
            ColumnMap map = FormulaTestDocument.Install(document, fileColumns, entry, formulas);
            DocumentSnapshot snapshot = document.Snapshot();
            Dictionary<int, FormulaRules.Rule> rules = FormulaRules.Classify(snapshot.Formulas, map);
            Assert.All(rules.Values, rule => Assert.True(rule.Live));
            FormulaJobs.Outcome full = FormulaJobs.Evaluate(snapshot, map, options, default);
            Assert.Equal(FormulaEngineState.Ready, full.State);
            foreach (int page in new[] { 0, 1, 2, (rows - 1) / FormulaPageJobs.PageSize }.Distinct())
            {
                int first = page * FormulaPageJobs.PageSize;
                int last = Math.Min(rows - 1, first + FormulaPageJobs.PageSize - 1);
                FormulaPageJobs.Page live = FormulaPageJobs.Evaluate(snapshot, map, rules, first, last, rules.Keys, options, default);
                foreach (int id in rules.Keys)
                {
                    Assert.Equal(full.Values![id][first..(last + 1)], live.Values[id]);
                }
            }
        }
    }

    /// <summary>Generates file rows with a full first row and possible missing fields thereafter.</summary>
    private static string[][] RandomTable(Random random, int rows, int columns, string[] samples) =>
        Enumerable.Range(0, rows)
            .Select(row => Enumerable.Range(0, row == 0 ? columns : random.Next(1, columns + 1))
                .Select(_ => samples[random.Next(samples.Length)]).ToArray())
            .ToArray();

    /// <summary>Checks a relative running total, an absolute own-column read and captured row edits.</summary>
    [Fact]
    public void RunningTotalUsesEarlierRowsAndLeftColumns()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = FormulaTestDocument.Open(directory.File("total.csv"), queue, "x,1\nx,2\nx,3\n");
        document.Edit(rows => rows.SetCells(1, 1, [["4"]]));
        ColumnMap map = FormulaTestDocument.Install(document, 2, 5, "=C4+B5", "=C5+D$1");

        FormulaJobs.Outcome outcome = FormulaJobs.Evaluate(document.Snapshot(), map, new(), default);

        Assert.Equal(FormulaEngineState.Ready, outcome.State);
        Assert.Equal([1d, 5d, 8d], outcome.Values![0].Select(value => value.Number));
        Assert.Equal([1d, 6d, 9d], outcome.Values[1].Select(value => value.Number));
    }

    /// <summary>Reads view ranges over file and formula columns, including an inserted document row.</summary>
    [Fact]
    public void RangesFollowAreaOrderAndInsertedRows()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = FormulaTestDocument.Open(directory.File("view.csv"), queue, "1,10\n2,20\n");
        document.Edit(rows => rows.SetCells(2, 0, [["3", "30"]]));
        var map = new ColumnMap(2, [0, 1]);
        Formula first = Assert.IsType<Formula>(FormulaParser.Parse("=A1*2", map.View, ColumnId.Formula(0), 1).Formula);
        Formula second = Assert.IsType<Formula>(FormulaParser.Parse("=SUM(B:C)", map.View, ColumnId.Formula(1), 1).Formula);
        document.EditFormulas(FormulaSet.Empty.Insert(0, "Doubled", first).Insert(1, "Total", second));

        FormulaJobs.Outcome outcome = FormulaJobs.Evaluate(document.Snapshot(), map, new(), default);

        Assert.Equal(FormulaEngineState.Ready, outcome.State);
        Assert.Equal(9, outcome.CellReads);
        Assert.Equal([2d, 4d, 6d], outcome.Values![0].Select(value => value.Number));
        Assert.Equal([72d, 72d, 72d], outcome.Values[1].Select(value => value.Number));
    }

    /// <summary>Checks that fixed independent ranges read their source cells only once for this formula.</summary>
    [Theory]
    [InlineData("=SUM(B:B)")]
    [InlineData("=SUM(B$1:B$3)")]
    public void InvariantSumReadsTheRangeOnce(string formula)
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = FormulaTestDocument.Open(directory.File("sum.csv"), queue, "x,1\nx,2\nx,3\n");
        ColumnMap map = FormulaTestDocument.Install(document, 2, 1, formula);

        FormulaJobs.Outcome outcome = FormulaJobs.Evaluate(document.Snapshot(), map, new() { FormulaWorkLimit = 3 }, default);

        Assert.Equal(FormulaEngineState.Ready, outcome.State);
        Assert.Equal(3, outcome.CellReads);
        Assert.All(outcome.Values![0], value => Assert.Equal(FormulaValue.FromInteger(6), value));
    }

    /// <summary>Checks that a fixed range still adds its values sequentially after a varying argument.</summary>
    [Fact]
    public void InvariantRangePreservesSequentialAdditionWithAVaryingSeed()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = FormulaTestDocument.Open(directory.File("sum.csv"), queue, "0,1\n1e16,-1e16\n");
        ColumnMap map = FormulaTestDocument.Install(document, 2, 1, "=SUM(A1,B:B)");

        FormulaJobs.Outcome outcome = FormulaJobs.Evaluate(document.Snapshot(), map, new(), default);

        Assert.Equal(FormulaEngineState.Ready, outcome.State);
        Assert.Equal([-1e16, 0], outcome.Values![0].Select(value => value.Number));
    }

    /// <summary>Checks that a truncated field is an error while empty and missing fields are blank.</summary>
    [Fact]
    public void SnapshotDistinguishesTruncationEmptyAndMissing()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        string truncated = new('x', CsvLimits.MaxFieldChars + 1);
        using CsvDocument document = FormulaTestDocument.Open(directory.File("fields.csv"), queue, $"1,{truncated}\n2,\n3\n4,text\n");
        ColumnMap map = FormulaTestDocument.Install(document, 2, 1, "=B1");

        FormulaJobs.Outcome outcome = FormulaJobs.Evaluate(document.Snapshot(), map, new(), default);

        Assert.Equal(FormulaEngineState.Ready, outcome.State);
        Assert.Equal([FormulaValue.ValueError, FormulaValue.Blank, FormulaValue.Blank, FormulaValue.FromText("text")], outcome.Values![0]);
    }

    /// <summary>Checks that a dropped source reports a failed job.</summary>
    [Fact]
    public void DisposedSnapshotSourceFailsTheJob()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        var options = new DocumentOptions { MemorySnapshotLimit = 0 };
        using CsvDocument document = FormulaTestDocument.Open(directory.File("dropped.csv"), queue, "data\n", options);
        document.Edit(rows => rows.SetCells(0, 0, [["edited"]]));
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1");
        DocumentSnapshot snapshot = document.Snapshot();
        document.Dispose();

        FormulaJobs.Outcome outcome = FormulaJobs.Evaluate(snapshot, map, new(), default);

        Assert.Equal(FormulaEngineState.Failed, outcome.State);
        Assert.False(string.IsNullOrWhiteSpace(outcome.Message));
        Assert.Null(outcome.Values);
    }

    /// <summary>Generates a small formula using earlier columns and optionally the previous row of its owner.</summary>
    private static string RandomFormula(Random random, int owner, int row, bool liveOnly = false)
    {
        char left = (char)('A' + random.Next(owner));
        char other = (char)('A' + random.Next(owner));
        char own = (char)('A' + owner);
        string reference = $"{left}{row + random.Next(-1, 2)}";
        string additional = $"{other}{row}";
        string signed = random.Next(2) == 0 ? "-" : "+";
        string op = "+-*/^"[random.Next(5)].ToString();
        return random.Next(10) switch
        {
            0 => $"={reference}",
            1 => $"={signed}({reference}{op}{additional})",
            2 when liveOnly => $"={left}${random.Next(1, 900)}+{reference}",
            3 when liveOnly => $"=SUM({left}{row + 7}:{other}{row - 5})",
            4 when liveOnly => $"=LEN({left}${random.Next(1, 900)}&{reference})",
            5 when liveOnly => $"=SUM({reference},{left}{row - 9}:{other}{row - 7})",
            2 => $"={own}{row - 1}+{reference}",
            3 => $"=SUM({left}:{other})",
            4 => $"=SUM({left}${random.Next(1, 5)}:{other}{row},{reference})",
            5 => $"=SUM({reference},{left}$1:{other}$3)",
            6 => $"=LEN({reference}&{additional})",
            7 => $"=LEFT({reference}&\"😀\",{random.Next(0, 5)})",
            8 => $"=RIGHT({reference})",
            _ => $"=MID({reference}&\"a😀b\",{random.Next(1, 5)},{random.Next(0, 4)})",
        };
    }

    /// <summary>Recursively interprets the parsed tree over in-memory rows without using the production evaluator.</summary>
    private sealed class RecursiveOracle(string[][] table, ColumnMap map, FormulaSet formulas)
    {
        private readonly FormulaColumnType[] _types = Enumerable.Range(0, table[0].Length)
            .Select(column => FormulaColumnType.Infer(table.Take(100)
                .Select(fields => column < fields.Length ? fields[column] : "").ToArray())).ToArray();

        /// <summary>Reads a file cell or recursively evaluates a formula at the requested row.</summary>
        internal FormulaValue Cell(ColumnId column, long row)
        {
            if (row < 1 || row > table.Length) return FormulaValue.Blank;
            int index = (int)row - 1;
            if (!column.IsFormula)
            {
                string[] fields = table[index];
                return column.Index < fields.Length ? _types[column.Index].Parse(fields[column.Index]) : FormulaValue.Blank;
            }

            Formula? formula = formulas.Columns.Single(item => item.Id == column.Index).FormulaAt(index);
            return formula is null ? FormulaValue.Blank : Evaluate(formula.Root, column, (int)row);
        }

        /// <summary>Evaluates one expression directly through recursion.</summary>
        private FormulaValue Evaluate(FormulaNode node, ColumnId owner, int row)
        {
            switch (node)
            {
                case LiteralNode literal: return literal.Value;
                case GroupNode group: return Evaluate(group.Inner, owner, row);
                case ReferenceNode reference: return Read(reference.Endpoint.Column, Target(reference.Endpoint, row), owner, row);
                case UnaryNode unary:
                    FormulaValue operand = Numeric(Evaluate(unary.Operand, owner, row));
                    return operand.Kind == FormulaValueKind.Error || unary.Operator == FormulaTokenKind.Plus
                        ? operand : FormulaMath.Binary(FormulaTokenKind.Minus, FormulaValue.FromInteger(0), operand);
                case BinaryNode binary: return Binary(binary, owner, row);
                case CallNode { Name: "SUM" } sum: return Sum(sum, owner, row);
                case CallNode call: return TextFunction(call, owner, row);
                default: throw new InvalidOperationException("A range is only used inside SUM.");
            }
        }

        /// <summary>Applies a binary operator after evaluating and coercing its operands in order.</summary>
        private FormulaValue Binary(BinaryNode node, ColumnId owner, int row)
        {
            bool concat = node.Operator == FormulaTokenKind.Concat;
            FormulaValue left = Evaluate(node.Left, owner, row);
            if (!concat) left = Numeric(left);
            if (left.Kind == FormulaValueKind.Error) return left;
            FormulaValue right = Evaluate(node.Right, owner, row);
            if (!concat) right = Numeric(right);
            if (right.Kind == FormulaValueKind.Error) return right;

            if (concat) return FormulaValue.FromText(left.ToText() + right.ToText());
            return FormulaMath.Binary(node.Operator, left, right);
        }

        /// <summary>Folds scalar arguments and range cells into one running total in source order.</summary>
        private FormulaValue Sum(CallNode sum, ColumnId owner, int row)
        {
            FormulaValue total = FormulaValue.FromInteger(0);
            foreach (FormulaNode argument in sum.Arguments)
            {
                if (argument is RangeNode range)
                {
                    long first = range.First.Row is null ? 1 : Target(range.First, row);
                    long last = range.Last.Row is null ? table.Length : Target(range.Last, row);
                    int a = map.ViewOf(range.First.Column);
                    int b = map.ViewOf(range.Last.Column);
                    for (long r = Math.Max(1, Math.Min(first, last)); r <= Math.Min(table.Length, Math.Max(first, last)); r++)
                    {
                        for (int c = Math.Min(a, b); c <= Math.Max(a, b); c++)
                        {
                            FormulaValue cell = Read(map[c], r, owner, row);
                            if (cell.IsEmpty) continue;
                            FormulaValue number = cell.ToNumber();
                            if (cell.Kind == FormulaValueKind.Text && number.Kind == FormulaValueKind.Error) continue;
                            total = Add(total, number);
                            if (total.Kind == FormulaValueKind.Error) return total;
                        }
                    }
                }
                else
                {
                    FormulaValue value = Evaluate(argument, owner, row);
                    if (value.IsEmpty) continue;
                    total = Add(total, value.ToNumber());
                    if (total.Kind == FormulaValueKind.Error) return total;
                }
            }

            return total;
        }

        /// <summary>Interprets a text call using the generated grammar's small integer arguments.</summary>
        private FormulaValue TextFunction(CallNode call, ColumnId owner, int row)
        {
            FormulaValue argument = Evaluate(call.Arguments[0], owner, row);
            if (argument.Kind == FormulaValueKind.Error) return argument;

            string text = argument.ToText();
            if (call.Name == "LEN") return FormulaValue.FromInteger(text.Length);
            int position = call.Arguments.Length > 1 ? (int)((LiteralNode)call.Arguments[1]).Value.Number : 1;
            string slice = call.Name switch
            {
                "LEFT" => text[..Math.Min(position, text.Length)],
                "RIGHT" => text[Math.Max(0, text.Length - position)..],
                "MID" => new string(text.Skip(position - 1).Take((int)((LiteralNode)call.Arguments[2]).Value.Number).ToArray()),
                _ => throw new InvalidOperationException("Unknown text function."),
            };
            if (slice.Length > 0 && char.IsLowSurrogate(slice[0])) slice = slice[1..];
            if (slice.Length > 0 && char.IsHighSurrogate(slice[^1])) slice = slice[..^1];
            return FormulaValue.FromText(slice);
        }

        /// <summary>Reads a cell unless it is in the formula's own column at or below the current row.</summary>
        private FormulaValue Read(ColumnId column, long target, ColumnId owner, int row) =>
            column == owner && target >= row ? FormulaValue.Blank : Cell(column, target);

        /// <summary>Resolves an absolute row or a relative offset.</summary>
        private static long Target(FormulaEndpoint endpoint, int row) =>
            endpoint.Row!.Value.Absolute ? endpoint.Row.Value.Value : row + endpoint.Row.Value.Value;

        private static FormulaValue Numeric(FormulaValue value) => value.IsEmpty
            ? FormulaValue.FromInteger(0) : value.ToNumber();

        /// <summary>Adds two numbers or propagates the current operand error.</summary>
        private static FormulaValue Add(FormulaValue left, FormulaValue right) =>
            right.Kind == FormulaValueKind.Error ? right : FormulaMath.Binary(FormulaTokenKind.Plus, left, right);
    }
}
