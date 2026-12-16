using Csvedit.Core.Csv;
using Csvedit.Core.Document;

namespace Csvedit.Core.Tests.Document;

/// <summary>
/// <see cref="CsvDocument.InsertColumnsAsync"/> and <see cref="CsvDocument.DeleteColumnsAsync"/>: the header is transformed and the skipped
/// lines are not, a file without a header, a new file, unsaved edits, undo and redo, cancellation, refusal of hidden fields, progress and
/// argument checks. The expected rows and bytes are written out by hand.
/// </summary>
public sealed class ColumnsTests
{
    private static readonly CsvLayout Layout = new(',', 0, true, CsvEncoding.Utf8, "\n", QuoteAll: false);

    private static readonly CsvLayout NewLayout = new(',', 0, false, CsvEncoding.Utf8, "\n", QuoteAll: false);

    private static DocumentOptions Options(TempFolder dir) =>
        new() { TempRoot = dir.File("temp"), OverlayBudgetBytes = 32L * 1024 * 1024, DiskBudgetBytes = 1L << 40 };

    private static CsvDocument Open(TempFolder dir, PostQueue queue, string content, CsvLayout? layout = null)
    {
        string path = dir.File("data.csv");
        File.WriteAllText(path, content);
        CsvDocument document = CsvDocument.Open(path, layout ?? Layout, queue.Post, Options(dir));
        queue.WaitUntil(() => document.Index.Complete);
        return document;
    }

    private static List<string[]> Rows(CsvDocument document) =>
        Enumerable.Range(0, document.RowCount).Select(row => document.Rows.Fields(row).ToArray()).ToList();

    private static void SetCell(CsvDocument document, int row, int column, string value) =>
        document.Edit(overlay => overlay.SetCells(row, column, [[value]]));

    /// <summary>Saves and waits for the save and the re-index; returns the saved file's text.</summary>
    private static string Saved(CsvDocument document, PostQueue queue)
    {
        queue.Await(document.SaveAsync());
        queue.WaitUntil(() => document.Index.Complete);
        return File.ReadAllText(document.Path);
    }

    private static string[] TempDataFiles(TempFolder dir)
    {
        string root = dir.File("temp");
        return Directory.Exists(root) ? Directory.GetFiles(root, "*.csv", SearchOption.AllDirectories) : [];
    }

