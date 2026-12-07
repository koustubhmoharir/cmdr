using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using static Csvedit.Core.Tests.Document.OverlayTestSupport;

namespace Csvedit.Core.Tests.Document;

/// <summary>
/// Random operations on a 50-row base, checked against a plain list of rows. The oracle is the model, not the overlay: after every
/// operation the rows must equal the model's; then every step is undone (each state equal to the model's state at that step) and
/// redone.
/// </summary>
public class OverlayPropertyTests
{
    private const int Seed = 917441955;
    private const int BaseRowCount = 50;
    private const int Operations = 300;
    private const int BaseWidth = 3;

    [Fact]
    public void RandomOperationsMatchAPlainListAndUndoAndRedoReplayEveryStep()
    {
        var random = new Random(Seed);
        string csv = "a,b,c\n" + string.Concat(Enumerable.Range(0, BaseRowCount).Select(i => $"r{i},c{i},x{i}\n"));
        var baseRows = new FakeBaseRows(csv, new CsvFormat(CsvEncoding.Utf8, ','));
        var overlay = new Overlay(baseRows);
        var model = Enumerable.Range(0, BaseRowCount).Select(i => new[] { $"r{i}", $"c{i}", $"x{i}" }).ToList();

        var states = new List<List<string>> { Model(model) };
        Assert.Equal(states[0], Rows(overlay));

        for (int step = 0; step < Operations; step++)
        {
            long version = overlay.Version;
            int rowCount = model.Count;
            int kind = random.Next(5);

            if (kind == 0)
            {
                int row = random.Next(0, rowCount + 1);
                int column = random.Next(0, 4);
                var block = new List<IReadOnlyList<string>>();
                int blockRows = random.Next(1, 4);
                for (int i = 0; i < blockRows; i++)
                {
                    var cells = new List<string>();
                    int cellCount = random.Next(1, 3);
                    for (int j = 0; j < cellCount; j++)
                    {
                        cells.Add(Value(random));
                    }

                    block.Add(cells);
                }

                overlay.SetCells(row, column, block);
                for (int i = 0; i < block.Count; i++)
                {
                    int target = row + i;
                    if (target >= model.Count)
                    {
                        model.Add(Filled(BaseWidth));
                    }

                    string[] fields = model[target];
                    int needed = column + block[i].Count;
                    if (fields.Length < needed)
                    {
                        fields = Extend(fields, needed);
                        model[target] = fields;
                    }

                    for (int j = 0; j < block[i].Count; j++)
                    {
                        fields[column + j] = block[i][j];
                    }
                }
            }
            else if (kind == 1)
            {
                int at = random.Next(0, rowCount + 1);
                int count = random.Next(1, 4);
                overlay.InsertRows(at, count);
                model.InsertRange(at, Enumerable.Range(0, count).Select(_ => Filled(BaseWidth)));
            }
            else if (rowCount > 0)
            {
                int first = random.Next(0, rowCount);
                int count = random.Next(1, Math.Min(4, rowCount - first) + 1);
                if (kind == 2)
                {
                    overlay.DeleteRows(first, count);
                    model.RemoveRange(first, count);
                }
                else if (kind == 3)
                {
                    int to = random.Next(0, rowCount - count + 1);
                    overlay.MoveRows(first, count, to);
                    List<string[]> block = model.GetRange(first, count);
                    model.RemoveRange(first, count);
                    model.InsertRange(to, block);
                }
                else
                {
                    overlay.DuplicateRows(first, count);
                    model.InsertRange(first + count, model.GetRange(first, count).Select(r => (string[])r.Clone()));
                }
            }

            Assert.Equal(Model(model), Rows(overlay));
            Assert.Equal(model.Count, overlay.RowCount);
            if (overlay.Version != version)
            {
                states.Add(Model(model));
            }
        }

        Assert.True(overlay.IsDirty);
        for (int k = states.Count - 1; k >= 1; k--)
        {
            Assert.True(overlay.Undo());
            Assert.Equal(states[k - 1], Rows(overlay));
        }

        Assert.False(overlay.Undo());
        Assert.False(overlay.IsDirty);
        Assert.Equal(Model(Enumerable.Range(0, BaseRowCount).Select(i => new[] { $"r{i}", $"c{i}", $"x{i}" }).ToList()), Rows(overlay));

        for (int k = 1; k < states.Count; k++)
        {
            Assert.True(overlay.Redo());
            Assert.Equal(states[k], Rows(overlay));
        }

        Assert.False(overlay.Redo());
    }

    private static List<string> Model(List<string[]> rows) => rows.Select(r => string.Join("\u001f", r)).ToList();

    private static string[] Filled(int count) => Enumerable.Repeat(string.Empty, count).ToArray();

    private static string[] Extend(string[] fields, int count)
    {
        string[] result = Filled(count);
        Array.Copy(fields, result, fields.Length);
        return result;
    }

    private static string Value(Random random) => random.Next(5) switch
    {
        0 => string.Empty,
        1 => "c3",
        _ => "v" + random.Next(4),
    };
}
