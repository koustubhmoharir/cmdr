using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

/// <summary>
/// <see cref="CsvFile.InsertColumns"/> and <see cref="CsvFile.DeleteColumns"/> in the stream form: the raw copy of unchanged records and of
/// surviving fields, the terminators, the quoting, the malformed and truncated rules, the refusal of hidden fields, cancellation and progress.
/// The expected bytes are written out by hand.
/// </summary>
public class CsvColumnsTests
{
    private static (byte[] Bytes, long Rows) Insert(string text, int at, int count, CsvEncoding e = CsvEncoding.Utf8, long start = 0, bool quoteAll = false)
    {
        using var source = Stream(text, e);
        using var target = new MemoryStream();
        long rows = CsvFile.InsertColumns(source, target, Format(e) with { QuoteAll = quoteAll }, start, at, count);
        return (target.ToArray(), rows);
    }

    private static string InsertText(string text, int at, int count, CsvEncoding e = CsvEncoding.Utf8) =>
        Decode(Insert(text, at, count, e).Bytes, e);

    private static (byte[] Bytes, long Rows) Delete(string text, int[] columns, CsvEncoding e = CsvEncoding.Utf8, long start = 0)
    {
        using var source = Stream(text, e);
        using var target = new MemoryStream();
        long rows = CsvFile.DeleteColumns(source, target, Format(e), start, columns);
        return (target.ToArray(), rows);
    }

    private static string DeleteText(string text, params int[] columns) => Decode(Delete(text, columns).Bytes, CsvEncoding.Utf8);

    [Fact]
    public void Insert_at_0_puts_the_new_field_before_every_record()
    {
        Assert.Equal(",a,b\n,c,d\n", InsertText("a,b\nc,d\n", 0, 1));
    }

    [Fact]
    public void Insert_in_the_middle_splits_the_record_at_the_column()
    {
        Assert.Equal("a,,b\nc,,d\n", InsertText("a,b\nc,d\n", 1, 1));
    }

    [Fact]
    public void A_record_with_exactly_at_fields_gets_the_new_field_after_its_last_field()
    {
        // The one-field record has exactly at fields, so it gets the new field; the wider one is split as before.
        Assert.Equal("a,\nb,,c\n", InsertText("a\nb,c\n", 1, 1));
    }

    [Fact]
    public void Insert_at_the_width_of_every_record_appends_after_the_last_field()
    {
        Assert.Equal("a,b,\n", InsertText("a,b\n", 2, 1));
    }

    [Fact]
    public void Records_shorter_than_at_are_copied_byte_for_byte()
    {
        // The quoted one-field record has 1 field, so at 2 leaves it raw, quotes and all; the other is 3 fields wide.
        const string text = "\"q\"\"x\"\nb,c,d\n";

        Assert.Equal("\"q\"\"x\"\nb,c,,d\n", InsertText(text, 2, 1));
    }

    [Fact]
    public void Insert_counts_the_changed_records()
    {
        var (_, rows) = Insert("a\nb,c\n", at: 2, count: 1);

        Assert.Equal(1, rows);
    }

    [Fact]
    public void Insert_several_fields_at_once()
    {
        Assert.Equal("a,,,b\n", InsertText("a,b\n", 1, 2));
    }

    [Fact]
    public void A_quoted_field_stays_quoted_as_it_is_in_the_file()
    {
        Assert.Equal("\"x\",,y\n", InsertText("\"x\",y\n", 1, 1));
    }

    [Fact]
    public void A_surviving_field_keeps_its_raw_quoting_and_content()
    {
        // "a ""q""" is written as in the file, as is the unquoted field after it.
        Assert.Equal("\"a \"\"q\"\"\",,plain\n", InsertText("\"a \"\"q\"\"\",plain\n", 1, 1));
    }

    [Fact]
    public void A_new_field_is_quoted_when_the_format_quotes_all()
    {
        var (bytes, _) = Insert("a,b\n", at: 1, count: 1, quoteAll: true);

        Assert.Equal("a,\"\",b\n", Decode(bytes, CsvEncoding.Utf8));
    }

