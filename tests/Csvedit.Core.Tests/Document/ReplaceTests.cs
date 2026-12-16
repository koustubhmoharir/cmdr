using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Shared.Core;

namespace Csvedit.Core.Tests.Document;

/// <summary>
/// <see cref="CsvDocument.ReplaceAsync"/>: the small path (overlay edits, one undo step) and the large path (a transformed generation), the scope,
/// the rules for truncated values, malformed rows and inserted rows, the busy state, cancellation and timeouts, the no-match case, and the
/// property that both paths change the same cells. The expected bytes are written out by hand.
/// </summary>
public sealed class ReplaceTests
{
    private static readonly CsvLayout Layout = new(',', 0, true, CsvEncoding.Utf8, "\n", QuoteAll: false);

    // The timing-out pattern of the document search tests: the first alternative matches "match", the second stalls on a run of a's.
    private const string TimingOut = @"match|(a+)+\1b";

    // A budget of 64 bytes gives a limit of 16 bytes for the overlay edits, so any replace with a change is a generation.
    private const long LargeBudget = 64;

    private static DocumentOptions Options(TempFolder dir, long budget = Overlay.BudgetBytes) =>
        new() { TempRoot = dir.File("temp"), OverlayBudgetBytes = budget, DiskBudgetBytes = 1L << 40 };

    private static CsvDocument Open(TempFolder dir, PostQueue queue, string content, DocumentOptions options)
    {
        string path = dir.File("data.csv");
        File.WriteAllText(path, content);
        CsvDocument document = CsvDocument.Open(path, Layout, queue.Post, options);
        queue.WaitUntil(() => document.Index.Complete);
        return document;
    }

    private static SearchPattern Literal(string text, bool caseSensitive = true, bool wholeWord = false) =>
        SearchPattern.Create(new SearchQuery(text, caseSensitive, wholeWord, Regex: false), out _)!;

    private static SearchPattern AsRegex(string text) =>
        SearchPattern.Create(new SearchQuery(text, CaseSensitive: true, WholeWord: false, Regex: true), out _)!;

    private static ReplaceScope Scope(int firstRow, int rowCount, params int[] columns) => new(firstRow, rowCount, columns);

    /// <summary>Replaces and waits for the result on the UI thread.</summary>
    private static ReplaceResult Replace(CsvDocument document, PostQueue queue, SearchPattern pattern, string replacement, ReplaceScope scope)
    {
        Task<ReplaceResult> task = document.ReplaceAsync(pattern, replacement, scope);
        queue.Await(task);
        return task.Result;
    }

    /// <summary>Saves and waits for the save and the re-index; returns the saved file's text.</summary>
    private static string Saved(CsvDocument document, PostQueue queue)
    {
        queue.Await(document.SaveAsync());
        queue.WaitUntil(() => document.Index.Complete);
        return File.ReadAllText(document.Path);
    }

    /// <summary>The fields of every record of a text, as read by the CSV core.</summary>
    private static List<string[]> Records(string text) =>
        CsvFile.ReadRecords(new MemoryStream(Encoding.UTF8.GetBytes(text)), new CsvFormat(CsvEncoding.Utf8, ','), 0, int.MaxValue)
            .Records.Select(record => record.Fields).ToList();

    private static DocumentOptions SmallOptions(TempFolder dir) => Options(dir);

    private static DocumentOptions LargeOptions(TempFolder dir) => Options(dir, LargeBudget);

    // Three rows under the header "id,name,city"; "match" is in the header too, which is never replaced.
    private const string Cities = "id,match,city\n1,match,x\n2,y,match\n3,z,w\n";

