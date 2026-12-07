using System.Text;
using Csvedit.Core.Csv;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

/// <summary>
/// Compares the record and physical-line parsing with ReferenceParser, the original per-unit implementation
/// kept in this project, on random content longer than several 64 KB windows. The reference output is normalised to
/// the limits of CsvLimits (fields past MaxFields, values past MaxFieldChars) before it is compared.
/// </summary>
public class CsvParserDifferentialTests
{
    private const int Rounds = 8;
    private const int MinChars = 220_000;

    private static readonly string[] Atoms = ["abc", "", " x ", "é", "中文", "\U0001F600", "a\"b", "q"];
    private static readonly string[] BodyAtoms = ["abc", ",", ";", "\t", "|", "\r", "\n", "\r\n", "\"\"", "é", "中", "\U0001F600", "xy"];

    public static IEnumerable<object[]> Encodings =>
        Enum.GetValues<CsvEncoding>().Select(e => new object[] { e });

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Random_content_matches_the_reference_parser(CsvEncoding e)
    {
        char[] delimiters = [',', ';', '\t', '|'];
        var random = new Random(20261109 + (int)e);
        for (int round = 0; round < Rounds; round++)
        {
            char delimiter = delimiters[round % delimiters.Length];
            string text = RandomCsv(random, delimiter, MinChars);
            byte[] bytes = Bytes(text, e);
            var format = new CsvFormat(e, delimiter);
            int bom = CsvFile.BomLength(e), unit = CsvUnitReader.UnitSize(e);

            AssertSameRecords(bytes, format, bom);
            AssertSameLines(bytes, e, bom);

            var page = CsvFile.ReadRecords(new MemoryStream(bytes, writable: false), format, 0, int.MaxValue);
            AssertSameList(ReferenceRecords(bytes, format, bom), page.Records, "CsvFile.ReadRecords");

            // Start at arbitrary code unit boundaries, including inside quoted fields.
            long units = (bytes.Length - bom) / unit;
            for (int i = 0; i < 4; i++)
            {
                long start = bom + unit * random.NextInt64(0, units);
                AssertSameRecords(bytes, format, start);
                AssertSameLines(bytes, e, start);
            }
        }
    }

    /// <summary>Random CSV text: fields plain, quoted (with escapes, delimiters, line breaks), junk after a quote, long, and empty lines.</summary>
    private static string RandomCsv(Random random, char delimiter, int minChars)
    {
        var sb = new StringBuilder(minChars + 1024);
        while (sb.Length < minChars)
        {
            int fields = random.Next(1, 6);
            for (int f = 0; f < fields; f++)
            {
                if (f > 0) sb.Append(delimiter);
                sb.Append(RandomField(random, delimiter));
            }
            sb.Append(RandomBreak(random));
        }
        if (random.Next(3) == 0) sb.Append('"').Append(RandomBody(random, delimiter, 40));   // an unclosed quote near the end
        else if (random.Next(2) == 0) sb.Append(RandomBreak(random));
        return sb.ToString();
    }

    private static string RandomField(Random random, char delimiter)
    {
        switch (random.Next(14))
        {
            case 0: case 1: case 2: case 3:
                return Atoms[random.Next(Atoms.Length)] + Atoms[random.Next(Atoms.Length)];
            case 4: case 5: case 6:
                return "\"" + RandomBody(random, delimiter, random.Next(0, 12)) + "\"";
            case 7:
                return "\"ab\"" + Atoms[random.Next(Atoms.Length)];   // text after a closing quote
            case 8:
                return "";
            case 9:
                return new string('x', random.Next(0, 3000));   // long runs cross window boundaries
            case 10:
                return "\"" + new string('y', random.Next(0, 70_000)) + "\"";
            case 11:
                return random.Next(3000) == 0 ? "\"" + RandomBody(random, delimiter, 30) : "z";   // rarely an unclosed quote in the middle
            default:
                return Atoms[random.Next(Atoms.Length)];
        }
    }

