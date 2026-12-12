using System.Collections.Concurrent;
using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Csvedit.Core.Tests.Document;
using TempFolder = Csvedit.Core.Tests.Document.TempFolder;

namespace Csvedit.Core.Tests.Formulas;

/// <summary>Checks the UI-thread lifecycle and memory bounds of basic-mode page and copy jobs.</summary>
public sealed class BasicFormulaEngineTests
{
    private static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Waits for indexing and publishes coalesced page requests in most-recent-first order.</summary>
    [Fact]
    public void PublishesWantedPagesOnTheUiThreadAfterIndexing()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(directory, queue, waitForIndex: false);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1+0", "=SUM(A:A)");
        using var engine = new FormulaEngine(document, queue.Post);
        engine.Update(map);
        Assert.Equal(FormulaEngineState.WaitingForIndex, engine.State);
        Assert.Equal(FormulaColumnKind.Live, engine.ColumnKind(0).Kind);
        Assert.Equal(new(FormulaColumnKind.Stored, "whole-column range"), engine.ColumnKind(1));
        queue.WaitUntil(() => document.Index.Complete);

        var published = new List<int>();
        int uiThread = Environment.CurrentManagedThreadId;
        engine.Changed += (_, _) =>
        {
            Assert.Equal(uiThread, Environment.CurrentManagedThreadId);
            foreach (int row in new[] { 0, 300 })
            {
                if (!published.Contains(row) && engine.TryGetPublishedValue(0, row, out _)) published.Add(row);
            }
        };
        engine.Update(map);
        Assert.False(engine.TryGetValue(0, 0, out _));
        Assert.False(engine.TryGetValue(0, 300, out _));
        Assert.False(engine.TryGetValue(0, 300, out _));
        Assert.False(engine.TryGetValue(1, 700, out _));
        Assert.Equal(FormulaEngineState.Computing, engine.State);
        queue.WaitUntil(() => engine.State == FormulaEngineState.Ready);