    [Fact]
    public void Surviving_fields_are_not_quoted_when_the_format_quotes_all()
    {
        var (bytes, _) = Insert("a,b\n", at: 2, count: 1, quoteAll: true);

        Assert.Equal("a,b,\"\"\n", Decode(bytes, CsvEncoding.Utf8));
    }

    [Fact]
    public void CRLF_and_LF_terminators_are_kept()
    {
        Assert.Equal(",a,b\r\n,c,d\n", InsertText("a,b\r\nc,d\n", 0, 1));
    }

    [Fact]
    public void A_last_record_without_a_terminator_stays_without_one()
    {
        Assert.Equal(",a,b\n,c,d", InsertText("a,b\nc,d", 0, 1));
    }

    [Fact]
    public void A_blank_line_is_one_empty_field_and_gets_a_second()
    {
        Assert.Equal(",a\n,\n,b\n", InsertText("a\n\nb\n", 0, 1));
    }

    [Fact]
    public void Delete_one_column()
    {
        Assert.Equal("a,c\n1,3\n", DeleteText("a,b,c\n1,2,3\n", 1));
    }

    [Fact]
    public void Delete_several_columns()
    {
        Assert.Equal("b\n2\n", DeleteText("a,b,c\n1,2,3\n", 0, 2));
    }

    [Fact]
    public void Delete_all_columns_leaves_each_record_as_an_empty_quoted_field()
    {
        Assert.Equal("\"\"\n\"\"\n", DeleteText("a,b,c\n1,2,3\n", 0, 1, 2));
    }

    [Fact]
    public void Deleting_from_a_blank_line_writes_it_as_an_empty_quoted_field()
    {
        Assert.Equal("b\n\"\"\n", DeleteText("a,b\n\n", 0));
    }

    [Fact]
    public void Delete_where_some_records_are_shorter_than_the_column_leaves_them_raw()
    {
        Assert.Equal("a,b\n1\n4,5\n", DeleteText("a,b,c\n1\n4,5,6\n", 2));
    }

    [Fact]
    public void A_record_with_none_of_the_deleted_columns_is_copied_raw()
    {
        Assert.Equal("\"k\"\"x\",1\nq,2\n", DeleteText("\"k\"\"x\",1\nq,2,3\n", 2));
    }

    [Fact]
    public void A_surviving_quoted_field_keeps_its_quotes_when_a_neighbour_is_deleted()
    {
        Assert.Equal("\"a \"\"x\"\"\",c\n", DeleteText("\"a \"\"x\"\"\",b,c\n", 1));
    }

    [Fact]
    public void Delete_keeps_CRLF_and_a_missing_last_terminator()
    {
        Assert.Equal("b\r\nd", Decode(Delete("a,b\r\nc,d", new[] { 0 }).Bytes, CsvEncoding.Utf8));
    }

    [Fact]
    public void Delete_counts_the_changed_records()
    {
        var (_, rows) = Delete("a,b\nc\nd,e\n", new[] { 1 });

        Assert.Equal(2, rows);
    }

    [Fact]
    public void A_malformed_record_is_written_well_formed_with_its_fields_formatted_from_their_values()
    {
        // The first record's value is bx, written from the value without the stray quote of the source. Like WriteEditedRow, the field keeps
        // the quoting it had in the file, so it is quoted again.
        Assert.Equal("\"bx\",,c\nd,,e\n", InsertText("\"b\"x,c\nd,e\n", 1, 1));
    }

    [Fact]
    public void An_unclosed_quote_is_written_as_a_quoted_value_with_its_quote_doubled()
    {
        Assert.Equal("\"\"\"bad\",,x\nd,,e\n", InsertText("\"bad,x\nd,e\n", 1, 1));
    }

    [Fact]
    public void A_malformed_record_with_none_of_the_deleted_columns_is_copied_raw()
    {
        Assert.Equal("\"bad,x\nd,e\n", DeleteText("\"bad,x\nd,e,f\n", 2));
    }

