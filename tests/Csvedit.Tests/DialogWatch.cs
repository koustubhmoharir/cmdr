using System.Runtime.ExceptionServices;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;

namespace Csvedit.Tests;

/// <summary>
/// Watches for a dialog that matches. When it opens, the action runs while it is open (a modal dialog's loop runs the timers, so the watch
/// runs there). <see cref="Finish"/> stops the watch, rethrows what the action failed with, and asserts that the dialog opened: a test whose
/// dialog never opens fails instead of hanging.
/// </summary>
internal sealed class DialogWatch : IDisposable
{
    private readonly IApplication _app;
    private readonly object? _timer;
    private readonly string _waitingFor;
    private bool _opened;
    private ExceptionDispatchInfo? _failure;

    public DialogWatch(IApplication app, string waitingFor, Func<View, bool> matches, Action<View> whileOpen)
    {
        _app = app;
        _waitingFor = waitingFor;
        _timer = app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (_opened || app.TopRunnableView is not { } top || !matches(top))
            {
                return true;
            }

            _opened = true;
            try
            {
                whileOpen(top);
            }
            catch (Exception ex)
            {
                _failure = ExceptionDispatchInfo.Capture(ex);
            }

            return false;
        });
    }

    /// <summary>Stops the watch, rethrows what it failed with, and asserts that the dialog opened.</summary>
    public void Finish()
    {
        Dispose();
        _failure?.Throw();
        Assert.True(_opened, $"{_waitingFor} did not open");
    }

    /// <summary>Stops the watch.</summary>
    public void Dispose()
    {
        if (_timer is not null)
        {
            _app.RemoveTimeout(_timer);
        }
    }
}
