using Dbx.Core;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Tui;

namespace Dbx.Tests;

/// <summary>
/// A tester whose attempts end when the test says so: each attempt waits on its own gate (a <see cref="TaskCompletionSource{TResult}"/>), so
/// the test completes it with <see cref="Succeed"/> or <see cref="Fail"/>, or cancellation completes it. Records the specs it was asked for and
/// whether a cancel reached it. Nothing sleeps.
/// </summary>
internal sealed class FakeConnectionTester : IConnectionTester
{
    private readonly object _lock = new();
    private readonly List<(ConnectionSpec Spec, TaskCompletionSource<ConnectionTestResult> Gate)> _attempts = [];
    private bool _cancelSeen;

    /// <summary>When true, a cancel is recorded but the attempt still waits for its gate: it models an attempt that ends after the window closed.</summary>
    public bool IgnoreCancel { get; set; }

    /// <summary>The number of attempts started.</summary>
    public int Started
    {
        get
        {
            lock (_lock)
            {
                return _attempts.Count;
            }
        }
    }

    /// <summary>Whether a cancel reached an attempt.</summary>
    public bool CancelSeen
    {
        get
        {
            lock (_lock)
            {
                return _cancelSeen;
            }
        }
    }

    /// <summary>The spec of the latest attempt.</summary>
    public ConnectionSpec LastSpec
    {
        get
        {
            lock (_lock)
            {
                return _attempts[^1].Spec;
            }
        }
    }

    /// <inheritdoc/>
    public Task<ConnectionTestResult> TestAsync(ConnectionSpec spec, CancellationToken token)
    {
        var gate = new TaskCompletionSource<ConnectionTestResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            _attempts.Add((spec, gate));
        }

        token.Register(() =>
        {
            lock (_lock)
            {
                _cancelSeen = true;
            }

            if (!IgnoreCancel)
            {
                gate.TrySetCanceled(token);
            }
        });
        return gate.Task;
    }

    /// <summary>Ends the latest attempt with a result.</summary>
    /// <param name="result">The result.</param>
    public void Succeed(ConnectionTestResult result) => Latest().TrySetResult(result);

    /// <summary>Ends the latest attempt with a provider-style error, which the dialogs show as its message.</summary>
    /// <param name="message">The message, as the opener words it.</param>
    public void Fail(string message) => Latest().TrySetException(new DbxException(message));

    // The gate of the latest attempt; a test that asks for it before any attempt has started is wrong.
    private TaskCompletionSource<ConnectionTestResult> Latest()
    {
        lock (_lock)
        {
            return _attempts[^1].Gate;
        }
    }
}
