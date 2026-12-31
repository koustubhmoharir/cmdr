using System.Runtime.ExceptionServices;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;

namespace Shared.Tui.TestSupport;

/// <summary>
/// Runs a test on the UI loop. The steps run on timer ticks: a step that yields waits one tick, so that posted work (folder reads, search results)
/// can run. A step that does not finish in time fails the test and stops the loop, so a dialog left open cannot hang the run.
/// </summary>
internal static class UiScenario
{
    private const int MaxTicks = 3000;
    private const int MaxWaitTicks = 400;

    /// <summary>Runs the steps while <paramref name="root"/> runs, and rethrows what a step threw.</summary>
    public static void Run(IApplication app, IRunnable root, Func<IEnumerable<bool>> steps)
    {
        IEnumerator<bool> scenario = steps().GetEnumerator();
        Exception? error = null;
        int ticks = 0;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            try
            {
                if (++ticks > MaxTicks) throw new TimeoutException("The scenario did not finish.");
                if (scenario.MoveNext()) return true;
            }
            catch (Exception ex)
            {
                error = ex;
            }

            if (app.TopRunnable is { } top) app.RequestStop(top);
            app.RequestStop(root);
            return false;
        });
        app.Run(root);
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
    }

    /// <summary>Waits, one tick at a time, until the condition is true.</summary>
    public static IEnumerable<bool> Until(Func<bool> condition, string what = "A condition")
    {
        int waited = 0;
        while (!condition())
        {
            if (++waited > MaxWaitTicks) throw new TimeoutException($"{what} did not come true.");
            yield return true;
        }
    }

    /// <summary>The text of a screen row, as the driver holds it after a layout and draw.</summary>
    public static string Row(IApplication app, int row)
    {
        app.LayoutAndDraw();
        return string.Concat(Enumerable.Range(0, app.Screen.Width).Select(c => app.Driver!.Contents![row, c].Grapheme));
    }
}
