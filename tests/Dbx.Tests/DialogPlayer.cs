using System.Runtime.ExceptionServices;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tests;

/// <summary>
/// One step of a scripted session: when the top runnable view is ready for it, the action runs on the UI thread. A step is run from a timer
/// of the application's loop, so it also runs inside a nested modal loop (a dialog that a key opened), which is how the tests play the user.
/// </summary>
/// <param name="Ready">Whether the step can run now, given the top runnable view.</param>
/// <param name="Act">The action, given the top runnable view.</param>
internal sealed record PlayerStep(Func<View, bool> Ready, Action<View> Act)
{
    /// <summary>A step for a view of type <typeparamref name="T"/>, which runs when the view is the top one and <paramref name="extra"/> holds.</summary>
    /// <param name="act">The action.</param>
    /// <param name="extra">Another condition, such as a fake that has started its attempt. Null for none.</param>
    public static PlayerStep On<T>(Action<T> act, Func<bool>? extra = null)
        where T : View =>
        new(view => view is T && (extra?.Invoke() ?? true), view => act((T)view));

    /// <summary>A step for the command palette modal.</summary>
    public static PlayerStep Palette(Action<View> act) =>
        new(view => view is Shared.Tui.FilterListDialog { Title: "Commands" }, act);

    /// <summary>A step for the message box or dialog with the title.</summary>
    /// <param name="title">The title of the dialog.</param>
    /// <param name="act">The action, given the dialog.</param>
    public static PlayerStep Titled(string title, Action<Dialog> act) =>
        new(view => view is Dialog dialog && dialog.Title == title, view => act((Dialog)view));
}

/// <summary>
/// Plays a script of steps against the application's loop: a timer runs the next step once the top runnable view is ready for it. A failure
/// (an assertion in a step, or a step that waits too long for its view) stops the loop and is rethrown by <see cref="Finish"/>, so a test
/// never waits forever. The steps run in order, one per tick.
/// </summary>
internal sealed class DialogPlayer : IDisposable
{
    // The longest a step waits for its view before the script fails.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private readonly IApplication _app;
    private readonly View? _root;
    private readonly Queue<PlayerStep> _steps;
    private object? _timer;
    private DateTime _deadline;
    private ExceptionDispatchInfo? _failure;

    // Set while a step is posted to the loop and not yet run, so that the timer posts each step once.
    private bool _posted;

    /// <summary>Creates the player. It runs nothing until <see cref="Start"/>.</summary>
    /// <param name="app">The application.</param>
    /// <param name="root">The view that the script ends with: when the steps are done and it is still on top, it is stopped. Null for none.</param>
    /// <param name="steps">The steps, in order.</param>
    public DialogPlayer(IApplication app, View? root, IEnumerable<PlayerStep> steps)
    {
        _app = app;
        _root = root;
        _steps = new Queue<PlayerStep>(steps);
    }

    /// <summary>Starts the timer that plays the steps.</summary>
    public void Start()
    {
        _deadline = DateTime.UtcNow + Patience;
        _timer = _app.AddTimeout(TimeSpan.FromMilliseconds(20), Tick);
    }

    /// <summary>
    /// Runs a dialog with the script: the dialog is shown, the steps play, and the call returns when the dialog has closed. Rethrows what a
    /// step failed with.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="dialog">The dialog to show.</param>
    /// <param name="steps">The steps, in order.</param>
    public static void Run<T>(IApplication app, Dialog<T> dialog, params PlayerStep[] steps)
    {
        // The dialog runs from a timer of a host window, as the main window runs its dialogs: a dialog that is the root of the loop does not
        // run its own nested dialogs (the connecting window of a test) reliably.
        using var host = new Window();
        using var player = new DialogPlayer(app, null, steps);
        player.Start();
        app.AddTimeout(TimeSpan.FromMilliseconds(1), () =>
        {
            app.Run(dialog);
            app.RequestStop(host);
            return false;
        });
        app.Run(host);
        player.Finish();
    }