    private static string RandomBody(Random random, char delimiter, int atoms)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < atoms; i++)
        {
            string atom = BodyAtoms[random.Next(BodyAtoms.Length)];
            sb.Append(random.Next(4) == 0 ? delimiter.ToString() : atom);
        }
        return sb.ToString();
    }

    private static string RandomBreak(Random random) => random.Next(20) switch
    {
        < 8 => "\n",
        < 13 => "\r\n",
        < 16 => "\r",
        _ => "\n\n",   // an empty line
    };

    private static List<CsvRecord> ReferenceRecords(byte[] bytes, CsvFormat format, long start)
    {
        var r = new ReferenceUnitReader(new MemoryStream(bytes, writable: false), format.Encoding, start);
        var records = new List<CsvRecord>();
        while (r.HasUnit) records.Add(WithLimits(ReferenceParser.ReadRecord(r, format)));
        return records;
    }

    /// <summary>The reference record with the limits applied: fields past MaxFields are hidden and values are cut.</summary>
    private static CsvRecord WithLimits(CsvRecord record)
    {
        int count = Math.Min(record.Fields.Length, CsvLimits.MaxFields);
        var fields = new string[count];
        var truncated = new List<int>();
        for (int i = 0; i < count; i++)
        {
            var (text, cut) = Cut(record.Fields[i]);
            fields[i] = text;
            if (cut) truncated.Add(i);
        }
        return record with { Fields = fields, Truncated = truncated.ToArray(), HiddenFields = record.Fields.Length - count };
    }

    /// <summary>The text cut at MaxFieldChars chars, one char earlier when that would leave a high surrogate.</summary>
    private static (string Text, bool Cut) Cut(string text)
    {
        if (text.Length <= CsvLimits.MaxFieldChars) return (text, false);
        int n = CsvLimits.MaxFieldChars;
        if (char.IsHighSurrogate(text[n - 1])) n--;
        return (text[..n], true);
    }

    private static void AssertSameRecords(byte[] bytes, CsvFormat format, long start)
    {
        var expected = ReferenceRecords(bytes, format, start);
        var r = new CsvUnitReader(new MemoryStream(bytes, writable: false), format.Encoding, start);
        var actual = new List<CsvRecord>();
        while (r.HasUnit) actual.Add(CsvParser.ReadRecord(r, format));
        AssertSameList(expected, actual, $"CsvParser from {start}");
    }

    private static void AssertSameLines(byte[] bytes, CsvEncoding e, long start)
    {
        var lines = CsvFile.ReadLines(new MemoryStream(bytes, writable: false), e, start, int.MaxValue);
        var reference = new ReferenceUnitReader(new MemoryStream(bytes, writable: false), e, start);
        var sink = new MemoryStream();
        int i = 0;
        while (reference.HasUnit)
        {
            long lineStart = reference.Pos;
            var (text, _) = ReferenceParser.ReadPhysicalLine(reference, e, sink);
            var (expected, cut) = Cut(text);
            Assert.True(i < lines.Count, $"Line {i}: missing from ReadLines.");
            Assert.Equal(lineStart, lines[i].Start);
            Assert.Equal(reference.Pos, lines[i].End);
            Assert.True(expected == lines[i].Text, $"Line {i} from {start} differs.");
            Assert.Equal(cut, lines[i].Truncated);
            i++;
        }
        Assert.Equal(i, lines.Count);
    }

    private static void AssertSameList(IReadOnlyList<CsvRecord> expected, IReadOnlyList<CsvRecord> actual, string context)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
            AssertSameRecord(expected[i], actual[i], $"{context}, record {i}");
    }

    /// <summary>Compares every field of a record without printing huge strings on failure.</summary>
    private static void AssertSameRecord(CsvRecord expected, CsvRecord actual, string context)
    {
        Assert.Equal(expected.Start, actual.Start);
        Assert.Equal(expected.End, actual.End);
        Assert.Equal(expected.TerminatorLength, actual.TerminatorLength);
        Assert.Equal(expected.Error, actual.Error);
        Assert.Equal(expected.HiddenFields, actual.HiddenFields);
        Assert.Equal(expected.Truncated, actual.Truncated);
        Assert.Equal(expected.Fields.Length, actual.Fields.Length);
        for (int f = 0; f < expected.Fields.Length; f++)
            Assert.True(expected.Fields[f] == actual.Fields[f],
                $"{context}: field {f} differs (lengths {expected.Fields[f].Length} and {actual.Fields[f].Length}).");
    }
}
