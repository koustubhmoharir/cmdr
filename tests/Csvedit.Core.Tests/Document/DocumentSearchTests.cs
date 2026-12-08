using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Shared.Core;

namespace Csvedit.Core.Tests.Document;

/// <summary>
/// <see cref="DocumentSearch"/> over a <see cref="DocumentSnapshot"/>: the order and the wrap of the matches (the rules of GridSearch, with a
/// missing cell in place of a NULL), the matching of the document's current values after edits, inserts, deletes and moves, the snapshot of an
/// index that is still scanning, the row count, cancellation and the timeout, and the caching of the snapshot. The expected cells are worked out
/// by hand from the rules.
/// </summary>
public sealed class DocumentSearchTests
{
    private static readonly CsvLayout Layout = new(',', 0, true, CsvEncoding.Utf8, "\r\n", QuoteAll: false);

    // The timing-out pattern of the CSV core tests: the first alternative matches "match", the second stalls on a run of a's.
    private const string TimingOut = @"match|(a+)+\1b";

    // The rows of GridSearchTests' Cells, with the NULLs as missing cells: row 1 has no note, and row 3's name is empty.
    private const string Cells = "id,name,note\r\n1,alpha,x\r\n2,bravo\r\n3,charlie,a\r\n4,,delta\r\n";

    private static readonly int[] All = [0, 1, 2];

    private static CsvDocument Open(TempFolder dir, PostQueue queue, string content)
    {
        string path = dir.File("data.csv");
        File.WriteAllText(path, content);
        CsvDocument document = CsvDocument.Open(path, Layout, queue.Post);
        queue.WaitUntil(() => document.Index.Complete);
        return document;
    }

    private static SearchPattern Contains(string text) =>
        SearchPattern.Create(new SearchQuery(text, CaseSensitive: true, WholeWord: false, Regex: false), out _)!;

    private static SearchPattern AsRegex(string text) =>
        SearchPattern.Create(new SearchQuery(text, CaseSensitive: true, WholeWord: false, Regex: true), out _)!;

    private static Task<SearchHit?> Find(CsvDocument document, SearchPattern pattern, int[] columns, int row, int column, bool next) =>
        DocumentSearch.FindAsync(document.Snapshot(), pattern, columns, row, column, next, CancellationToken.None);

    private static void SetCell(CsvDocument document, int row, int column, string value) =>
        document.Edit(overlay => overlay.SetCells(row, column, [[value]]));

