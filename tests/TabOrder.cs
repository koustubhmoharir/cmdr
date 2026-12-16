using System.Runtime.ExceptionServices;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.TestSupport;

/// <summary>
/// The Tab order of a dialog's stops: its controls in the order they are added, then its buttons. Tab goes forward through them and wraps,
/// Shift+Tab goes back. The tests press Tab through two laps, then Shift+Tab one lap back, and check the stop each press reaches.
/// </summary>
internal static class TabOrder
{
    /// <summary>The stops Tab reaches from the first stop, in order: two laps forward, the last of which ends on the first stop again.</summary>
    internal static IEnumerable<int> ForwardStops(int count) => Enumerable.Range(1, 2 * count).Select(i => i % count);

    /// <summary>The stops Shift+Tab reaches from the first stop, in order: one lap back.</summary>
    internal static IEnumerable<int> BackStops(int count) => Enumerable.Range(0, count).Select(i => count - 1 - i);

    /// <summary>Asserts that the stop at the index has the focus, and that no other stop of the list has it.</summary>
    internal static void AssertFocusOn(View[] stops, int expected)
    {
        Assert.True(stops[expected].HasFocus, $"Stop {expected} ({stops[expected].GetType().Name}) does not have the focus; focused: {Focused(stops)}.");
        Assert.Equal(expected, Array.FindIndex(stops, stop => stop.HasFocus));
    }

    /// <summary>
    /// The steps for a dialog run on the application's timer, one step per timer tick: the first stop is focused, then each Tab and Shift+Tab
    /// press is a step that checks the stop it reaches.
    /// </summary>
    internal static List<Action> Presses(IApplication app, View[] stops)
    {
        var steps = new List<Action> { () => stops[0].SetFocus() };
        foreach (int expected in ForwardStops(stops.Length))
        {
            steps.Add(() =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                AssertFocusOn(stops, expected);
            });
        }

        foreach (int expected in BackStops(stops.Length))
        {
            steps.Add(() =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Tab.WithShift);
                AssertFocusOn(stops, expected);
            });
        }

        return steps;
    }

    /// <summary>
    /// Runs the dialog application-modally, with its <see cref="Presses"/> run in order on the application's timer, one every 20 ms. The dialog is stopped after
    /// the last step. A step that throws stops the later ones, and its exception is rethrown after the application has stopped.
    /// </summary>
    internal static void Run<TResult>(IApplication app, Dialog<TResult> dialog, View[] stops)
    {
        List<Action> steps = Presses(app, stops);
        Exception? failure = null;
        int next = 0;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (next < steps.Count && failure is null)
            {
                try
                {
                    steps[next++]();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }

                return true;
            }

            app.RequestStop(dialog);

            return false;
        });
        app.Run(dialog);

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    /// <summary>
    /// The same presses and checks as <see cref="Presses"/>, for a scene that yields a tick per step: the steps yield
    /// <paramref name="ticksPerPress"/> ticks after each press, so the focus that DialogScope pulls back has settled before it is checked.
    /// </summary>
    internal static IEnumerable<bool> Steps(IApplication app, View[] stops, int ticksPerPress = 3)
    {
        stops[0].SetFocus();
        foreach (bool tick in Settle(ticksPerPress)) yield return tick;
        AssertFocusOn(stops, 0);

        foreach (int expected in ForwardStops(stops.Length))
        {
            app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            foreach (bool tick in Settle(ticksPerPress)) yield return tick;
            AssertFocusOn(stops, expected);
        }

        foreach (int expected in BackStops(stops.Length))
        {
            app.Keyboard.RaiseKeyDownEvent(Key.Tab.WithShift);
            foreach (bool tick in Settle(ticksPerPress)) yield return tick;
            AssertFocusOn(stops, expected);
        }
    }

    private static string Focused(View[] stops)
    {
        int index = Array.FindIndex(stops, stop => stop.HasFocus);
        return index >= 0 ? $"stop {index}" : "no stop";
    }

    private static IEnumerable<bool> Settle(int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            yield return true;
        }
    }
}
