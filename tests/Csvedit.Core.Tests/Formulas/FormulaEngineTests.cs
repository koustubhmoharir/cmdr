using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Csvedit.Core.Tests.Document;
using TempFolder = Csvedit.Core.Tests.Document.TempFolder;

namespace Csvedit.Core.Tests.Formulas;

/// <summary>Checks formula state and UI-thread publication with a controlled post queue.</summary>
public sealed class FormulaEngineTests
{
    private static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Waits for the completed index, even though completing the index does not change the key.</summary>
    [Fact]
    public void WaitingForIndexTransitionsToReadyForTheSameKey()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = FormulaTestDocument.Open(directory.File("data.csv"), queue, "data\n", waitForIndex: false);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1");
        int calls = 0;
        using var engine = new FormulaEngine(document, queue.Post, (snapshot, view, options, token) =>
        {
            Interlocked.Increment(ref calls);
            return FormulaJobs.Evaluate(snapshot, view, options, token);
        });
        var states = new List<FormulaEngineState>();
        int uiThread = Environment.CurrentManagedThreadId;
        engine.Changed += (_, _) =>
        {
            Assert.Equal(uiThread, Environment.CurrentManagedThreadId);
            states.Add(engine.State);
        };
        long version = document.Version;

        engine.Update(map);
        Assert.Equal(FormulaEngineState.WaitingForIndex, engine.State);
        Assert.False(engine.TryGetValue(0, 0, out _));
        Assert.Equal(0, Volatile.Read(ref calls));
        queue.WaitUntil(() => document.Index.Complete);
        Assert.Equal(version, document.Version);

        engine.Update(map);
        queue.WaitUntil(() => engine.State == FormulaEngineState.Ready);
        engine.Update(map);

