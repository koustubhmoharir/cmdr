using System.Diagnostics;
using Scratchpad.Core.Saving;
using Terminal.Gui.App;

namespace Scratchpad.Tui;

/// <summary>The saver's work on the thread pool, its results and timers on the application's thread.</summary>
/// <param name="app">The application.</param>
internal sealed class AppSaveScheduler(IApplication app) : IPadSaveScheduler
{
    private readonly long _start = Stopwatch.GetTimestamp();

    public TimeSpan Now => Stopwatch.GetElapsedTime(_start);

    public void Run(Action work) => Task.Run(work);

    public void Post(Action action)
    {
        try
        {
            app.Invoke(action);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            // The application has ended: there is nothing left to tell.
        }
    }

    public Action After(TimeSpan delay, Action action)
    {
        object? timer = app.AddTimeout(delay, () =>
        {
            action();
            return false;
        });
        return () =>
        {
            if (timer is not null)
            {
                app.RemoveTimeout(timer);
            }
        };
    }
}
