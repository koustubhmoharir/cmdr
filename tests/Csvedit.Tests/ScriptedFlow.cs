using System.Runtime.ExceptionServices;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;

namespace Csvedit.Tests;

/// <summary>
/// Answers the windows and dialogs that a run opens, in order. A timer on the application's loop checks the top runnable view on each poll:
/// when it is the next step's view, the step's action runs while that view is open (a modal loop runs the timers, so the action may open a
/// dialog itself, which the next step then answers). A view that is not the next step's, or no view for too long while steps remain, fails the
/// test and stops the view, so that a run can never hang. <see cref="Finish"/> stops the timer, rethrows what a step failed with, and asserts that
/// every step was reached.
/// </summary>
internal sealed class ScriptedFlow : IDisposable
{
    // The polls (20 ms apart) a view may stay on top without the next step matching it, before the flow fails.
    private const int MaxIdlePolls = 150;

    private readonly IApplication _app;
    private readonly IReadOnlyList<Step> _steps;
    private readonly List<object?> _timers = [];
    private int _next;
    private int _idle;
    private ExceptionDispatchInfo? _failure;

    /// <summary>Creates the flow and starts its timer. The steps run in the order given.</summary>
    /// <param name="app">The application the run is shown in.</param>
    /// <param name="steps">The steps, in order.</param>
    public ScriptedFlow(IApplication app, params Step[] steps)
    {
        _app = app;
        _steps = steps;

        // Two timers run the same poll. A step's action may open a dialog in a nested modal loop, and a loop runs the timers that are not running:
        // the one that is running (the poll that runs the action) is not, so the second answers the nested dialog.
        _timers.Add(app.AddTimeout(TimeSpan.FromMilliseconds(20), Poll));
        _timers.Add(app.AddTimeout(TimeSpan.FromMilliseconds(20), Poll));
    }

    /// <summary>One step: the name for a failure message, the test for the top view, and the action run while it is open.</summary>
    /// <param name="Name">What the step waits for, for a failure message.</param>
    /// <param name="Matches">Whether a top view is the one the step is for.</param>
    /// <param name="Act">The action, run with the matching view.</param>
    public sealed record Step(string Name, Func<View, bool> Matches, Action<View> Act);

    /// <summary>Stops the timer, rethrows what a step failed with, and asserts that every step was reached.</summary>
    public void Finish()
    {
        Dispose();
        _failure?.Throw();
        Assert.True(_next == _steps.Count, _next < _steps.Count ? $"The run did not reach: {_steps[_next].Name}" : null);
    }

    /// <summary>Stops the timer.</summary>
    public void Dispose()
    {
        foreach (object? timer in _timers)
        {
            if (timer is not null)
            {
                _app.RemoveTimeout(timer);
            }
        }

        _timers.Clear();
    }

    // Answers the top view when it is the next step's, and watches for a view that is not.
    private bool Poll()
    {
        if (_failure is not null)
        {
            return false;
        }

        View? top = _app.TopRunnableView;
        if (top is null)
        {
            return true;
        }

        if (_next < _steps.Count && _steps[_next].Matches(top))
        {
            Step step = _steps[_next];
            _next++;
            _idle = 0;
            try
            {
                step.Act(top);
            }
            catch (Exception ex)
            {
                Fail(top, ex);
                return false;
            }

            return true;
        }

        if (++_idle > MaxIdlePolls)
        {
            string waiting = _next < _steps.Count ? _steps[_next].Name : "the end of the run";
            Fail(top, new InvalidOperationException($"Unexpected {top.GetType().Name} while waiting for {waiting}."));
            return false;
        }

        return true;
    }

    private void Fail(View top, Exception ex)
    {
        _failure = ExceptionDispatchInfo.Capture(ex);
        if (top is IRunnable runnable)
        {
            _app.RequestStop(runnable);
        }
    }
}