    [Fact]
    public async Task Insert_transforms_the_header_as_well_as_the_data_rows()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "a,b\nx,y\nz,w\n");

        Task<long> task = document.InsertColumnsAsync(1, 1);
        queue.Await(task);

        Assert.Equal(3, await task);
        Assert.Equal(new[] { "a", "", "b" }, document.Rows.HeaderFields);
        Assert.Equal(new[] { new[] { "x", "", "y" }, new[] { "z", "", "w" } }, Rows(document));
        Assert.Equal("a,,b\nx,,y\nz,,w\n", Saved(document, queue));
    }

    [Fact]
    public void Delete_transforms_the_header_as_well_as_the_data_rows()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "a,b,c\n1,2,3\n");

        queue.Await(document.DeleteColumnsAsync(new[] { 1 }));

        Assert.Equal(new[] { "a", "c" }, document.Rows.HeaderFields);
        Assert.Equal(new[] { new[] { "1", "3" } }, Rows(document));
        Assert.Equal("a,c\n1,3\n", Saved(document, queue));
    }

    [Fact]
    public void Skipped_lines_stay_raw_and_are_not_transformed()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        var layout = new CsvLayout(',', 1, true, CsvEncoding.Utf8, "\n", QuoteAll: false);
        using CsvDocument document = Open(dir, queue, "meta,1\na,b\nx,y\n", layout);

        queue.Await(document.InsertColumnsAsync(1, 1));

        Assert.Equal(new[] { "a", "", "b" }, document.Rows.HeaderFields);
        Assert.Equal("meta,1\na,,b\nx,,y\n", Saved(document, queue));
    }

    [Fact]
    public void Without_a_header_every_record_is_a_data_row()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        var layout = new CsvLayout(',', 0, false, CsvEncoding.Utf8, "\n", QuoteAll: false);
        using CsvDocument document = Open(dir, queue, "x,y\n1,2\n", layout);

        queue.Await(document.InsertColumnsAsync(2, 1));

        Assert.Equal(new[] { new[] { "x", "y", "" }, new[] { "1", "2", "" } }, Rows(document));
        Assert.Equal("x,y,\n1,2,\n", Saved(document, queue));
    }

    [Fact]
    public void A_new_file_gets_the_inserted_field_and_saves_it()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = CsvDocument.CreateNew(dir.File("new.csv"), NewLayout, queue.Post, Options(dir));
        document.Edit(overlay =>
        {
            overlay.SetCells(0, 0, [["a"]]);
            overlay.InsertRows(1, 1);
            overlay.SetCells(1, 0, [["b"]]);
        });

        queue.Await(document.InsertColumnsAsync(1, 1));

        Assert.Equal(new[] { new[] { "a", "" }, new[] { "b", "" } }, Rows(document));
        Assert.Equal("a,\nb,\n", Saved(document, queue));
    }

    [Fact]
    public void Operations_with_unsaved_edits_write_the_edits_first()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "a,b\nx,y\n");
        SetCell(document, 0, 0, "q");

        queue.Await(document.InsertColumnsAsync(1, 1));

        Assert.Equal(new[] { "a", "", "b" }, document.Rows.HeaderFields);
        Assert.Equal(new[] { new[] { "q", "", "y" } }, Rows(document));
        Assert.Equal("a,,b\nq,,y\n", Saved(document, queue));
    }

    [Fact]
    public void Undo_and_redo_return_to_the_state_before_and_reapply_the_insert()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "a,b\nx,y\n");

        queue.Await(document.InsertColumnsAsync(1, 1));
        Assert.True(document.IsDirty);

        Assert.True(document.Undo());
        Assert.Equal(new[] { "a", "b" }, document.Rows.HeaderFields);
        Assert.Equal(new[] { new[] { "x", "y" } }, Rows(document));
        Assert.False(document.IsDirty);

        Assert.True(document.Redo());
        Assert.Equal(new[] { "a", "", "b" }, document.Rows.HeaderFields);
        Assert.Equal(new[] { new[] { "x", "", "y" } }, Rows(document));
    }

    [Fact]
    public void Undo_after_an_insert_with_unsaved_edits_returns_to_the_edits()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "a,b\nx,y\n");
        SetCell(document, 0, 0, "q");

        queue.Await(document.DeleteColumnsAsync(new[] { 0 }));
        Assert.Equal(new[] { new[] { "y" } }, Rows(document));

        Assert.True(document.Undo());
        Assert.Equal(new[] { new[] { "q", "y" } }, Rows(document));
        Assert.True(document.Undo());
        Assert.Equal(new[] { new[] { "x", "y" } }, Rows(document));
    }

    [Fact]
    public void A_cancelled_insert_leaves_the_document_unchanged()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "a,b\nx,y\n");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Task task = document.InsertColumnsAsync(1, 1, cancellation: cancel.Token);

        Assert.ThrowsAny<OperationCanceledException>(() => queue.Await(task));
        Assert.False(document.IsBusy);
        Assert.False(document.IsDirty);
        Assert.Equal(new[] { "a", "b" }, document.Rows.HeaderFields);
        Assert.Equal(new[] { new[] { "x", "y" } }, Rows(document));
        Assert.False(document.Undo());
        Assert.Empty(TempDataFiles(dir));
    }

    [Fact]
    public void A_record_with_hidden_fields_refuses_the_insert_and_leaves_the_document_unchanged()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        string wide = string.Join(",", Enumerable.Range(0, 1001).Select(i => "k" + i));
        string content = "a,b\n" + wide + "\n";
        using CsvDocument document = Open(dir, queue, content);

        Task task = document.InsertColumnsAsync(0, 1);

        var ex = Assert.Throws<CsvEditException>(() => queue.Await(task));
        Assert.Equal("Row 1 has more than 1,000 fields; columns cannot be inserted or deleted.", ex.Message);
        Assert.False(document.IsBusy);
        Assert.False(document.IsDirty);
        Assert.Equal(new[] { "a", "b" }, document.Rows.HeaderFields);
        Assert.False(document.Undo());
        Assert.Empty(TempDataFiles(dir));
        Assert.Equal(content, File.ReadAllText(document.Path));
    }

    [Fact]
    public void A_header_with_hidden_fields_is_named_as_the_header()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        string wide = string.Join(",", Enumerable.Range(0, 1001).Select(i => "h" + i));
        using CsvDocument document = Open(dir, queue, wide + "\nx,y\n");

        Task task = document.DeleteColumnsAsync(new[] { 0 });

        var ex = Assert.Throws<CsvEditException>(() => queue.Await(task));
        Assert.Equal("The header has more than 1,000 fields; columns cannot be inserted or deleted.", ex.Message);
        Assert.False(document.IsBusy);
        Assert.False(document.Undo());
    }

    [Fact]
    public void Without_a_header_the_refused_record_is_numbered_as_data_row_one_more()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        var layout = new CsvLayout(',', 0, false, CsvEncoding.Utf8, "\n", QuoteAll: false);
        string wide = string.Join(",", Enumerable.Range(0, 1001).Select(i => "k" + i));
        using CsvDocument document = Open(dir, queue, "x,y\n" + wide + "\n", layout);

        Task task = document.InsertColumnsAsync(0, 1);

        var ex = Assert.Throws<CsvEditException>(() => queue.Await(task));
        Assert.Equal("Row 2 has more than 1,000 fields; columns cannot be inserted or deleted.", ex.Message);
        Assert.False(document.IsBusy);
        Assert.False(document.Undo());
    }

    [Fact]
    public void A_malformed_row_with_a_truncated_value_is_named_by_its_data_row()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        string content = "a,b\n\"bad," + new string('x', 40_000) + "\n";
        using CsvDocument document = Open(dir, queue, content);

        Task task = document.InsertColumnsAsync(0, 1);

        var ex = Assert.Throws<CsvEditException>(() => queue.Await(task));
        Assert.Equal("Row 1 is malformed and has a value longer than 32,767 characters; its columns cannot be changed.", ex.Message);
        Assert.False(document.IsBusy);
        Assert.False(document.Undo());
    }

    [Fact]
    public void Progress_is_posted_to_the_ui_thread_every_thousand_records()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, string.Concat(Enumerable.Repeat("a,b\n", 2500)));
        var reported = new List<long>();

        queue.Await(document.InsertColumnsAsync(1, 1, progress: reported.Add));

        Assert.Equal(new long[] { 1000, 2000 }, reported);
    }

    [Fact]
    public void Invalid_arguments_are_refused_before_anything_starts()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "a,b\n");

        // The checks are synchronous: the call throws instead of returning a task.
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = document.InsertColumnsAsync(-1, 1); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = document.InsertColumnsAsync(0, 0); });
        Assert.Throws<ArgumentNullException>(() => { _ = document.DeleteColumnsAsync(null!); });
        Assert.Throws<ArgumentException>(() => { _ = document.DeleteColumnsAsync(Array.Empty<int>()); });
        Assert.Throws<ArgumentException>(() => { _ = document.DeleteColumnsAsync(new[] { 1, 0 }); });
        Assert.Throws<ArgumentException>(() => { _ = document.DeleteColumnsAsync(new[] { 0, 0 }); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = document.DeleteColumnsAsync(new[] { -1 }); });
        Assert.False(document.IsBusy);
        Assert.False(document.IsDirty);
    }
}
