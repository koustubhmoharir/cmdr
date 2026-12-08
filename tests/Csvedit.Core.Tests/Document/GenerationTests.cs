using System.Collections.Concurrent;
using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;

namespace Csvedit.Core.Tests.Document;

/// <summary>
/// Generations of a <see cref="CsvDocument"/>: consolidation, bulk operations as generations, undo and redo across them, the memory
/// and disk rules, and the save that drops the history. Expected rows and bytes are written out by hand.
/// </summary>
public sealed class GenerationTests
{
    private static readonly CsvLayout Layout = new(',', 0, true, CsvEncoding.Utf8, "\r\n", QuoteAll: false);

    // Three data rows "0,0", "1,0", "2,0" under the header "a,b".
    private const string Content = "a,b\r\n0,0\r\n1,0\r\n2,0\r\n";

    private const string DiskNote = "Undo history was shortened to save disk space.";

    private static readonly string[][] Original = [["0", "0"], ["1", "0"], ["2", "0"]];

    private static DocumentOptions Options(TempFolder dir, long overlayBudget = 32L * 1024 * 1024, long? disk = 1L << 40) =>
        new() { TempRoot = dir.File("temp"), OverlayBudgetBytes = overlayBudget, DiskBudgetBytes = disk };

    private static CsvDocument Open(TempFolder dir, PostQueue queue, string content, DocumentOptions options, string name = "data.csv")
    {
        string path = dir.File(name);
        File.WriteAllText(path, content);
        CsvDocument document = CsvDocument.Open(path, Layout, queue.Post, options);
        queue.WaitUntil(() => document.Index.Complete);
        return document;
    }

    private static List<string[]> Rows(CsvDocument document) =>
        Enumerable.Range(0, document.RowCount).Select(row => document.Rows.Fields(row).ToArray()).ToList();

    private static void SetCell(CsvDocument document, int row, int column, string value) =>
        document.Edit(overlay => overlay.SetCells(row, column, [[value]]));

    /// <summary>The data files (not the lock files) in the document's temp root, at any depth.</summary>
    private static string[] TempDataFiles(TempFolder dir)
    {
        string root = dir.File("temp");
        return Directory.Exists(root) ? Directory.GetFiles(root, "*.csv", SearchOption.AllDirectories) : [];
    }

    /// <summary>Saves and waits for the completed save and the re-index of the saved file.</summary>
    private static void Save(CsvDocument document, PostQueue queue)
    {
        queue.Await(document.SaveAsync());
        queue.WaitUntil(() => document.Index.Complete);
    }

    /// <summary>A bulk operation: writes every record with its fields upper-cased (header included), and returns the number of data rows.</summary>
    private static int UpperCase(Stream source, Stream target, CsvLayout layout, DataStart start)
    {
        var prefix = new byte[start.SkippedEnd];
        source.ReadExactly(prefix);
        target.Write(prefix);

        using var writer = new StreamWriter(target, new UTF8Encoding(false), 1024, leaveOpen: true);
        if (start.Header is { } header)
        {
            writer.Write(CsvFile.FormatRecord(header.Fields.Select(field => field.ToUpperInvariant()).ToArray(), layout.Delimiter) + "\r\n");
        }

        int rows = 0;
        long offset = start.Offset;
        while (true)
        {
            CsvPage page = CsvFile.ReadRecords(source, layout.Format, offset, RecordIndex.PageRecords, RecordIndex.PageChars);
            foreach (CsvRecord record in page.Records)
            {
                writer.Write(CsvFile.FormatRecord(record.Fields.Select(field => field.ToUpperInvariant()).ToArray(), layout.Delimiter) + "\r\n");
                rows++;
            }

            if (page.AtEnd || page.Records.Count == 0) break;
            offset = page.End;
        }

        writer.Flush();
        return rows;
    }

