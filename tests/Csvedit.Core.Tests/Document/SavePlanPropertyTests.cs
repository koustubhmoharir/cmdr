using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using static Csvedit.Core.Tests.Document.SaveFixture;

namespace Csvedit.Core.Tests.Document;

/// <summary>
/// Random operations on a 60-row base with quoted fields (commas, quotes, line breaks), mixed CRLF and LF endings and no final newline.
/// After every operation the rows must equal a plain list of rows (the model). After all of them the document is written and read
/// back: the rows equal the overlay's rows, and every unedited base row keeps its raw bytes (terminator excluded).
/// </summary>
public class SavePlanPropertyTests
{
    private const int Seed = 917441955;
    private const int BaseRowCount = 60;
    private const int Operations = 400;
    private const int Width = 3;

    private static readonly string[] Values =
        ["", "plain", "with,comma", "quo\"te", "multi\nline", "cr\r\nlf", "trail ", "é€", "=1+1", "x"];

    [Fact]
    public void RandomOperationsWriteTheDocumentAndUneditedRowsKeepTheirBytes()
    {
        var random = new Random(Seed);
        var layout = LayoutOf(CsvEncoding.Utf8, "\n");
        var fixture = new SaveFixture(BaseBytes(), layout);
        Assert.Equal(BaseRowCount, fixture.Rows.Length);
        Overlay overlay = fixture.NewOverlay();
        var model = fixture.Rows.Select(r => r.Fields.ToList()).ToList();

        for (int step = 0; step < Operations; step++)
        {
            Apply(random, overlay, model);
            Assert.True(
                model.SequenceEqual(Enumerable.Range(0, overlay.RowCount).Select(r => overlay.Fields(r).ToList()), new RowComparer()),
                $"The rows differ from the model after step {step}.");
        }

        var fetches = new int[fixture.Rows.Length];
        byte[] output = fixture.Save(overlay, baseRecord: i =>
        {
            fetches[i]++;
            return fixture.Rows[i];
        });

        using var stream = new MemoryStream(output);
        DataStart start = DataStart.Find(stream, layout);
        CsvRecord[] records = CsvFile.ReadRecords(stream, layout.Format, start.Offset, int.MaxValue).Records.ToArray();
        Assert.Equal(overlay.RowCount, records.Length);
        Assert.True(overlay.HeaderFields.SequenceEqual(start.Header!.Fields));
        for (int row = 0; row < records.Length; row++)
        {
            Assert.True(overlay.Fields(row).SequenceEqual(records[row].Fields), $"Row {row} differs in the written file.");
            Assert.Null(records[row].Error);
        }

        for (int row = 0; row < records.Length; row++)
        {
            if (overlay.Resolve(row) is not BaseRowRef baseRef || overlay.EditOf(baseRef.BaseRow) is not null)
            {
                continue;
            }

            CsvRecord original = fixture.Rows[baseRef.BaseRow];
            byte[] originalBytes = fixture.Source[(int)original.Start..(int)(original.End - original.TerminatorLength)];
            CsvRecord written = records[row];
            byte[] writtenBytes = output[(int)written.Start..(int)(written.End - written.TerminatorLength)];
            Assert.True(originalBytes.SequenceEqual(writtenBytes),
                $"Unedited base row {baseRef.BaseRow} (document row {row}) changed its bytes.");
        }

        // A written base row is fetched by the writer twice (validation and writing); an edited one once more, when the plan takes
        // its byte positions. Unedited rows that stay in place are never fetched for their own sake.
        Assert.True(fetches.Max() <= 3, $"A base row was fetched {fetches.Max()} times.");
    }

    /// <summary>One random operation, applied to the overlay and to the model.</summary>
    private static void Apply(Random random, Overlay overlay, List<List<string>> model)
    {
        int rows = model.Count;
        switch (random.Next(5))
        {
            case 0 when rows > 0:
            {
                int row = random.Next(rows);
                int column = random.Next(Width);
                int blockRows = random.Next(1, Math.Min(3, rows - row) + 1);
                var block = new List<IReadOnlyList<string>>();
                for (int i = 0; i < blockRows; i++)
                {
                    var cells = new List<string>();
                    int cellCount = random.Next(1, Width - column + 1);
                    for (int j = 0; j < cellCount; j++)
                    {
                        cells.Add(Values[random.Next(Values.Length)]);
                    }

                    block.Add(cells);
                }

                overlay.SetCells(row, column, block);
                for (int i = 0; i < block.Count; i++)
                {
                    for (int j = 0; j < block[i].Count; j++)
                    {
                        model[row + i][column + j] = block[i][j];
                    }
                }

                break;
            }

            case 1:
            {
                int at = random.Next(rows + 1);
                int count = random.Next(1, 4);
                overlay.InsertRows(at, count);
                model.InsertRange(at, Enumerable.Range(0, count).Select(_ => Enumerable.Repeat(string.Empty, Width).ToList()));
                break;
            }

            case 2 when rows > 0:
            {
                int first = random.Next(rows);
                int count = random.Next(1, Math.Min(3, rows - first) + 1);
                overlay.DeleteRows(first, count);
                model.RemoveRange(first, count);
                break;
            }

            case 3 when rows > 0:
            {
                int first = random.Next(rows);
                int count = random.Next(1, Math.Min(4, rows - first) + 1);
                int to = random.Next(rows - count + 1);
                overlay.MoveRows(first, count, to);
                List<List<string>> block = model.GetRange(first, count);
                model.RemoveRange(first, count);
                model.InsertRange(to, block);
                break;
            }

            case 4 when rows > 0:
            {
                int first = random.Next(rows);
                int count = random.Next(1, Math.Min(3, rows - first) + 1);
                overlay.DuplicateRows(first, count);
                List<List<string>> copies = model.GetRange(first, count).Select(r => r.ToList()).ToList();
                model.InsertRange(first + count, copies);
                break;
            }
        }
    }

    /// <summary>The base file: a header, then rows with quoted and bare fields; CRLF and LF alternate; no final newline.</summary>
    private static byte[] BaseBytes()
    {
        var text = new StringBuilder("k,v,w\r\n");
        for (int i = 0; i < BaseRowCount; i++)
        {
            string a = i % 3 == 0 ? Quote($"a,{i}") : $"r{i}";
            string b = i % 4 == 0 ? Quote($"say \"hi\" {i}") : $"c{i}";
            string c = i % 5 == 0 ? Quote($"line1\nline2 {i}") : $"x{i}";
            text.Append(a).Append(',').Append(b).Append(',').Append(c);
            if (i < BaseRowCount - 1)
            {
                text.Append(i % 2 == 0 ? "\r\n" : "\n");
            }
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

    private sealed class RowComparer : IEqualityComparer<List<string>>
    {
        public bool Equals(List<string>? x, List<string>? y) => x is not null && y is not null && x.SequenceEqual(y);

        public int GetHashCode(List<string> obj) => obj.Count;
    }
}
