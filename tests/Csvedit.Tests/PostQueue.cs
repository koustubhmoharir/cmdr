using System.Collections.Concurrent;
using System.Diagnostics;

namespace Csvedit.Tests;

/// <summary>
/// The <c>invoke</c> of a window under test: the actions it is given are queued, and the test runs them on the application's thread when it
/// drains the queue. The index scan posts from a thread-pool task, so the batches are applied only when the test drains, never in a timing-dependent place.
/// </summary>
internal sealed class PostQueue
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly ConcurrentQueue<Action> _queue = new();

    /// <summary>The delegate to pass as the window's invoke.</summary>
    public Action<Action> Post => _queue.Enqueue;

    /// <summary>Waits for and applies exactly one UI post.</summary>
    public void ApplyNext()
    {
        if (!SpinWait.SpinUntil(() => !_queue.IsEmpty, Timeout) || !_queue.TryDequeue(out Action? action))
        {
            throw new TimeoutException("No UI post arrived in time.");
        }

        action();
    }

    /// <summary>Runs every queued action, in order, on the calling thread.</summary>
    public void Drain()
    {
        while (_queue.TryDequeue(out Action? action))
        {
            action();
        }
    }

    /// <summary>Drains the queue until the condition holds. Waits on the condition, never for a fixed time.</summary>
    /// <exception cref="TimeoutException">The condition did not hold in time.</exception>
    public void WaitUntil(Func<bool> condition)
    {
        long start = Stopwatch.GetTimestamp();
        while (true)
        {
            Drain();
            if (condition())
            {
                return;
            }

            if (Stopwatch.GetElapsedTime(start) > Timeout)
            {
                throw new TimeoutException("The condition did not hold in time.");
            }

            Thread.Yield();
        }
    }
}
