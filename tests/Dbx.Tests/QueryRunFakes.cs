using Dbx.Core.Config;
using Dbx.Core.Execution;
using Dbx.Core.Templates;
using Dbx.Tui;

namespace Dbx.Tests;

/// <summary>
/// One run of the fake runner: the text and first line it was asked to run, the sink and the token it was given, and a gate that the test
/// opens with <see cref="End"/> when the run's task should complete. The test reports the run's callbacks through <see cref="Sink"/> itself.
/// </summary>
internal sealed class FakeRun
{
    /// <summary>Creates the record of a run.</summary>
    /// <param name="text">The text asked to run.</param>
    /// <param name="firstLine">The first line asked for.</param>
    /// <param name="values">The parameter values asked for, or null.</param>
    /// <param name="sink">The sink of the run.</param>
    /// <param name="token">The token of the run.</param>
    public FakeRun(string text, int firstLine, ParameterValues? values, IExecutionSink sink, CancellationToken token)
    {
        Text = text;
        FirstLine = firstLine;
        Values = values;
        Sink = sink;
        Token = token;
        Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>The text the run was asked to run.</summary>
    public string Text { get; }

    /// <summary>The first line the run was asked to report from.</summary>
    public int FirstLine { get; }

    /// <summary>The parameter values the run was given, or null for a text without parameters.</summary>
    public ParameterValues? Values { get; }

    /// <summary>The sink the test reports the run through.</summary>
    public IExecutionSink Sink { get; }

    /// <summary>The token the window cancelled or did not cancel.</summary>
    public CancellationToken Token { get; }

    /// <summary>The gate of the run's task.</summary>
    public TaskCompletionSource Gate { get; }

    /// <summary>Completes the run's task, as the session does when the run has ended.</summary>
    public void End() => Gate.TrySetResult();
}

/// <summary>
/// A runner whose runs end when the test says so. Each run is recorded with its text, first line, sink and token. Disposal is recorded, and
/// <see cref="Disposing"/> completes when it happens, so that a test waits for it without sleeping.
/// </summary>
internal sealed class FakeQueryRunner : IQueryRunner
{
    private readonly List<FakeRun> _runs = [];
    private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The runs asked of this runner, in order.</summary>
    public IReadOnlyList<FakeRun> Runs => _runs;

    /// <summary>Completes when the runner is disposed.</summary>
    public Task Disposing => _disposed.Task;

    /// <summary>The server session the runner reports; null for none, as before a connection is open. Set by the test.</summary>
    public int? ServerSessionId { get; set; }

    /// <inheritdoc/>
    public Task RunAsync(string text, int firstLine, ParameterValues? values, IExecutionSink sink, CancellationToken token)
    {
        var run = new FakeRun(text, firstLine, values, sink, token);
        _runs.Add(run);
        return run.Gate.Task;
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        _disposed.TrySetResult();
        return ValueTask.CompletedTask;
    }
}

/// <summary>The factory of the fake runners: each tab's runner is recorded in <see cref="Made"/>, in the order the tabs first ran.</summary>
internal sealed class FakeQueryRunnerFactory : IQueryRunnerFactory
{
    /// <summary>The runners made, in order.</summary>
    public List<FakeQueryRunner> Made { get; } = [];

    /// <inheritdoc/>
    public IQueryRunner Create(ConnectionSpec spec)
    {
        var runner = new FakeQueryRunner();
        Made.Add(runner);
        return runner;
    }
}