        Assert.Equal([300, 0], published);
        Assert.True(engine.TryGetValue(0, 300, out FormulaValue value));
        Assert.Equal(FormulaValue.FromInteger(301), value);
    }

    /// <summary>Drops a page that was posted for a superseded map and document version.</summary>
    [Fact]
    public void StalePostedPageCannotPublish()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(directory, queue);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1+0");
        using var posts = new BlockingCollection<Action>();
        using var engine = new FormulaEngine(document, posts.Add);
        engine.Update(map);
        Assert.False(engine.TryGetValue(0, 0, out _));
        Assert.True(posts.TryTake(out Action? dispatch, GateTimeout));
        dispatch!();
        Assert.True(posts.TryTake(out Action? oldCompletion, GateTimeout));

        document.Edit(rows => rows.SetCells(0, 0, [["24"]]));
        engine.Update(new ColumnMap(1, document.Formulas.Placements));
        Assert.False(engine.TryGetValue(0, 0, out _));
        oldCompletion!();
        Assert.False(engine.TryGetPublishedValue(0, 0, out _));
        while (engine.State == FormulaEngineState.Computing)
        {
            Assert.True(posts.TryTake(out Action? post, GateTimeout));
            post!();
        }

        Assert.True(engine.TryGetPublishedValue(0, 0, out FormulaValue fresh));
        Assert.Equal(FormulaValue.FromInteger(24), fresh);
    }

    /// <summary>Evicts the least recently used page, and lets a later viewport request an evicted page again.</summary>
    [Fact]
    public void EvictsTheLeastRecentlyUsedPage()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(directory, queue, pagesInBudget: 2);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1+0");
        using var engine = new FormulaEngine(document, queue.Post);
        engine.Update(map);

        Request(0);
        Request(256);
        Assert.True(engine.TryGetValue(0, 0, out _));
        Request(512);
        Assert.False(engine.TryGetPublishedValue(0, 256, out _));
        Assert.True(engine.TryGetPublishedValue(0, 0, out _));
        Request(256);
        Assert.False(engine.TryGetPublishedValue(0, 0, out _));

        Assert.Equal(CsvColumnType.Integer, engine.PublishedSampleType(0));

        void Request(int row)
        {
            Assert.False(engine.TryGetValue(0, row, out _));
            queue.WaitUntil(() => engine.TryGetPublishedValue(0, row, out _));
        }
    }

    /// <summary>Redrawing a viewport larger than the cache does not cause page eviction and redraw to repeat.</summary>
    [Fact]
    public void PublicationRedrawDoesNotRequeueEvictedVisiblePages()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(directory, queue, pagesInBudget: 1);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1+0");
        using var engine = new FormulaEngine(document, queue.Post);
        engine.Update(map);
        engine.SetPageViewport(250, 0, 80, 20, 0);
        int redraws = 0;
        engine.Changed += (_, _) =>
        {
            Assert.InRange(++redraws, 1, 3);
            Draw();
        };
        Draw();
        queue.WaitUntil(() => engine.State == FormulaEngineState.Ready);
        Assert.Equal(2, redraws);
        Assert.False(engine.TryGetPublishedValue(0, 256, out _));
        engine.SetPageViewport(256, 0, 80, 20, 0);
        Assert.False(engine.TryGetValue(0, 256, out _));
        queue.WaitUntil(() => engine.TryGetPublishedValue(0, 256, out _));

        void Draw()
        {
            engine.TryGetValue(0, 250, out _);
            engine.TryGetValue(0, 256, out _);
        }
    }

    /// <summary>Computes a cross-page copy, reports its progress and keeps the grid cache intact.</summary>
    [Fact]
    public async Task CopyReadsItsOwnPagesWithoutEvictingGridValues()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(directory, queue, pagesInBudget: 1);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1+0");
        using var engine = new FormulaEngine(document, queue.Post);
        engine.Update(map);
        Assert.False(engine.TryGetValue(0, 0, out _));
        queue.WaitUntil(() => engine.TryGetPublishedValue(0, 0, out _));
        int uiThread = Environment.CurrentManagedThreadId;
        var progress = new List<(int, int)>();
        Task<string?> copy = engine.CopyLiveAsync(510, 520, [0], (_, read, _) =>
            string.Join(",", Enumerable.Range(510, 11).Select(row => read(0, row).ToText())),
            (done, total) =>
            {
                Assert.Equal(uiThread, Environment.CurrentManagedThreadId);
                progress.Add((done, total));
            }, default);

        queue.Await(copy);
        Assert.Equal("511,512,513,514,515,516,517,518,519,520,521", await copy);
        Assert.Equal([(1, 2), (2, 2)], progress);
        Assert.True(engine.TryGetPublishedValue(0, 0, out _));
        Assert.False(engine.TryGetPublishedValue(0, 512, out _));
    }

    /// <summary>Lets the bounded serializer stop a copy before a later page is evaluated.</summary>
    [Fact]
    public async Task CopyOnlyEvaluatesPagesTheConsumerReads()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        string csv = string.Concat(Enumerable.Repeat("1\n", 256)) + new string('x', 2000) + "\n";
        var options = new DocumentOptions { MemorySnapshotLimit = 1, FormulaResultBudgetBytes = 11000 };
        using CsvDocument document = FormulaTestDocument.Open(directory.File("copy-limit.csv"), queue, csv, options);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1&A1&A1&A1");
        using var engine = new FormulaEngine(document, queue.Post);
        engine.Update(map);
        var progress = new List<int>();

        Task<string?> copy = engine.CopyLiveAsync(0, 256, [0], (_, read, _) =>
        {
            Assert.Equal("1111", read(0, 0).ToText());
            return null;
        }, (done, _) => progress.Add(done), default);

        queue.Await(copy);
        Assert.Null(await copy);
        Assert.Equal([1], progress);
    }

    /// <summary>Cancels a running copy and frees the worker for a wanted grid page.</summary>
    [Fact]
    public void CancelledCopyReleasesTheWorker()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = Open(directory, queue);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1+0");
        using var engine = new FormulaEngine(document, queue.Post);
        engine.Update(map);
        using var cancel = new CancellationTokenSource();
        using var started = new ManualResetEventSlim();
        Task<string?> copy = engine.CopyLiveAsync(100, 700, [0], (_, read, token) =>
        {
            read(0, 100);
            started.Set();
            if (!token.WaitHandle.WaitOne(GateTimeout)) throw new TimeoutException("The copy was not cancelled.");
            token.ThrowIfCancellationRequested();
            return "unexpected copy";
        }, (_, _) => { }, cancel.Token);

        queue.WaitUntil(() => started.IsSet);
        Assert.False(engine.TryGetValue(0, 700, out _));
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => queue.Await(copy));
        queue.WaitUntil(() => engine.TryGetPublishedValue(0, 700, out _));
    }

    /// <summary>Opens an indexed basic-mode document with a configurable numeric page budget.</summary>
    private static CsvDocument Open(TempFolder directory, PostQueue queue, int pagesInBudget = 4, bool waitForIndex = true)
    {
        string csv = string.Concat(Enumerable.Range(1, 800).Select(row => $"{row}\n"));
        var options = new DocumentOptions
        {
            MemorySnapshotLimit = 1,
            FormulaResultBudgetBytes = pagesInBudget * FormulaPageJobs.PageSize * FormulaJobs.BytesPerValue,
        };
        return FormulaTestDocument.Open(directory.File("basic.csv"), queue, csv, options, waitForIndex);
    }
}