    [Fact]
    public async Task The_next_match_after_the_cursor_is_found_and_the_cursor_cell_is_skipped()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cells);

        SearchHit? found = await Find(document, Contains("a"), All, 0, 0, next: true);

        Assert.Equal(new SearchHit(0, 1, Wrapped: false), found);
    }

    [Fact]
    public async Task The_rest_of_a_row_comes_before_the_next_row()
    {
        // From (2, 1), (2, 2) matches before row 3's (3, 2).
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cells);

        SearchHit? found = await Find(document, Contains("a"), All, 2, 1, next: true);

        Assert.Equal(new SearchHit(2, 2, Wrapped: false), found);
    }

    [Fact]
    public async Task The_previous_match_is_the_last_one_before_the_cursor()
    {
        // From (3, 2) the cursor cell is skipped, and (3, 1) is empty and does not match: the previous match is (2, 2).
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cells);

        SearchHit? found = await Find(document, Contains("a"), All, 3, 2, next: false);

        Assert.Equal(new SearchHit(2, 2, Wrapped: false), found);
    }

    [Fact]
    public async Task Going_forward_past_the_last_match_wraps_to_the_first_and_says_so()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cells);

        SearchHit? found = await Find(document, Contains("a"), All, 3, 2, next: true);

        Assert.Equal(new SearchHit(0, 1, Wrapped: true), found);
    }

    [Fact]
    public async Task Going_backward_past_the_first_match_wraps_to_the_last_and_says_so()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cells);

        SearchHit? found = await Find(document, Contains("a"), All, 0, 1, next: false);

        Assert.Equal(new SearchHit(3, 2, Wrapped: true), found);
    }

    [Fact]
    public async Task When_the_cursor_cell_is_the_only_match_a_move_finds_it_again_by_wrapping()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "h\r\nnone\r\na\r\nnone\r\n");

        SearchHit? forward = await Find(document, Contains("a"), [0], 1, 0, next: true);
        SearchHit? backward = await Find(document, Contains("a"), [0], 1, 0, next: false);

        Assert.Equal(new SearchHit(1, 0, Wrapped: true), forward);
        Assert.Equal(new SearchHit(1, 0, Wrapped: true), backward);
    }

    [Fact]
    public async Task Only_the_searched_columns_are_visited()
    {
        // Column 2 has matches, but it is not searched: the search of column 1 finds "alpha", the search of column 0 finds nothing.
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cells);

        SearchHit? nameOnly = await Find(document, Contains("a"), [1], 0, 0, next: true);
        SearchHit? idOnly = await Find(document, Contains("a"), [0], 0, 0, next: true);

        Assert.Equal(new SearchHit(0, 1, Wrapped: false), nameOnly);
        Assert.Null(idOnly);
    }

    [Fact]
    public async Task A_cursor_in_an_unsearched_column_still_moves_by_position()
    {
        // The cursor is in column 2, which is not searched: row 0 has no searched cell after it, so the match is in row 1.
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cells);

        SearchHit? found = await Find(document, Contains("a"), [1], 0, 2, next: true);

        Assert.Equal(new SearchHit(1, 1, Wrapped: false), found);
    }

    [Fact]
    public async Task A_missing_cell_never_matches_even_when_the_pattern_matches_everything()
    {
        // Every non-empty value matches ".". Row 1 has no note (a missing cell at (1, 2)) and row 3's name is empty.
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cells);
        SearchPattern any = AsRegex(".");

        SearchHit? forward = await Find(document, any, All, 1, 1, next: true);
        SearchHit? backward = await Find(document, any, [1], 3, 2, next: false);

        Assert.Equal(new SearchHit(2, 0, Wrapped: false), forward);
        Assert.Equal(new SearchHit(2, 1, Wrapped: false), backward);
    }

    [Fact]
    public async Task No_match_gives_null_and_no_wrap()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cells);

        Assert.Null(await Find(document, Contains("zzz"), All, 0, 0, next: true));
        Assert.Null(await Find(document, Contains("zzz"), All, 0, 0, next: false));
    }

    [Fact]
    public async Task An_empty_document_has_no_match()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "h\r\n");

        Assert.Null(await Find(document, AsRegex("."), [0], 0, 0, next: true));
        Assert.Equal(0, await CountRows(document, AsRegex("."), [0]));
    }

    [Fact]
    public async Task Edited_values_match_by_their_current_text_and_a_snapshot_keeps_the_text_it_was_taken_with()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "k,v\r\n1,apple\r\n2,banana\r\n3,cherry\r\n4,date\r\n");
        DocumentSnapshot before = document.Snapshot();

        SetCell(document, 1, 1, "kiwi");

        Assert.Null(await Find(document, Contains("banana"), [1], 0, 0, next: true));
        Assert.Equal(new SearchHit(1, 1, Wrapped: false), await Find(document, Contains("kiwi"), [1], 0, 0, next: true));
        Assert.Equal(
            new SearchHit(1, 1, Wrapped: false),
            await DocumentSearch.FindAsync(before, Contains("banana"), [1], 0, 0, next: true, CancellationToken.None));
    }

    [Fact]
    public async Task Inserted_deleted_and_moved_rows_are_searched_as_they_are_now()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "k,v\r\n1,apple\r\n2,banana\r\n3,cherry\r\n4,date\r\n");

        // Rows: 1 apple, 2 kiwi, 9 melon (inserted before cherry), 3 cherry, 4 date.
        SetCell(document, 1, 1, "kiwi");
        document.Edit(overlay => overlay.InsertRows(2, 1));
        document.Edit(overlay => overlay.SetCells(2, 0, [["9", "melon"]]));
        // Delete apple: 2 kiwi, 9 melon, 3 cherry, 4 date.
        document.Edit(overlay => overlay.DeleteRows(0, 1));
        // Move date to the top: 4 date, 2 kiwi, 9 melon, 3 cherry.
        document.Edit(overlay => overlay.MoveRows(3, 1, 0));

        Assert.Equal(new SearchHit(2, 1, Wrapped: false), await Find(document, Contains("melon"), [0, 1], 0, 0, next: true));
        Assert.Equal(new SearchHit(3, 1, Wrapped: false), await Find(document, Contains("cherry"), [0, 1], 0, 0, next: true));
        Assert.Equal(new SearchHit(0, 1, Wrapped: false), await Find(document, Contains("date"), [0, 1], 0, 0, next: true));
        Assert.Equal(new SearchHit(1, 1, Wrapped: false), await Find(document, Contains("kiwi"), [0, 1], 0, 0, next: true));
        Assert.Null(await Find(document, Contains("apple"), [0, 1], 0, 0, next: true));
        Assert.Null(await Find(document, Contains("banana"), [0, 1], 0, 0, next: true));
    }

    [Fact]
    public async Task A_snapshot_of_an_index_still_scanning_searches_only_the_rows_read_so_far()
    {
        // 600 rows: the first page (256 rows) is posted at once, the rest only when the test applies the posts. The needle at row 10 is in the
        // first page, the one at row 300 is not.
        var lines = new StringBuilder("v\r\n");
        for (int row = 0; row < 600; row++)
        {
            string value = row == 10 ? "needle-10" : row == 300 ? "needle-300" : "plain" + row;
            lines.Append(value).Append("\r\n");
        }

        using var dir = new TempFolder();
        string path = dir.File("data.csv");
        File.WriteAllText(path, lines.ToString());
        var held = new ConcurrentQueue<Action>();
        using CsvDocument document = CsvDocument.Open(path, Layout, held.Enqueue);
        // The posts are the index's batches and, for a small file, the content hash, in any order: run them one at a time until the first
        // batch (the first page) has arrived, leaving the later batches queued.
        WaitUntil(() =>
        {
            if (held.TryDequeue(out Action? post)) post();
            return document.Index.RowCount > 0;
        });
        DocumentSnapshot partial = document.Snapshot();

        Assert.Equal(256, partial.RowCount);
        Assert.Equal(new SearchHit(10, 0, Wrapped: false), await DocumentSearch.FindAsync(partial, Contains("needle"), [0], 0, 0, true, CancellationToken.None));
        Assert.Null(await DocumentSearch.FindAsync(partial, Contains("needle-300"), [0], 0, 0, true, CancellationToken.None));
        Assert.Equal(1, await DocumentSearch.CountRowsAsync(partial, Contains("needle"), [0], CancellationToken.None));

        // The scan may post its last batches after a drain, so drain until the index is complete.
        WaitUntil(() =>
        {
            while (held.TryDequeue(out Action? action)) action();
            return document.Index.Complete;
        });

        DocumentSnapshot complete = document.Snapshot();
        Assert.Equal(600, complete.RowCount);
        Assert.Equal(new SearchHit(300, 0, Wrapped: false), await DocumentSearch.FindAsync(complete, Contains("needle-300"), [0], 0, 0, true, CancellationToken.None));
        Assert.Equal(2, await DocumentSearch.CountRowsAsync(complete, Contains("needle"), [0], CancellationToken.None));
    }

    [Fact]
    public async Task CountRowsAsync_counts_rows_and_not_cells()
    {
        // Row 0 has two matching cells and counts once: rows 0, 1 and 3 match; four cells do.
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "x,y\r\na,a\r\nb,a\r\nc,b\r\na,c\r\n");

        Assert.Equal(3, await CountRows(document, Contains("a"), [0, 1]));
        Assert.Equal(2, await CountRows(document, Contains("a"), [1]));
        Assert.Equal(0, await CountRows(document, Contains("a"), [5]));
    }

    [Fact]
    public async Task A_cancelled_search_is_cancelled()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cells);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DocumentSearch.FindAsync(document.Snapshot(), Contains("a"), All, 0, 0, next: true, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DocumentSearch.CountRowsAsync(document.Snapshot(), Contains("a"), All, cancellation.Token));
    }

    [Fact]
    public async Task A_timed_out_pattern_throws_the_timeout_and_counts_nothing()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "v\r\n" + new string('a', 40) + "!\r\nmatch\r\n");
        SearchPattern pattern = AsRegex(TimingOut);

        // From the "match" row the next search wraps to the first row, the stalling one, before it could find "match" again.
        await Assert.ThrowsAsync<CsvSearchTimeoutException>(() => Find(document, pattern, [0], 2, 0, next: true));
        Assert.True(pattern.TimedOut);

        SearchPattern counting = AsRegex(TimingOut);
        await Assert.ThrowsAsync<CsvSearchTimeoutException>(() =>
            DocumentSearch.CountRowsAsync(document.Snapshot(), counting, [0], CancellationToken.None));
        Assert.True(counting.TimedOut);
    }

    [Fact]
    public void The_snapshot_is_returned_again_until_the_document_changes()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Cells);

        DocumentSnapshot first = document.Snapshot();
        DocumentSnapshot second = document.Snapshot();
        Assert.Same(first, second);

        SetCell(document, 0, 1, "omega");
        DocumentSnapshot afterEdit = document.Snapshot();
        Assert.NotSame(first, afterEdit);
        Assert.NotEqual(first.Version, afterEdit.Version);
        Assert.Same(afterEdit, document.Snapshot());
    }

    private static async Task<long> CountRows(CsvDocument document, SearchPattern pattern, int[] columns) =>
        await DocumentSearch.CountRowsAsync(document.Snapshot(), pattern, columns, CancellationToken.None);

    /// <summary>Waits on the calling thread until the condition holds, failing after a timeout (no sleeps).</summary>
    private static void WaitUntil(Func<bool> condition)
    {
        long start = Stopwatch.GetTimestamp();
        while (!condition())
        {
            if (Stopwatch.GetElapsedTime(start) > TimeSpan.FromSeconds(30)) throw new TimeoutException("The condition did not hold in time.");
            Thread.Yield();
        }
    }
}