        Assert.Equal([FormulaEngineState.WaitingForIndex, FormulaEngineState.Computing, FormulaEngineState.Ready], states);
        Assert.Equal(1, Volatile.Read(ref calls));
        Assert.True(engine.TryGetValue(0, 0, out FormulaValue value));
        Assert.Equal(FormulaValue.FromText("data"), value);
        Assert.False(engine.TryGetValue(0, 1, out _));
        Assert.False(engine.TryGetValue(1, 0, out _));
    }

    /// <summary>Coalesces changes while a cancelled worker is still running and publishes only the newest key.</summary>
    [Fact]
    public void ChangesCancelAndCoalesceUntilTheRunningJobExits()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = FormulaTestDocument.Open(directory.File("data.csv"), queue, "1\n");
        ColumnMap firstMap = FormulaTestDocument.Install(document, 1, 1, "=A1+0");
        using var release = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        int calls = 0;
        CancellationToken firstToken = default;
        ColumnMap? latestMap = null;
        using var engine = new FormulaEngine(document, queue.Post, (snapshot, view, options, token) =>
        {
            int call = Interlocked.Increment(ref calls);
            if (call == 1)
            {
                FormulaJobs.Outcome old = FormulaJobs.Evaluate(snapshot, view, options, token);
                firstToken = token;
                started.Set();
                if (!release.Wait(GateTimeout)) throw new TimeoutException("The test did not release the old calculation.");
                return old;
            }

            latestMap = view;
            return FormulaJobs.Evaluate(snapshot, view, options, token);
        });
        var readyValues = new List<FormulaValue>();
        engine.Changed += (_, _) =>
        {
            if (engine.State == FormulaEngineState.Ready && engine.TryGetValue(0, 0, out FormulaValue value))
                readyValues.Add(value);
        };

        engine.Update(firstMap);
        ColumnMap finalMap;
        try
        {
            queue.WaitUntil(() => started.IsSet);
            document.Edit(rows => rows.SetCells(0, 0, [["2"]]));
            engine.Update(firstMap);
            Assert.True(firstToken.IsCancellationRequested);

            finalMap = FormulaTestDocument.Install(document, 1, 1, "=A1+10");
            engine.Update(finalMap);
            Assert.Equal(1, Volatile.Read(ref calls));
            Assert.Equal(FormulaEngineState.Computing, engine.State);
            Assert.False(engine.TryGetValue(0, 0, out _));
        }
        finally
        {
            release.Set();
        }

        queue.WaitUntil(() => engine.State == FormulaEngineState.Ready);
        Assert.Equal(2, Volatile.Read(ref calls));
        Assert.Same(finalMap, latestMap);
        Assert.Equal([FormulaValue.FromInteger(12)], readyValues);
    }

    /// <summary>Drops an already-posted completion when the document changes before the UI drains it.</summary>
    [Fact]
    public void QueuedStaleResultIsDroppedBeforeTheNextUpdate()
    {
        using var directory = new TempFolder();
        var documentQueue = new PostQueue();
        var engineQueue = new PostQueue();
        int posted = 0;
        using CsvDocument document = FormulaTestDocument.Open(directory.File("data.csv"), documentQueue, "1\n");
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1");
        using var engine = new FormulaEngine(document, action =>
        {
            engineQueue.Post(action);
            Interlocked.Increment(ref posted);
        });
        int readyCount = 0;
        engine.Changed += (_, _) =>
        {
            if (engine.State == FormulaEngineState.Ready) readyCount++;
        };
        engine.Update(map);
        documentQueue.WaitUntil(() => Volatile.Read(ref posted) == 1);

        document.Edit(rows => rows.SetCells(0, 0, [["new"]]));
        engineQueue.Drain();
        Assert.Equal(0, readyCount);
        Assert.False(engine.TryGetValue(0, 0, out _));

        engine.Update(map);
        engineQueue.WaitUntil(() => engine.State == FormulaEngineState.Ready);
        Assert.Equal(1, readyCount);
        Assert.True(engine.TryGetValue(0, 0, out FormulaValue value));
        Assert.Equal(FormulaValue.FromText("new"), value);
    }

    /// <summary>A different immutable map invalidates a published result even when the column count is the same.</summary>
    [Fact]
    public void MapIdentityIsPartOfTheKey()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = FormulaTestDocument.Open(directory.File("data.csv"), queue, "1\n");
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1");
        using var engine = new FormulaEngine(document, queue.Post);
        engine.Update(map);
        queue.WaitUntil(() => engine.State == FormulaEngineState.Ready);

        engine.Update(new ColumnMap(1, document.Formulas.Placements));
        Assert.Equal(FormulaEngineState.Computing, engine.State);
        Assert.False(engine.TryGetValue(0, 0, out _));
        queue.WaitUntil(() => engine.State == FormulaEngineState.Ready);
    }

    /// <summary>Exceeding work, fixed result storage, or text storage publishes #NUM! for the entire result.</summary>
    [Theory]
    [InlineData(1, 512, FormulaEngineState.TooCostly)]
    [InlineData(512, 1, FormulaEngineState.OverBudget)]
    [InlineData(512, 70, FormulaEngineState.OverBudget)]
    public void LimitsPublishNumericErrors(long work, long budget, FormulaEngineState expected)
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        var options = new DocumentOptions { FormulaWorkLimit = work, FormulaResultBudgetBytes = budget };
        using CsvDocument document = FormulaTestDocument.Open(directory.File("data.csv"), queue, "x\ntext\n", options);
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1");
        using var engine = new FormulaEngine(document, queue.Post);
        engine.Update(map);
        queue.WaitUntil(() => engine.State != FormulaEngineState.Computing);

        Assert.Equal(expected, engine.State);
        Assert.False(string.IsNullOrWhiteSpace(engine.Message));
        for (int row = 0; row < 2; row++)
        {
            Assert.True(engine.TryGetValue(0, row, out FormulaValue value));
            Assert.Equal(FormulaValue.NumberError, value);
        }
    }

    /// <summary>An I/O failure while reading the indexed file publishes the message and #NUM!.</summary>
    [Fact]
    public void SnapshotReadFailurePublishesFailed()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = FormulaTestDocument.Open(directory.File("data.csv"), queue, "1\n2\n");
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1");
        File.WriteAllText(document.Path, "");
        using var engine = new FormulaEngine(document, queue.Post);
        engine.Update(map);
        queue.WaitUntil(() => engine.State != FormulaEngineState.Computing);

        Assert.Equal(FormulaEngineState.Failed, engine.State);
        Assert.Equal("The file changed while it was read.", engine.Message);
        Assert.True(engine.TryGetValue(0, 0, out FormulaValue value));
        Assert.Equal(FormulaValue.NumberError, value);
    }

    /// <summary>Disposal cancels a gated worker and suppresses its eventual notification.</summary>
    [Fact]
    public void DisposalCancelsAndSuppressesPublication()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = FormulaTestDocument.Open(directory.File("data.csv"), queue, "1\n");
        ColumnMap map = FormulaTestDocument.Install(document, 1, 1, "=A1");
        using var started = new ManualResetEventSlim();
        CancellationToken job = default;
        int posted = 0;
        using var engine = new FormulaEngine(document, action =>
        {
            queue.Post(action);
            Interlocked.Increment(ref posted);
        }, (_, _, _, token) =>
        {
            job = token;
            started.Set();
            if (!token.WaitHandle.WaitOne(GateTimeout)) throw new TimeoutException("The test did not cancel the calculation.");
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Cancellation was expected.");
        });
        int changes = 0;
        engine.Changed += (_, _) => changes++;
        engine.Update(map);
        queue.WaitUntil(() => started.IsSet);

        engine.Dispose();
        Assert.True(job.IsCancellationRequested);
        queue.WaitUntil(() => Volatile.Read(ref posted) == 1);
        queue.Drain();

        Assert.Equal(1, changes);
        Assert.False(engine.TryGetValue(0, 0, out _));
    }

    /// <summary>An empty formula set is idle while the index is still queued.</summary>
    [Fact]
    public void EmptySetDoesNotStartAJob()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        using CsvDocument document = FormulaTestDocument.Open(directory.File("data.csv"), queue, "1\n", waitForIndex: false);
        using var engine = new FormulaEngine(document, queue.Post);

        engine.Update(ColumnMap.Identity(1));

        Assert.Equal(FormulaEngineState.NoFormulas, engine.State);
        Assert.False(engine.TryGetValue(0, 0, out _));
    }

    /// <summary>Opening and reopening use the inclusive size threshold, independent of a disk-state acknowledgement.</summary>
    [Fact]
    public void ModeUsesTheInstalledFileBase()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        string path = directory.File("data.csv");
        var options = new DocumentOptions { MemorySnapshotLimit = 2 };
        using CsvDocument original = FormulaTestDocument.Open(path, queue, "x\n", options);
        Assert.Equal(FormulaMode.Full, original.FormulaMode);

        File.WriteAllText(path, "larger\n");
        original.AcceptDiskState();
        Assert.Equal(FormulaMode.Full, original.FormulaMode);

        using CsvDocument reopened = CsvDocument.Open(path, FormulaTestDocument.Layout, queue.Post, options);
        queue.WaitUntil(() => reopened.Index.Complete);
        Assert.Equal(FormulaMode.Basic, reopened.FormulaMode);

        ColumnMap map = FormulaTestDocument.Install(reopened, 1, 1, "=A1");
        using var engine = new FormulaEngine(reopened, queue.Post);
        engine.Update(map);

        Assert.Equal(FormulaEngineState.Ready, engine.State);
        Assert.False(engine.TryGetValue(0, 0, out _));
        queue.WaitUntil(() => engine.State == FormulaEngineState.Ready);
        Assert.True(engine.TryGetValue(0, 0, out FormulaValue value));
        Assert.Equal("larger", value.ToText());
    }

    /// <summary>An unsaved file is full mode until the size of its first saved file base is available.</summary>
    [Fact]
    public void SaveReclassifiesAnUnsavedDocument()
    {
        using var directory = new TempFolder();
        var queue = new PostQueue();
        var options = new DocumentOptions { MemorySnapshotLimit = 0 };
        using CsvDocument document = CsvDocument.CreateNew(directory.File("data.csv"), FormulaTestDocument.Layout, queue.Post, options);
        Assert.Equal(FormulaMode.Full, document.FormulaMode);

        document.Edit(rows => rows.SetCells(0, 0, [["data"]]));
        Assert.Equal(FormulaMode.Full, document.FormulaMode);
        queue.Await(document.SaveAsync());

        Assert.Equal(FormulaMode.Basic, document.FormulaMode);
    }
}