    [Fact]
    public void A_malformed_record_that_must_change_with_a_truncated_value_is_refused()
    {
        string text = "\"bad," + new string('x', 40_000) + "\n";
        using var source = Stream(text, CsvEncoding.Utf8);
        using var target = new MemoryStream();

        var ex = Assert.Throws<CsvColumnsException>(() => CsvFile.InsertColumns(source, target, Format(CsvEncoding.Utf8), 0, 0, 1));

        Assert.Equal(0, ex.Record);
        Assert.Equal(CsvColumnsProblem.TruncatedMalformed, ex.Problem);
    }

    [Fact]
    public void A_malformed_record_whose_truncated_value_is_deleted_is_written_without_refusal()
    {
        // Naively split, the fields are "\"bad", "x" and the truncated value (column 2). Deleting column 2 removes the value, so nothing is lost.
        string text = "\"bad,x," + new string('x', 40_000) + "\n";
        var (bytes, rows) = Delete(text, new[] { 2 });

        Assert.Equal("\"\"\"bad\",x\n", Decode(bytes, CsvEncoding.Utf8));
        Assert.Equal(1, rows);
    }

    [Fact]
    public void A_malformed_record_whose_truncated_value_survives_a_delete_is_refused()
    {
        string text = "\"bad,x," + new string('x', 40_000) + "\n";
        using var source = Stream(text, CsvEncoding.Utf8);
        using var target = new MemoryStream();

        var ex = Assert.Throws<CsvColumnsException>(() => CsvFile.DeleteColumns(source, target, Format(CsvEncoding.Utf8), 0, new[] { 0 }));

        Assert.Equal(0, ex.Record);
        Assert.Equal(CsvColumnsProblem.TruncatedMalformed, ex.Problem);
    }

    [Fact]
    public void A_truncated_field_of_a_well_formed_record_moves_with_its_column_unchanged()
    {
        string big = new string('x', 40_000);

        Assert.Equal("," + big + ",b\n", Decode(Insert(big + ",b\n", 0, 1).Bytes, CsvEncoding.Utf8));
    }

    [Fact]
    public void A_record_with_hidden_fields_refuses_the_insert_with_its_record_number()
    {
        string wide = string.Join(",", Enumerable.Range(0, 101).Select(i => "k" + i));
        using var source = Stream("a,b\n" + wide + "\n", CsvEncoding.Utf8);
        using var target = new MemoryStream();

        var ex = Assert.Throws<CsvColumnsException>(() => CsvFile.InsertColumns(source, target, Format(CsvEncoding.Utf8), 0, 0, 1));

        Assert.Equal(1, ex.Record);
        Assert.Equal(CsvColumnsProblem.HiddenFields, ex.Problem);
    }

    [Fact]
    public void A_record_with_hidden_fields_refuses_the_delete_with_its_record_number()
    {
        string wide = string.Join(",", Enumerable.Range(0, 101).Select(i => "k" + i));
        using var source = Stream(wide + "\n", CsvEncoding.Utf8);
        using var target = new MemoryStream();

        var ex = Assert.Throws<CsvColumnsException>(() => CsvFile.DeleteColumns(source, target, Format(CsvEncoding.Utf8), 0, new[] { 0 }));

        Assert.Equal(0, ex.Record);
        Assert.Equal(CsvColumnsProblem.HiddenFields, ex.Problem);
    }

    [Fact]
    public void The_refused_record_is_counted_from_start_so_a_later_start_gives_a_smaller_record()
    {
        string wide = string.Join(",", Enumerable.Range(0, 101).Select(i => "k" + i));
        const string prefix = "meta\na,b\n";
        using var source = Stream(prefix + wide + "\n", CsvEncoding.Utf8);
        using var target = new MemoryStream();

        // Start after "meta", so the header-like "a,b" is record 0 and the wide record is record 1.
        var ex = Assert.Throws<CsvColumnsException>(() => CsvFile.InsertColumns(source, target, Format(CsvEncoding.Utf8),
            Offset(CsvEncoding.Utf8, "meta\n"), 0, 1));

        Assert.Equal(1, ex.Record);
    }