    [Fact]
    public void Consolidate_KeepsTheRows_AndSavesTheSameBytesAsWithoutIt()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        const int rowCount = 20;
        string content = "a,b\r\n" + string.Concat(Enumerable.Range(0, rowCount).Select(i => $"{i},0\r\n"));
        using CsvDocument small = Open(dir, queue, content, Options(dir, overlayBudget: 2048), "small.csv");
        using CsvDocument big = Open(dir, queue, content, Options(dir), "big.csv");
        for (int i = 0; i < rowCount; i++)
        {
            SetCell(small, i, 1, $"E{i}");
            SetCell(big, i, 1, $"E{i}");
        }

        List<string[]> expected = Enumerable.Range(0, rowCount).Select(i => new[] { i.ToString(), $"E{i}" }).ToList();
        Assert.True(small.NeedsConsolidation);
        Assert.False(big.NeedsConsolidation);

        queue.Await(small.ConsolidateAsync());

        Assert.Equal(expected, Rows(small));
        Assert.True(small.IsDirty);
        Assert.False(small.NeedsConsolidation);
        Assert.False(((Overlay)small.Rows).IsDirty);
        string[] files = TempDataFiles(dir);
        Assert.Single(files);
        Assert.Equal(dir.File("temp"), Path.GetDirectoryName(Path.GetDirectoryName(files[0])));

        Save(small, queue);
        Save(big, queue);