    /// <summary>Stops the timer and rethrows the failure of a step, if there was one.</summary>
    public void Finish()
    {
        Dispose();
        _failure?.Throw();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_timer is not null)
        {
            _app.RemoveTimeout(_timer);
            _timer = null;
        }
    }

    // One tick: runs the next step when its view is ready, or stops the loop when the script is done or has failed.
    private bool Tick()
    {
        if (_failure is not null)
        {
            StopAll();
            return false;
        }

        if (_steps.Count == 0)
        {
            View? last = _app.TopRunnableView;
            if (_root is not null && ReferenceEquals(last, _root))
            {
                Stop(_root);
                return false;
            }

            // A dialog that is still open after the script's last step may be closing (a stop takes effect at the loop's next pass), so it
            // gets the patience of a step; one that stays open would block the test for ever, so it fails the test.
            if (last is not null && IsDialog(last))
            {
                if (DateTime.UtcNow > _deadline)
                {
                    Fail(new InvalidOperationException($"An unexpected dialog is open: '{last.GetType().Name}'."));
                    return false;
                }

                return true;
            }

            return false;
        }

        // A step waits for the loop to run it, so that it does not run inside this timer: a dialog that the step opens runs a nested loop, and
        // this timer does not tick again while its own callback is on the stack.
        if (_posted)
        {
            return true;
        }

        View? top = _app.TopRunnableView;
        if (top is null)
        {
            return true;
        }

        PlayerStep next = _steps.Peek();
        if (!next.Ready(top))
        {
            if (DateTime.UtcNow > _deadline)
            {
                Fail(new TimeoutException($"A step waited too long for its view; the top view is {top.GetType().Name}."));
            }

            return true;
        }

        // The step runs from a timer of its own: a dialog it opens runs a nested loop, and that loop ticks this timer (not running now).
        _posted = true;
        _app.AddTimeout(TimeSpan.FromMilliseconds(1), () =>
        {
            Perform();
            return false;
        });
        return true;
    }

    // Runs the next step if its view is ready now. Runs from a one-shot timer, outside the timer that posted it.
    private void Perform()
    {
        _posted = false;
        if (_failure is not null || _steps.Count == 0)
        {
            return;
        }

        View? top = _app.TopRunnableView;
        if (top is null || !_steps.Peek().Ready(top))
        {
            return;
        }

        PlayerStep next = _steps.Dequeue();
        _deadline = DateTime.UtcNow + Patience;
        try
        {
            next.Act(top);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    // Records the first failure and stops the loop.
    private void Fail(Exception ex)
    {
        _failure ??= ExceptionDispatchInfo.Capture(ex);
        StopAll();
    }

    // Stops the views on top, so that the run returns; bounded, in case a view does not stop.
    private void StopAll()
    {
        for (int i = 0; i < 8 && _app.TopRunnableView is { } top; i++)
        {
            Stop(top);
        }
    }

    // Stops a view that runs (a dialog or the window).
    private void Stop(View view)
    {
        if (view is IRunnable runnable)
        {
            _app.RequestStop(runnable);
        }
    }

    // Whether a view is a dialog: a message box, or a dialog with a result (its class derives from the generic dialog).
    private static bool IsDialog(View view)
    {
        for (Type? type = view.GetType(); type is not null; type = type.BaseType)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dialog<>))
            {
                return true;
            }
        }

        return view is Dialog;
    }
}

/// <summary>The screen as the driver holds it now, and the text of the whole screen, for checks that no secret is drawn.</summary>
internal static class ScreenReader
{
    /// <summary>The screen as drawn now, after a layout and a draw.</summary>
    /// <param name="app">The application.</param>
    /// <param name="width">The screen width.</param>
    /// <param name="height">The screen height.</param>
    public static TerminalScreen Read(IApplication app, int width, int height)
    {
        app.LayoutAndDraw();
        return TerminalHarness.Capture(app, width, height);
    }

    /// <summary>Every cell of a screen, row by row, as one string: a secret that is split across cells is still found.</summary>
    /// <param name="screen">The screen.</param>
    public static string AllText(TerminalScreen screen) =>
        string.Concat(Enumerable.Range(0, screen.Cells.Count).Select(row => string.Concat(screen.Cells[row].Select(cell => cell.Grapheme))));
}
