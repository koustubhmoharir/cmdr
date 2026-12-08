using Csvedit.Core.Csv;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

public class CsvReplaceAllTests
{
    /// <summary>A file in its own folder, so the folder can be checked for leftover temp files. The folder is deleted when disposed.</summary>
    private sealed class FileInFolder : IDisposable
    {
        public FileInFolder(byte[] content)
        {
            Folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "csvreplaceall-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Folder);
            Path = System.IO.Path.Combine(Folder, "data.csv");
            File.WriteAllBytes(Path, content);
        }

        public string Folder { get; }

        public string Path { get; }

        public byte[] ReadAll() => File.ReadAllBytes(Path);

        public void Dispose()
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
        }
    }

    private static CsvSearch Contains(string text, IReadOnlyList<int>? columns = null) =>
        new(TestCsv.Pattern(text), columns);

    [Fact]
    public void Only_the_selected_columns_are_replaced()
    {
        using var file = new FileInFolder(Bytes("a,match,match\nmatch,b,c\n", CsvEncoding.Utf8));

        var result = CsvFile.ReplaceAll(file.Path, Format(CsvEncoding.Utf8), 0, Contains("match", new[] { 1 }), "X");

        Assert.Equal("a,X,match\nmatch,b,c\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(new CsvReplaceAllResult(1, 0) { CellsChanged = 1 }, result);
    }

    [Fact]
    public void Changed_rows_keep_their_terminators_and_unchanged_rows_keep_their_bytes()
    {
        const string text = "h\r\nx match\n\"q\rmatch\"\ry,match\r\nkeep,1\r\nlast,match";
        using var file = new FileInFolder(Bytes(text, CsvEncoding.Utf8));

        var result = CsvFile.ReplaceAll(file.Path, Format(CsvEncoding.Utf8), 0, Contains("match"), "X");

        Assert.Equal("h\r\nx X\n\"q\rX\"\ry,X\r\nkeep,1\r\nlast,X", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(new CsvReplaceAllResult(4, 0) { CellsChanged = 4 }, result);
    }

    [Fact]
    public void A_changed_field_containing_the_delimiter_is_quoted()
    {
        using var file = new FileInFolder(Bytes("x match,1\n", CsvEncoding.Utf8));

        CsvFile.ReplaceAll(file.Path, Format(CsvEncoding.Utf8), 0, Contains("match"), "m,n");

        Assert.Equal("\"x m,n\",1\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void Lines_before_start_are_untouched()
    {
        const string text = "meta match\nid,name\nx,match\n";
        using var file = new FileInFolder(Bytes(text, CsvEncoding.Utf8));
        long start = Offset(CsvEncoding.Utf8, "meta match\nid,name\n");

        var result = CsvFile.ReplaceAll(file.Path, Format(CsvEncoding.Utf8), start, Contains("match"), "X");

        Assert.Equal("meta match\nid,name\nx,X\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(1, result.RowsChanged);
    }

    [Fact]
    public void Malformed_rows_are_left_untouched_and_counted()
    {
        using var file = new FileInFolder(Bytes("a,match\n\"bad,match\nb,match\n", CsvEncoding.Utf8));

        var result = CsvFile.ReplaceAll(file.Path, Format(CsvEncoding.Utf8), 0, Contains("match"), "X");

        Assert.Equal("a,X\n\"bad,match\nb,X\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(new CsvReplaceAllResult(2, 1) { CellsChanged = 2 }, result);
    }

    [Fact]
    public void Malformed_rows_that_do_not_match_are_not_counted()
    {
        using var file = new FileInFolder(Bytes("\"bad\nok\n", CsvEncoding.Utf8));

        var result = CsvFile.ReplaceAll(file.Path, Format(CsvEncoding.Utf8), 0, Contains("zzz"), "X");

        Assert.Equal(new CsvReplaceAllResult(0, 0), result);
        Assert.Equal("\"bad\nok\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void Regex_replacement_supports_group_references()
    {
        using var file = new FileInFolder(Bytes("10-20,x\n30,y\n", CsvEncoding.Utf8));
        var search = new CsvSearch(TestCsv.Pattern(@"(\d+)-(\d+)", regex: true), null);

        var result = CsvFile.ReplaceAll(file.Path, Format(CsvEncoding.Utf8), 0, search, "$2-$1");

        Assert.Equal("20-10,x\n30,y\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(1, result.RowsChanged);
    }

    [Theory]
    [InlineData(CsvEncoding.Utf8)]
    [InlineData(CsvEncoding.Utf8Bom)]
    [InlineData(CsvEncoding.Utf16LE)]
    [InlineData(CsvEncoding.Utf16BE)]
    public void Text_is_replaced_in_the_file_encoding(CsvEncoding e)
    {
        using var file = new FileInFolder(Bytes("id,v\nA,match é\nB,ok\n", e));

        var result = CsvFile.ReplaceAll(file.Path, Format(e), 0, Contains("match"), "ok");

        Assert.Equal(Bytes("id,v\nA,ok é\nB,ok\n", e), file.ReadAll());
        Assert.Equal(1, result.RowsChanged);
    }

    [Fact]
    public void Cancelled_replace_all_leaves_the_file_identical_and_no_temp_file_behind()
    {
        var original = Bytes("a,match\nb,match\n", CsvEncoding.Utf8);
        using var file = new FileInFolder(original);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            CsvFile.ReplaceAll(file.Path, Format(CsvEncoding.Utf8), 0, Contains("match"), "X", cancelled.Token));

        Assert.Equal(original, file.ReadAll());
        Assert.Equal(new[] { file.Path }, Directory.GetFiles(file.Folder));
    }

    [Fact]
    public void A_record_with_truncated_and_hidden_fields_changes_only_its_matching_field()
    {
        // Field 0 matches; field 1 is truncated; field 110 is hidden and matches too, but is not reached.
        var fields = new List<string> { "match", new string('x', 40_000) };
        fields.AddRange(Enumerable.Range(2, 118).Select(i => i == 110 ? "match" : "k" + i));
        string line = string.Join(",", fields) + "\n";
        using var file = new FileInFolder(Bytes(line, CsvEncoding.Utf8));

        var result = CsvFile.ReplaceAll(file.Path, Format(CsvEncoding.Utf8), 0, Contains("match"), "X");

        Assert.Equal("X" + line[5..], Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(1, result.RowsChanged);
        Assert.Equal(0, result.MalformedSkipped);
        Assert.Equal(0, result.TruncatedSkipped);
    }

    [Fact]
    public void A_match_only_inside_a_truncated_value_leaves_the_record_untouched()
    {
        string text = "match" + new string('x', 40_000) + ",b\n";
        var original = Bytes(text, CsvEncoding.Utf8);
        using var file = new FileInFolder(original);

        var result = CsvFile.ReplaceAll(file.Path, Format(CsvEncoding.Utf8), 0, Contains("match"), "X");

        Assert.Equal(original, file.ReadAll());
        Assert.Equal(0, result.RowsChanged);
        Assert.Equal(1, result.TruncatedSkipped);
    }

    [Theory]
    [InlineData(CsvEncoding.Utf8)]
    [InlineData(CsvEncoding.Utf8Bom)]
    [InlineData(CsvEncoding.Utf16LE)]
    [InlineData(CsvEncoding.Utf16BE)]
    public void An_unchanged_quoted_field_keeps_its_quotes_in_a_changed_record(CsvEncoding e)
    {
        using var file = new FileInFolder(Bytes("\"a \"\"q\"\"\",match\n", e));

        var result = CsvFile.ReplaceAll(file.Path, Format(e), 0, Contains("match"), "X");

        Assert.Equal(Bytes("\"a \"\"q\"\"\",X\n", e), file.ReadAll());
        Assert.Equal(1, result.RowsChanged);
    }

    [Fact]
    public void Replace_all_leaves_no_temp_file_behind()
    {
        using var file = new FileInFolder(Bytes("a,match\n", CsvEncoding.Utf8));

        CsvFile.ReplaceAll(file.Path, Format(CsvEncoding.Utf8), 0, Contains("match"), "X");

        Assert.Equal(new[] { file.Path }, Directory.GetFiles(file.Folder));
    }

    /// <summary>Replaces in the stream form over the given records (the search matches "match", the replacement is "X").</summary>
    private static (string Text, CsvReplaceAllResult Result) ReplaceInRange(string text, long firstRecord, long count, CsvSearch? search = null)
    {
        using var source = Stream(text, CsvEncoding.Utf8);
        using var target = new MemoryStream();
        CsvReplaceAllResult result = CsvFile.ReplaceAll(source, target, Format(CsvEncoding.Utf8), 0, search ?? Contains("match"), "X",
            firstRecord: firstRecord, count: count);
        return (Decode(target.ToArray(), CsvEncoding.Utf8), result);
    }

    [Fact]
    public void A_range_changes_only_its_first_record()
    {
        var (text, result) = ReplaceInRange("a,match\nb,match\nc,match\n", firstRecord: 0, count: 1);

        Assert.Equal("a,X\nb,match\nc,match\n", text);
        Assert.Equal(new CsvReplaceAllResult(1, 0) { CellsChanged = 1 }, result);
    }

    [Fact]
    public void A_range_changes_only_a_middle_record()
    {
        var (text, result) = ReplaceInRange("a,match\nb,match\nc,match\n", firstRecord: 1, count: 1);

        Assert.Equal("a,match\nb,X\nc,match\n", text);
        Assert.Equal(new CsvReplaceAllResult(1, 0) { CellsChanged = 1 }, result);
    }

    [Fact]
    public void A_range_changes_only_its_last_record()
    {
        var (text, result) = ReplaceInRange("a,match\nb,match\nc,match\n", firstRecord: 2, count: 1);

        Assert.Equal("a,match\nb,match\nc,X\n", text);
        Assert.Equal(new CsvReplaceAllResult(1, 0) { CellsChanged = 1 }, result);
    }

    [Fact]
    public void A_range_of_two_records_from_the_middle_leaves_the_first_and_the_last_untouched()
    {
        var (text, result) = ReplaceInRange("a,match\nb,match\nc,match\nd,match\n", firstRecord: 1, count: 2);

        Assert.Equal("a,match\nb,X\nc,X\nd,match\n", text);
        Assert.Equal(2, result.RowsChanged);
    }

    [Fact]
    public void A_range_past_the_end_changes_nothing_and_copies_every_byte()
    {
        const string text = "a,match\nb,match\n";

        var (copy, result) = ReplaceInRange(text, firstRecord: 5, count: 3);

        Assert.Equal(text, copy);
        Assert.Equal(new CsvReplaceAllResult(0, 0), result);
    }

    [Fact]
    public void A_range_that_starts_inside_and_runs_past_the_end_changes_the_records_it_covers()
    {
        var (text, result) = ReplaceInRange("a,match\nb,match\n", firstRecord: 1, count: 10);

        Assert.Equal("a,match\nb,X\n", text);
        Assert.Equal(1, result.RowsChanged);
    }

    [Fact]
    public void Bytes_outside_the_range_are_copied_exactly_and_never_changed()
    {
        // Records 0 and 1 hold quotes, a bare CR and a match; only record 2 is in the range.
        const string text = "\"q\"\"x\",match\r\nkeep,\"a\rmatch\"\r\nb,match\r\n";

        var (copy, result) = ReplaceInRange(text, firstRecord: 2, count: 1);

        Assert.Equal("\"q\"\"x\",match\r\nkeep,\"a\rmatch\"\r\nb,X\r\n", copy);
        Assert.Equal(new CsvReplaceAllResult(1, 0) { CellsChanged = 1 }, result);
    }

    [Fact]
    public void A_malformed_record_outside_the_range_is_neither_changed_nor_counted()
    {
        const string text = "\"bad,match\na,match\n";

        var (copy, result) = ReplaceInRange(text, firstRecord: 1, count: 1);

        Assert.Equal("\"bad,match\na,X\n", copy);
        Assert.Equal(new CsvReplaceAllResult(1, 0) { CellsChanged = 1 }, result);
    }

    [Fact]
    public void CellsChanged_counts_every_changed_field_of_every_changed_record()
    {
        var (_, result) = ReplaceInRange("match,match,keep\nkeep,match,match\nkeep,keep,keep\n", firstRecord: 0, count: long.MaxValue);

        Assert.Equal(new CsvReplaceAllResult(2, 0) { CellsChanged = 4 }, result);
    }

    [Fact]
    public void Progress_is_reported_every_thousand_records_with_the_number_read()
    {
        string text = string.Concat(Enumerable.Repeat("a,match\n", 2500));
        var reported = new List<long>();
        using var source = Stream(text, CsvEncoding.Utf8);
        using var target = new MemoryStream();

        CsvFile.ReplaceAll(source, target, Format(CsvEncoding.Utf8), 0, Contains("match"), "X", progress: reported.Add);

        Assert.Equal(new long[] { 1000, 2000 }, reported);
    }
}
