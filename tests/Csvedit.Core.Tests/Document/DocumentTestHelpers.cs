using System.Collections.Concurrent;
using System.Diagnostics;

namespace Csvedit.Core.Tests.Document;

/// <summary>A temporary folder that is deleted on disposal (best effort).</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = Directory.CreateTempSubdirectory("csvedit-document-tests-").FullName;
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Best effort cleanup.
        }
    }
}

/// <summary>
/// The <c>post</c> delegate of a document under test: actions are queued and run only when the test drains the queue, so a test decides
/// when the UI thread's work happens. <see cref="WaitUntil"/> and <see cref="Await"/> drain in a loop until a condition holds or a
/// task completes, and fail after a timeout; no sleeps.
/// </summary>
internal sealed class PostQueue
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly ConcurrentQueue<Action> _queue = new();

    /// <summary>The delegate to pass as the document's post.</summary>
    public Action<Action> Post => _queue.Enqueue;

    /// <summary>Runs every queued action, in order, on the calling thread.</summary>
    public void Drain()
    {
        while (_queue.TryDequeue(out Action? action))
        {
            action();
        }
    }

    /// <summary>Drains the queue until the condition holds.</summary>
    /// <exception cref="TimeoutException">The condition did not hold in time.</exception>
    public void WaitUntil(Func<bool> condition)
    {
        long start = Stopwatch.GetTimestamp();
        while (true)
        {
            Drain();
            if (condition()) return;
            if (Stopwatch.GetElapsedTime(start) > Timeout) throw new TimeoutException("The condition did not hold in time.");
            Thread.Yield();
        }
    }

    /// <summary>Drains the queue until the task completes, then returns its result (or throws its exception).</summary>
    public void Await(Task task)
    {
        WaitUntil(() => task.IsCompleted);
        Drain();
        task.GetAwaiter().GetResult();
    }
}