    [Fact]
    public void A_replace_changes_the_matching_cells_in_one_step_and_saves_the_exact_bytes()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cities, SmallOptions(dir));

        ReplaceResult result = Replace(document, queue, Literal("match"), "M", Scope(0, 3, 0, 1, 2));

        Assert.Equal(new ReplaceResult(2, 2, 0, 0, AsGeneration: false), result);
        Assert.True(document.IsDirty);
        Assert.Equal("id,match,city\n1,M,x\n2,y,M\n3,z,w\n", Saved(document, queue));
    }

    [Fact]
    public void A_replace_is_undone_to_the_exact_original_bytes_and_redone_to_the_replaced_ones()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cities, SmallOptions(dir));
        Replace(document, queue, Literal("match"), "M", Scope(0, 3, 0, 1, 2));

        Assert.True(document.Undo());
        Assert.False(document.IsDirty);
        Assert.Equal(Cities, Saved(document, queue));

        using CsvDocument again = Open(dir, queue, Cities, SmallOptions(dir));
        Replace(again, queue, Literal("match"), "M", Scope(0, 3, 0, 1, 2));
        Assert.True(again.Undo());
        Assert.True(again.Redo());
        Assert.Equal("id,match,city\n1,M,x\n2,y,M\n3,z,w\n", Saved(again, queue));
    }

    [Fact]
    public void A_large_replace_saves_the_same_bytes_and_undoes_and_redoes_as_a_generation()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cities, LargeOptions(dir));

        ReplaceResult result = Replace(document, queue, Literal("match"), "M", Scope(0, 3, 0, 1, 2));

        Assert.Equal(new ReplaceResult(2, 2, 0, 0, AsGeneration: true), result);
        Assert.Equal("id,match,city\n1,M,x\n2,y,M\n3,z,w\n", Saved(document, queue));

        using CsvDocument undone = Open(dir, queue, Cities, LargeOptions(dir));
        Replace(undone, queue, Literal("match"), "M", Scope(0, 3, 0, 1, 2));
        Assert.True(undone.Undo());
        Assert.False(undone.IsDirty);
        Assert.Equal(Cities, Saved(undone, queue));

        using CsvDocument redone = Open(dir, queue, Cities, LargeOptions(dir));
        Replace(redone, queue, Literal("match"), "M", Scope(0, 3, 0, 1, 2));
        Assert.True(redone.Undo());
        Assert.True(redone.Redo());
        Assert.Equal("id,match,city\n1,M,x\n2,y,M\n3,z,w\n", Saved(redone, queue));
    }

    [Fact]
    public void The_selection_rectangle_changes_only_its_rows_and_its_column_and_never_the_header()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        const string text = "id,match,match\n1,match,match\n2,match,match\n3,match,match\n";
        using CsvDocument document = Open(dir, queue, text, SmallOptions(dir));

        ReplaceResult result = Replace(document, queue, Literal("match"), "X", Scope(1, 2, 1));

        Assert.Equal(new ReplaceResult(2, 2, 0, 0, AsGeneration: false), result);
        Assert.Equal("id,match,match\n1,match,match\n2,X,match\n3,X,match\n", Saved(document, queue));
    }

    [Fact]
    public void The_selection_rectangle_is_the_same_on_the_large_path()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        const string text = "id,match,match\n1,match,match\n2,match,match\n3,match,match\n";
        using CsvDocument document = Open(dir, queue, text, LargeOptions(dir));

        ReplaceResult result = Replace(document, queue, Literal("match"), "X", Scope(1, 2, 1));

        Assert.Equal(new ReplaceResult(2, 2, 0, 0, AsGeneration: true), result);
        Assert.Equal("id,match,match\n1,match,match\n2,X,match\n3,X,match\n", Saved(document, queue));
    }

    [Fact]
    public void The_header_is_never_replaced_when_every_column_is_in_scope()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "match,match\nmatch,x\n", SmallOptions(dir));

        ReplaceResult result = Replace(document, queue, Literal("match"), "M", Scope(0, 1, 0, 1));

        Assert.Equal(new ReplaceResult(1, 1, 0, 0, AsGeneration: false), result);
        Assert.Equal("match,match\nM,x\n", Saved(document, queue));
    }

    [Fact]
    public void A_quoted_field_keeps_its_quotes_and_a_changed_value_that_needs_them_is_quoted()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "id,name\n1,\"ann match\"\n2,\"a,match\"\n", SmallOptions(dir));

        Replace(document, queue, Literal("match"), "M", Scope(0, 2, 0, 1));

        Assert.Equal("id,name\n1,\"ann M\"\n2,\"a,M\"\n", Saved(document, queue));
    }

    [Fact]
    public void A_regex_replacement_supports_its_groups()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "id,v\n1,10-20\n2,30-40\n", SmallOptions(dir));

        Replace(document, queue, AsRegex(@"(\d+)-(\d+)"), "$2-$1", Scope(0, 2, 1));

        Assert.Equal("id,v\n1,20-10\n2,40-30\n", Saved(document, queue));
    }

    [Fact]
    public void A_case_insensitive_replace_matches_every_case()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "id,v\n1,Match\n2,match\n3,MATCH\n", SmallOptions(dir));

        ReplaceResult result = Replace(document, queue, Literal("match", caseSensitive: false), "X", Scope(0, 3, 1));

        Assert.Equal(3, result.CellsReplaced);
        Assert.Equal("id,v\n1,X\n2,X\n3,X\n", Saved(document, queue));
    }

    [Fact]
    public void A_whole_word_replace_leaves_words_that_contain_the_text()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "id,v\n1,cat\n2,concat\n3,the cat\n", SmallOptions(dir));

        Replace(document, queue, Literal("cat", wholeWord: true), "X", Scope(0, 3, 1));

        Assert.Equal("id,v\n1,X\n2,concat\n3,the X\n", Saved(document, queue));
    }

    [Fact]
    public void A_truncated_value_is_skipped_and_counted_and_its_row_is_otherwise_replaced()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        string longValue = "match" + new string('x', 40_000);
        using CsvDocument document = Open(dir, queue, $"id,v,w\n1,{longValue},match\n2,match,match\n", SmallOptions(dir));

        ReplaceResult result = Replace(document, queue, Literal("match"), "M", Scope(0, 2, 1, 2));

        Assert.Equal(new ReplaceResult(3, 2, 1, 0, AsGeneration: false), result);
        Assert.Equal($"id,v,w\n1,{longValue},M\n2,M,M\n", Saved(document, queue));
    }

    [Fact]
    public void A_truncated_value_is_skipped_and_counted_on_the_large_path_too()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        string longValue = "match" + new string('x', 40_000);
        using CsvDocument document = Open(dir, queue, $"id,v,w\n1,{longValue},match\n2,match,match\n", LargeOptions(dir));

        ReplaceResult result = Replace(document, queue, Literal("match"), "M", Scope(0, 2, 1, 2));

        Assert.Equal(new ReplaceResult(3, 2, 1, 0, AsGeneration: true), result);
        Assert.Equal($"id,v,w\n1,{longValue},M\n2,M,M\n", Saved(document, queue));
    }

    [Fact]
    public void A_malformed_row_is_skipped_and_counted_once_and_left_as_it_is()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "id,v\n1,match\n\"bad,match\n3,match\n", SmallOptions(dir));

        ReplaceResult result = Replace(document, queue, Literal("match"), "M", Scope(0, 3, 0, 1));

        Assert.Equal(new ReplaceResult(2, 2, 0, 1, AsGeneration: false), result);
        Assert.Equal("id,v\n1,M\n\"bad,match\n3,M\n", Saved(document, queue));
    }

    [Fact]
    public void An_edited_formerly_malformed_row_is_well_formed_and_its_values_are_replaced()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "id,v\n\"bad,match\n3,match\n", SmallOptions(dir));
        document.Edit(overlay => overlay.SetCells(0, 0, [["bad,match"]]));

        ReplaceResult result = Replace(document, queue, Literal("match"), "M", Scope(0, 2, 0, 1));

        // The malformed record splits into two fields: both are edited or replaced, so the row is written from its values.
        Assert.Equal(new ReplaceResult(3, 2, 0, 0, AsGeneration: false), result);
        Assert.Equal("id,v\n\"bad,M\",M\n3,M\n", Saved(document, queue));
    }

    [Fact]
    public void An_inserted_row_is_replaced_like_any_other_row()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "id,v\n1,a\n", SmallOptions(dir));
        document.Edit(overlay => overlay.InsertRows(1, 1));
        document.Edit(overlay => overlay.SetCells(1, 0, [["match"]]));

        ReplaceResult result = Replace(document, queue, Literal("match"), "M", Scope(0, 2, 0, 1));

        Assert.Equal(new ReplaceResult(1, 1, 0, 0, AsGeneration: false), result);
        Assert.Equal("id,v\n1,a\nM,\n", Saved(document, queue));
    }

    [Fact]
    public void An_inserted_row_is_replaced_on_the_large_path()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "id,v\n1,a\n", LargeOptions(dir));
        document.Edit(overlay => overlay.InsertRows(1, 1));
        document.Edit(overlay => overlay.SetCells(1, 0, [["match"]]));

        ReplaceResult result = Replace(document, queue, Literal("match"), "M", Scope(0, 2, 0, 1));

        Assert.Equal(new ReplaceResult(1, 1, 0, 0, AsGeneration: true), result);
        Assert.Equal("id,v\n1,a\nM,\n", Saved(document, queue));
    }

    [Fact]
    public void A_row_with_hidden_fields_has_its_visible_fields_replaced_and_its_hidden_ones_kept()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        // 1,001 fields: the reader returns the first 1,000, and the last one is hidden and is not searched.
        string row = string.Join(",", Enumerable.Repeat("match", 1001));
        using CsvDocument document = Open(dir, queue, "a,b\n" + row + "\n", SmallOptions(dir));

        ReplaceResult result = Replace(document, queue, Literal("match"), "M", Scope(0, 1, Enumerable.Range(0, 1000).ToArray()));

        Assert.Equal(new ReplaceResult(1000, 1, 0, 0, AsGeneration: false), result);
        Assert.Equal("a,b\n" + string.Join(",", Enumerable.Repeat("M", 1000)) + ",match\n", Saved(document, queue));
    }

    [Fact]
    public void A_replace_with_no_matches_makes_no_undo_step_and_leaves_the_document_clean()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cities, SmallOptions(dir));

        ReplaceResult result = Replace(document, queue, Literal("absent"), "M", Scope(0, 3, 0, 1, 2));

        Assert.Equal(new ReplaceResult(0, 0, 0, 0, AsGeneration: false), result);
        Assert.False(document.IsDirty);
        Assert.False(document.Undo());
        Assert.Equal(Cities, Saved(document, queue));
    }

    [Fact]
    public void A_replace_with_no_matches_adds_no_step_after_an_earlier_edit()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cities, SmallOptions(dir));
        document.Edit(overlay => overlay.SetCells(0, 0, [["7"]]));

        Replace(document, queue, Literal("absent"), "M", Scope(0, 3, 0, 1, 2));

        Assert.True(document.Undo());
        Assert.False(document.Undo());
    }

    [Fact]
    public async Task The_document_is_busy_until_the_replace_completes_and_edits_are_refused_meanwhile()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cities, SmallOptions(dir));

        // The completion is posted, so it runs only when the queue is drained: until then the document is busy.
        Task<ReplaceResult> task = document.ReplaceAsync(Literal("match"), "M", Scope(0, 3, 0, 1, 2));

        Assert.True(document.IsBusy);
        Assert.Throws<InvalidOperationException>(() => document.Edit(overlay => overlay.SetCells(0, 0, [["z"]])));
        Assert.Throws<InvalidOperationException>(() => document.Undo());
        Assert.Throws<InvalidOperationException>(() => { _ = document.ReplaceAsync(Literal("match"), "M", Scope(0, 3, 0)); });

        queue.Await(task);

        Assert.False(document.IsBusy);
        Assert.Equal(2, (await task).CellsReplaced);
    }

    [Fact]
    public async Task The_document_is_busy_until_a_large_replace_completes()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cities, LargeOptions(dir));

        Task<ReplaceResult> task = document.ReplaceAsync(Literal("match"), "M", Scope(0, 3, 0, 1, 2));

        Assert.True(document.IsBusy);
        Assert.Throws<InvalidOperationException>(() => document.Edit(overlay => overlay.SetCells(0, 0, [["z"]])));

        queue.Await(task);

        Assert.False(document.IsBusy);
        Assert.True((await task).AsGeneration);
    }

    [Fact]
    public void A_cancelled_replace_leaves_the_document_unchanged()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cities, SmallOptions(dir));
        using var cancellation = new CancellationTokenSource();

        Task<ReplaceResult> task = document.ReplaceAsync(Literal("match"), "M", Scope(0, 3, 0, 1, 2), cancellation: cancellation.Token);
        cancellation.Cancel();
        queue.WaitUntil(() => task.IsCompleted);

        Assert.True(task.IsCanceled);
        Assert.False(document.IsBusy);
        Assert.False(document.IsDirty);
        Assert.Equal(Cities, Saved(document, queue));
    }

    [Fact]
    public void A_cancelled_large_replace_leaves_the_document_unchanged()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cities, LargeOptions(dir));
        using var cancellation = new CancellationTokenSource();

        Task<ReplaceResult> task = document.ReplaceAsync(Literal("match"), "M", Scope(0, 3, 0, 1, 2), cancellation: cancellation.Token);
        cancellation.Cancel();
        queue.WaitUntil(() => task.IsCompleted);

        Assert.True(task.IsCanceled);
        Assert.False(document.IsBusy);
        Assert.False(document.IsDirty);
        Assert.Equal(Cities, Saved(document, queue));
    }

    [Fact]
    public void A_timed_out_regex_changes_nothing_and_throws_the_timeout()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        string text = "v\n" + new string('a', 40) + "!\nmatch\n";
        using CsvDocument document = Open(dir, queue, text, SmallOptions(dir));

        Task<ReplaceResult> task = document.ReplaceAsync(AsRegex(TimingOut), "M", Scope(0, 2, 0));
        queue.WaitUntil(() => task.IsCompleted);

        Assert.True(task.IsFaulted);
        Assert.IsType<CsvSearchTimeoutException>(task.Exception!.InnerException);
        Assert.False(document.IsBusy);
        Assert.False(document.IsDirty);
        Assert.Equal(text, Saved(document, queue));
    }

    [Fact]
    public void A_scope_with_no_matching_rows_changes_nothing()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cities, SmallOptions(dir));

        ReplaceResult result = Replace(document, queue, Literal("match"), "M", Scope(2, 1, 0, 1, 2));

        Assert.Equal(new ReplaceResult(0, 0, 0, 0, AsGeneration: false), result);
        Assert.False(document.IsDirty);
    }

    [Fact]
    public void A_scope_outside_the_document_or_a_negative_column_is_refused()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cities, SmallOptions(dir));

        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = document.ReplaceAsync(Literal("match"), "M", Scope(2, 2, 0)); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = document.ReplaceAsync(Literal("match"), "M", Scope(0, 3, -1)); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = document.ReplaceAsync(Literal("match"), "M", Scope(-1, 1, 0)); });
        Assert.False(document.IsBusy);
    }

    [Fact]
    public async Task The_progress_reports_the_rows_walked_on_the_ui_thread()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        string text = "a\n" + string.Concat(Enumerable.Repeat("match\n", 2500));
        using CsvDocument document = Open(dir, queue, text, SmallOptions(dir));
        var reported = new List<long>();

        Task<ReplaceResult> task = document.ReplaceAsync(Literal("match"), "M", Scope(0, 2500, 0), reported.Add);
        queue.Await(task);

        Assert.Equal(new long[] { 0, 1000, 2000 }, reported);
        Assert.Equal(2500, (await task).CellsReplaced);
    }

    [Fact]
    public void RowForReplace_reports_truncated_and_malformed_rows_and_an_edit_makes_a_malformed_row_well_formed()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        string longValue = new string('x', 40_000);
        using CsvDocument document = Open(dir, queue, $"id,v\n1,{longValue}\n\"bad,match\n", SmallOptions(dir));

        DocumentSnapshot snapshot = document.Snapshot();
        using (SnapshotReader reader = snapshot.OpenReader())
        {
            ReplaceRow truncated = snapshot.RowForReplace(0, reader);
            ReplaceRow malformed = snapshot.RowForReplace(1, reader);

            Assert.Equal(new[] { 1 }, truncated.Truncated);
            Assert.False(truncated.Malformed);
            Assert.Empty(malformed.Truncated);
            Assert.True(malformed.Malformed);
        }

        document.Edit(overlay => overlay.SetCells(1, 0, [["bad,match"]]));
        DocumentSnapshot after = document.Snapshot();
        using SnapshotReader afterReader = after.OpenReader();
        ReplaceRow edited = after.RowForReplace(1, afterReader);
        Assert.False(edited.Malformed);
        Assert.Equal("bad,match", edited.Fields[0]);
    }

    [Fact]
    public void RowForReplace_of_an_inserted_row_is_never_truncated_or_malformed()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "id,v\n1,a\n", SmallOptions(dir));
        document.Edit(overlay => overlay.InsertRows(1, 1));

        DocumentSnapshot snapshot = document.Snapshot();
        using SnapshotReader reader = snapshot.OpenReader();
        ReplaceRow inserted = snapshot.RowForReplace(1, reader);

        Assert.Empty(inserted.Truncated);
        Assert.False(inserted.Malformed);
        Assert.Equal(2, inserted.Fields.Count);
    }

    /// <summary>A pattern and its replacement, made fresh for each run (a pattern keeps its timed-out state).</summary>
    private sealed record Case(Func<SearchPattern> Make, string Replacement);

    private static Case CaseFor(int seed) => (seed % 3) switch
    {
        0 => new Case(() => Literal("match"), "M"),
        1 => new Case(() => Literal("MATCH", caseSensitive: false), "X"),
        _ => new Case(() => AsRegex("m(a)t(c)h"), "$2$1"),
    };

    /// <summary>A header and random rows of fields from a small pool, with some malformed lines and some quoted fields.</summary>
    private static string GenerateCsv(Random random, bool quoteAll)
    {
        string[] pool = ["match", "x", "a,b", "say \"match\"", "Match", "xmatchx", "", "m a t c h", "10-20", "zz", "match,x"];
        var text = new StringBuilder("a,b,c\n");
        int rows = random.Next(5, 40);
        for (int row = 0; row < rows; row++)
        {
            if (random.Next(10) == 0)
            {
                text.Append("\"bad,match\n");
                continue;
            }

            string[] fields = Enumerable.Range(0, 3).Select(_ => pool[random.Next(pool.Length)]).ToArray();
            text.Append(CsvFile.FormatRecord(fields, ',', quoteAll)).Append('\n');
        }

        return text.ToString();
    }

    [Fact]
    public void The_small_and_large_paths_change_the_same_cells_and_save_the_same_bytes()
    {
        for (int seed = 1; seed <= 16; seed++)
        {
            var random = new Random(seed);
            string content = GenerateCsv(random, quoteAll: seed % 4 == 0);
            using var smallDir = new TempFolder();
            using var largeDir = new TempFolder();
            var queue = new PostQueue();
            using CsvDocument small = Open(smallDir, queue, content, SmallOptions(smallDir));
            using CsvDocument large = Open(largeDir, queue, content, LargeOptions(largeDir));

            // A malformed record may span physical lines, so the rows are counted by the document.
            int rows = small.RowCount;
            int firstRow = random.Next(0, rows);
            int rowCount = random.Next(1, rows - firstRow + 1);
            int[] columns = Enumerable.Range(0, 3).Where(_ => random.Next(2) == 0).ToArray();
            if (columns.Length == 0) columns = [random.Next(3)];
            Case run = CaseFor(seed);

            ReplaceResult a = Replace(small, queue, run.Make(), run.Replacement, Scope(firstRow, rowCount, columns));
            ReplaceResult b = Replace(large, queue, run.Make(), run.Replacement, Scope(firstRow, rowCount, columns));

            string message = $"seed {seed}";
            Assert.False(a.AsGeneration, message);
            Assert.Equal(a.CellsReplaced > 0, b.AsGeneration);
            Assert.Equal(a with { AsGeneration = false }, b with { AsGeneration = false });
            Assert.Equal(Saved(small, queue), Saved(large, queue));
        }
    }

    [Fact]
    public void The_small_and_large_paths_agree_on_documents_with_earlier_edits()
    {
        for (int seed = 1; seed <= 12; seed++)
        {
            var random = new Random(seed * 7);
            string content = GenerateCsv(random, quoteAll: false);
            string[] values = ["match", "x", "a,b", "match,x", "zz", "bad,match"];
            using var smallDir = new TempFolder();
            using var largeDir = new TempFolder();
            var queue = new PostQueue();
            using CsvDocument small = Open(smallDir, queue, content, SmallOptions(smallDir));
            using CsvDocument large = Open(largeDir, queue, content, LargeOptions(largeDir));
            int rows = small.RowCount;
            var edits = Enumerable.Range(0, 4)
                .Select(_ => (Row: random.Next(rows), Column: random.Next(3), Value: values[random.Next(values.Length)]))
                .ToArray();
            Case run = CaseFor(seed);
            foreach (var (row, column, value) in edits)
            {
                // An edit of a malformed row leaves its unedited fields raw, so the writer may keep the unclosed quote: such a row is not
                // edited here, so the two paths see the same well-formed and malformed rows.
                if (small.Rows.IsMalformed(row)) continue;
                small.Edit(overlay => overlay.SetCells(row, column, [[value]]));
                large.Edit(overlay => overlay.SetCells(row, column, [[value]]));
            }

            ReplaceResult a = Replace(small, queue, run.Make(), run.Replacement, Scope(0, rows, 0, 1, 2));
            ReplaceResult b = Replace(large, queue, run.Make(), run.Replacement, Scope(0, rows, 0, 1, 2));

            string message = $"seed {seed}";
            Assert.Equal(a with { AsGeneration = false }, b with { AsGeneration = false });
            // The same values and records; the quoting of a changed field may differ between the paths (see the design notes).
            Assert.Equal(Records(Saved(small, queue)), Records(Saved(large, queue)));
        }
    }
}