    [Fact]
    public void Content_before_start_is_copied_raw_and_the_records_from_start_are_transformed()
    {
        const string text = "meta,x\nid\na,b\n";
        long start = Offset(CsvEncoding.Utf8, "meta,x\n");

        var (bytes, _) = Insert(text, at: 0, count: 1, start: start);

        Assert.Equal("meta,x\n,id\n,a,b\n", Decode(bytes, CsvEncoding.Utf8));
    }

    [Fact]
    public void Cancelled_insert_throws_before_writing_any_record()
    {
        using var source = Stream("a,b\n", CsvEncoding.Utf8);
        using var target = new MemoryStream();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() => CsvFile.InsertColumns(source, target, Format(CsvEncoding.Utf8), 0, 0, 1, cancelled.Token));
    }

    [Fact]
    public void Cancellation_is_checked_every_thousand_records()
    {
        string text = string.Concat(Enumerable.Repeat("a,b\n", 3000));
        using var source = Stream(text, CsvEncoding.Utf8);
        using var target = new MemoryStream();
        using var cancel = new CancellationTokenSource();
        var reported = new List<long>();

        Assert.Throws<OperationCanceledException>(() => CsvFile.InsertColumns(source, target, Format(CsvEncoding.Utf8), 0, 1, 1,
            cancel.Token, progress: rows =>
            {
                reported.Add(rows);
                cancel.Cancel();
            }));

        Assert.Equal(new long[] { 1000 }, reported);
    }

    [Fact]
    public void Progress_is_reported_every_thousand_records_with_the_number_read()
    {
        string text = string.Concat(Enumerable.Repeat("a,match\n", 2500));
        var reported = new List<long>();
        using var source = Stream(text, CsvEncoding.Utf8);
        using var target = new MemoryStream();

        CsvFile.DeleteColumns(source, target, Format(CsvEncoding.Utf8), 0, new[] { 1 }, progress: reported.Add);

        Assert.Equal(new long[] { 1000, 2000 }, reported);
    }

    [Theory]
    [InlineData(CsvEncoding.Utf8)]
    [InlineData(CsvEncoding.Utf8Bom)]
    [InlineData(CsvEncoding.Utf16LE)]
    [InlineData(CsvEncoding.Utf16BE)]
    public void Insert_and_delete_work_in_the_file_encoding_and_keep_the_bom(CsvEncoding e)
    {
        Assert.Equal(Bytes(",a,b\r\n,é,d\n", e), Insert("a,b\r\né,d\n", 0, 1, e).Bytes);
        Assert.Equal(Bytes("a,c\n1,3", e), Delete("a,b,c\n1,2,3", new[] { 1 }, e).Bytes);
    }

    [Fact]
    public void Insert_rejects_a_negative_column_and_a_count_below_one()
    {
        using var source = Stream("a\n", CsvEncoding.Utf8);
        using var target = new MemoryStream();
        var format = Format(CsvEncoding.Utf8);

        Assert.Throws<ArgumentOutOfRangeException>(() => CsvFile.InsertColumns(source, target, format, 0, -1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => CsvFile.InsertColumns(source, target, format, 0, 0, 0));
    }

    [Theory]
    [InlineData(new int[0])]
    [InlineData(new[] { 1, 0 })]
    [InlineData(new[] { 1, 1 })]
    public void Delete_rejects_an_empty_unsorted_or_repeated_list(int[] columns)
    {
        using var source = Stream("a,b\n", CsvEncoding.Utf8);
        using var target = new MemoryStream();

        Assert.Throws<ArgumentException>(() => CsvFile.DeleteColumns(source, target, Format(CsvEncoding.Utf8), 0, columns));
    }

    [Fact]
    public void Delete_rejects_a_negative_column()
    {
        using var source = Stream("a,b\n", CsvEncoding.Utf8);
        using var target = new MemoryStream();

        Assert.Throws<ArgumentOutOfRangeException>(() => CsvFile.DeleteColumns(source, target, Format(CsvEncoding.Utf8), 0, new[] { -1 }));
    }
}
