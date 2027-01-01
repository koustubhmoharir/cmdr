namespace Dbx.Tui;

/// <summary>
/// Closing while a built-in tab has work running (<see cref="BuiltInTabView.RunningWork"/>): the closing question names it, and after a yes the
/// work is stopped and waited for before the tabs go.
/// </summary>
internal sealed partial class MainWindow
{
    // The views of the built-in tabs among the tabs that have work running.
    private List<BuiltInTabView> Working(IEnumerable<WorkspaceTab> tabs) => tabs
        .OfType<BuiltInTab>()
        .Select(tab => _builtInViews.GetValueOrDefault(tab))
        .OfType<BuiltInTabView>()
        .Where(view => view.RunningWork is not null)
        .ToList();

    // The sentences of the work and what closing does to it, for a question; empty when there is none.
    private static string WorkText(IReadOnlyList<BuiltInTabView> views) => views.Count == 0
        ? string.Empty
        : string.Join(" ", views.Select(view => view.RunningWork)) + (views.Count == 1 ? " Closing stops it." : " Closing stops them.");

    // Stops the work of all the views at once, waits for it in a window, and lets each view report what the user must know before it goes.
    private void StopWorkOf(IReadOnlyList<BuiltInTabView> views)
    {
        // Work that ended while the question was open has been reported by its view already.
        List<BuiltInTabView> working = views.Where(view => view.RunningWork is not null).ToList();
        if (working.Count > 0)
        {
            string text = string.Join("\n\n", working.Select(view => view.StoppingText));
            StoppingWorkDialog.Wait(_app, text, Task.WhenAll(working.Select(view => view.StopWork()).ToList()));
        }

        foreach (BuiltInTabView view in views)
        {
            view.ReportStoppedWork();
        }
    }
}