        string expectedText = "a,b\r\n" + string.Concat(Enumerable.Range(0, rowCount).Select(i => $"{i},E{i}\r\n"));
        Assert.Equal(expectedText, File.ReadAllText(dir.File("small.csv")));
        Assert.Equal(File.ReadAllBytes(dir.File("big.csv")), File.ReadAllBytes(dir.File("small.csv")));
        Assert.Empty(TempDataFiles(dir));
    }

    [Fact]
    public void UndoAndRedo_AcrossAConsolidation_ReturnToEachStateInOrder()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Content, Options(dir));
        (int Row, string Value)[] edits = [(0, "A"), (1, "B"), (2, "C")];
        var before = new List<List<string[]>>();
        foreach ((int row, string value) in edits)
        {
            before.Add(Rows(document));
            SetCell(document, row, 1, value);
        }

        List<string[]> afterAll = Rows(document);
        queue.Await(document.ConsolidateAsync());
        Assert.Equal(afterAll, Rows(document));
        Assert.True(document.IsDirty);

        // The consolidation boundary is invisible: each undo crosses it and undoes the edit before, so every undo changes the rows
        // to exactly the state before the corresponding edit.
        for (int i = edits.Length - 1; i >= 0; i--)
        {
            Assert.True(document.Undo());
            Assert.Equal(before[i], Rows(document));
            Assert.Null(document.LastNote);
        }

        Assert.False(document.IsDirty);
        Assert.False(document.Undo());
        Assert.Equal(Original, Rows(document));

        // Each redo re-applies one edit; the consolidated generation has no edits of its own, so nothing is left to redo after the last.
        for (int i = 0; i < edits.Length; i++)
        {
            Assert.True(document.Redo());
            Assert.Equal(i + 1 < edits.Length ? before[i + 1] : afterAll, Rows(document));
        }

        Assert.False(document.Redo());
        Assert.Equal(afterAll, Rows(document));
    }

    [Fact]
    public void Redo_CrossingAConsolidatedBoundary_RedoesOneStepInTheNextGeneration()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Content, Options(dir));
        SetCell(document, 0, 1, "X");
        queue.Await(document.ConsolidateAsync());
        SetCell(document, 1, 1, "Y");
        queue.Await(document.ConsolidateAsync());

        Assert.True(document.Undo());
        Assert.Equal(new[] { new[] { "0", "X" }, new[] { "1", "0" }, new[] { "2", "0" } }, Rows(document));
        Assert.True(document.Undo());
        Assert.Equal(Original, Rows(document));

        Assert.True(document.Redo());
        Assert.Equal(new[] { new[] { "0", "X" }, new[] { "1", "0" }, new[] { "2", "0" } }, Rows(document));

        // The next redo crosses the boundary into the generation with the Y edit and redoes that edit.
        Assert.True(document.Redo());
        Assert.Equal(new[] { new[] { "0", "X" }, new[] { "1", "Y" }, new[] { "2", "0" } }, Rows(document));
        Assert.False(document.Redo());
    }

    [Fact]
    public void Undo_SkipsEmptyConsolidatedGenerations()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Content, Options(dir));
        SetCell(document, 0, 1, "A");
        queue.Await(document.ConsolidateAsync());
        queue.Await(document.ConsolidateAsync());

        // Two boundaries without edits between: the undo passes both and undoes the edit before them.
        Assert.True(document.Undo());
        Assert.Equal(Original, Rows(document));
        Assert.False(document.Undo());

        Assert.True(document.Redo());
        Assert.Equal(new[] { new[] { "0", "A" }, new[] { "1", "0" }, new[] { "2", "0" } }, Rows(document));
        Assert.False(document.Redo());
    }

    [Fact]
    public void IsDirty_IsFalseAfterUndoingEverythingAcrossGenerations()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Content, Options(dir));
        SetCell(document, 0, 1, "X");
        queue.Await(document.ConsolidateAsync());
        SetCell(document, 1, 1, "Y");
        queue.Await(document.ConsolidateAsync());

        // The first undo crosses the invisible boundary and undoes the Y edit.
        Assert.True(document.Undo());
        Assert.Equal(new[] { "0", "X" }, Rows(document)[0]);
        Assert.Equal(new[] { "1", "0" }, Rows(document)[1]);
        Assert.True(document.IsDirty);

        // The second undoes X, back in the file's generation.
        Assert.True(document.Undo());
        Assert.Equal(Original, Rows(document));
        Assert.False(document.IsDirty);
        Assert.False(document.Undo());
    }

    [Fact]
    public void EditAfterUndoingIntoThePast_DropsTheFutureAndItsTempFile()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Content, Options(dir));
        SetCell(document, 0, 1, "A");
        queue.Await(document.ConsolidateAsync());
        SetCell(document, 1, 1, "B");
        queue.Await(document.ConsolidateAsync());
        Assert.Equal(2, TempDataFiles(dir).Length);

        Assert.True(document.Undo());
        Assert.Equal(2, TempDataFiles(dir).Length);

        SetCell(document, 2, 1, "C");

        Assert.Single(TempDataFiles(dir));
        Assert.False(document.Redo());
    }

    [Fact]
    public async Task Transform_WithoutEdits_ChangesTheRows_AndOneUndoReturnsExactly()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "a,b\r\nx,y\r\nz,w\r\n", Options(dir));

        Task<int> task = document.TransformAsync(UpperCase);
        queue.Await(task);

        Assert.Equal(2, await task);
        Assert.Equal(new[] { "A", "B" }, document.Rows.HeaderFields);
        Assert.Equal(new[] { new[] { "X", "Y" }, new[] { "Z", "W" } }, Rows(document));
        Assert.True(document.IsDirty);

        Assert.True(document.Undo());
        Assert.Equal(new[] { "a", "b" }, document.Rows.HeaderFields);
        Assert.Equal(new[] { new[] { "x", "y" }, new[] { "z", "w" } }, Rows(document));
        Assert.False(document.IsDirty);

        Assert.True(document.Redo());
        Assert.Equal(new[] { new[] { "X", "Y" }, new[] { "Z", "W" } }, Rows(document));
    }

    [Fact]
    public async Task Transform_WithADirtyOverlay_UndoReturnsToTheStateBeforeIt_AndRedoReappliesIt()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, "a,b\r\nx,y\r\nz,w\r\n", Options(dir));
        SetCell(document, 0, 0, "q");

        Task<int> task = document.TransformAsync(UpperCase);
        queue.Await(task);

        Assert.Equal(2, await task);
        Assert.Equal(new[] { new[] { "Q", "Y" }, new[] { "Z", "W" } }, Rows(document));
        Assert.Single(TempDataFiles(dir));

        Assert.True(document.Undo());
        Assert.Equal(new[] { "a", "b" }, document.Rows.HeaderFields);
        Assert.Equal(new[] { new[] { "q", "y" }, new[] { "z", "w" } }, Rows(document));

        Assert.True(document.Undo());
        Assert.Equal(new[] { new[] { "x", "y" }, new[] { "z", "w" } }, Rows(document));

        Assert.True(document.Redo());
        Assert.Equal(new[] { new[] { "q", "y" }, new[] { "z", "w" } }, Rows(document));
        Assert.True(document.Redo());
        Assert.Equal(new[] { new[] { "Q", "Y" }, new[] { "Z", "W" } }, Rows(document));
    }

    [Fact]
    public void Transform_WhoseTransformFails_ChangesNothing()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Content, Options(dir));
        SetCell(document, 0, 1, "A");

        Task<int> task = document.TransformAsync<int>((_, _, _, _) => throw new InvalidOperationException("Boom."));

        Assert.Throws<InvalidOperationException>(() => queue.Await(task));
        Assert.False(document.IsBusy);
        Assert.Equal(new[] { "0", "A" }, Rows(document)[0]);
        Assert.Empty(TempDataFiles(dir));
        Assert.True(document.Undo());
        Assert.Equal(Original, Rows(document));
    }

    [Fact]
    public void Consolidate_Cancelled_ChangesNothingAndDeletesItsFile()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Content, Options(dir));
        SetCell(document, 0, 1, "A");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Task task = document.ConsolidateAsync(cancel.Token);

        Assert.ThrowsAny<OperationCanceledException>(() => queue.Await(task));
        Assert.False(document.IsBusy);
        Assert.Empty(TempDataFiles(dir));
        Assert.Equal(new[] { "0", "A" }, Rows(document)[0]);
        Assert.True(document.Undo());
        Assert.Equal(Original, Rows(document));
    }

    [Fact]
    public void MemoryRule_CollapsesOlderOverlays_AndUndoLandsAtTheStartWithANote()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Content, Options(dir, overlayBudget: 2048));
        string p = new('p', 1000);
        string r = new('r', 1000);
        string s = new('s', 1000);

        // Generation 1: one edit. Generation 2: two edits. Both overlays are over the twice-budget limit once they are older.
        SetCell(document, 0, 1, p);
        queue.Await(document.ConsolidateAsync());
        SetCell(document, 1, 1, r);
        SetCell(document, 2, 1, s);
        queue.Await(document.ConsolidateAsync());
        Assert.Null(document.LastNote);

        // The undo crosses into generation 2 (collapsed): it lands at generation 2's start, which is the state after the first edit.
        Assert.True(document.Undo());
        Assert.Equal(new[] { new[] { "0", p }, new[] { "1", "0" }, new[] { "2", "0" } }, Rows(document));
        Assert.Equal("Undo went back over 2 edits at once.", document.LastNote);

        // Then into generation 1 (collapsed too): the original rows, one edit back.
        Assert.True(document.Undo());
        Assert.Equal(Original, Rows(document));
        Assert.Equal("Undo went back over 1 edit at once.", document.LastNote);
        Assert.False(document.IsDirty);

        // An edit clears the note.
        SetCell(document, 0, 0, "Z");
        Assert.Null(document.LastNote);
    }

    [Fact]
    public void MemoryRule_CountsTheFutureOverlays_AndDropsTheFurthestRedoHistory()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Content, Options(dir, overlayBudget: 2048));
        SetCell(document, 0, 1, "A");
        queue.Await(document.ConsolidateAsync());

        // A 3,000-character edit in the consolidated generation, undone: its overlay now holds only the redo step, about 6 KB.
        SetCell(document, 1, 1, new string('p', 3000));
        Assert.True(document.Undo());

        // The undo crosses into the first generation and undoes A. The consolidated generation, now in the redo history, is over the limit
        // with no past overlay left to collapse: it is dropped.
        Assert.True(document.Undo());
        Assert.Equal(Original, Rows(document));
        Assert.Equal("Redo history was shortened to save memory.", document.LastNote);

        Assert.True(document.Redo());
        Assert.Equal(new[] { new[] { "0", "A" }, new[] { "1", "0" }, new[] { "2", "0" } }, Rows(document));
        Assert.False(document.Redo());
    }

    [Fact]
    public void DiskRule_DropsTheOldestPastGeneration_AndNotes_It()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();

        // A budget of 0 bytes: any temp file in the undo history is over it.
        using CsvDocument document = Open(dir, queue, Content, Options(dir, disk: 0));
        SetCell(document, 0, 1, "A");
        queue.Await(document.ConsolidateAsync());
        Assert.Null(document.LastNote);
        Assert.Single(TempDataFiles(dir));

        SetCell(document, 1, 1, "B");
        queue.Await(document.ConsolidateAsync());

        Assert.Equal(DiskNote, document.LastNote);
        Assert.Single(TempDataFiles(dir));
        Assert.Equal(new[] { new[] { "0", "A" }, new[] { "1", "B" }, new[] { "2", "0" } }, Rows(document));
        Assert.False(document.Undo());
    }

    [Fact]
    public void Transform_cancelled_after_its_work_but_before_the_swap_changes_nothing_and_deletes_its_file()
    {
        using var dir = new TempFolder();
        var held = new ConcurrentQueue<Action>();
        string path = dir.File("data.csv");
        File.WriteAllText(path, Content);
        using CsvDocument document = CsvDocument.Open(path, Layout, held.Enqueue, Options(dir));
        DrainUntil(held, () => document.Index.Complete);
        SetCell(document, 0, 1, "A");
        using var cancel = new CancellationTokenSource();

        // The work runs in the background and its completion is posted to the held queue; the cancel comes after the completion is posted, but
        // before the posts run (the swap is one of them), so it must win.
        Task<int> task = document.TransformAsync(UpperCase, cancel.Token);
        WaitUntil(() => held.Count > 0);
        Assert.Single(TempDataFiles(dir));
        cancel.Cancel();
        DrainUntil(held, () => !document.IsBusy);

        Assert.True(task.IsCanceled);
        Assert.Empty(TempDataFiles(dir));
        Assert.Equal(new[] { new[] { "0", "A" }, new[] { "1", "0" }, new[] { "2", "0" } }, Rows(document));

        // No generation was made: the one undo step is the edit, and it returns to the original rows.
        Assert.True(document.Undo());
        Assert.Equal(Original, Rows(document));
        Assert.False(document.Undo());
    }

    // Runs the held posts until the condition holds (the posts are the UI thread's work in these tests).
    private static void DrainUntil(ConcurrentQueue<Action> held, Func<bool> condition)
    {
        WaitUntil(() =>
        {
            while (held.TryDequeue(out Action? action))
            {
                action();
            }

            return condition();
        });
    }

    // Waits until the condition holds, with a bound, for the background work of the document.
    private static void WaitUntil(Func<bool> condition)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The condition did not hold.");
            }

            Thread.Sleep(5);
        }
    }

    [Fact]
    public void Save_DropsThePastAndTheFuture_AndTheirFiles()
    {
        using var dir = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(dir, queue, Content, Options(dir));
        SetCell(document, 0, 1, "A");
        queue.Await(document.ConsolidateAsync());
        SetCell(document, 1, 1, "B");
        queue.Await(document.ConsolidateAsync());
        Assert.True(document.Undo());
        Assert.Equal(2, TempDataFiles(dir).Length);

        Save(document, queue);

        // The document is saved as it is now (the B edit undone), and the history is gone with its files.
        Assert.Empty(TempDataFiles(dir));
        Assert.False(document.Undo());
        Assert.False(document.Redo());
        Assert.False(document.IsDirty);
        Assert.Equal("a,b\r\n0,A\r\n1,0\r\n2,0\r\n", File.ReadAllText(dir.File("data.csv")));
    }
}
