using System.Diagnostics;
using Cleanup.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Cleanup.Tests;

/// <summary>
/// The tab with 25,000 items: the cursor moves to the end and back, 200 ticks are made, and each step is drawn. The limit is generous: it catches
/// work that grows with the number of items on every step, not the time of one step.
/// </summary>
[Collection("Terminal GUI")]
public sealed class CleanupViewPerformanceTests
{
    private const int ItemCount = 25000;
    private const int Ticks = 200;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    [Fact]
    public void Twenty_five_thousand_items_move_and_tick_and_draw_within_the_limit()
    {
        var model = new CleanupModel();
        var items = Enumerable.Range(0, ItemCount).Select(i => ($"/work/big/{i:00000}", (long)(i % 97 + 1))).ToArray();
        model.SetResult(CleanupFixtures.Scan([CleanupFixtures.Category("goBuildTemp", "Go temp", false, items)]));
        model.Expand(1);
        var view = new CleanupView(model, () => CleanupFixtures.CheckedUtc, TimeZoneInfo.Utc, () => []);

        var steps = new List<Action<IApplication>>
        {
            app => view.SetFocus(),
            app => app.Keyboard.RaiseKeyDownEvent(Key.End),
            app => app.Keyboard.RaiseKeyDownEvent(Key.Home),
            // Section → category → directory → first item.
            app => app.Keyboard.RaiseKeyDownEvent(Key.CursorDown),
            app => app.Keyboard.RaiseKeyDownEvent(Key.CursorDown),
            app => app.Keyboard.RaiseKeyDownEvent(Key.CursorDown),
        };
        for (int i = 0; i < Ticks; i++)
        {
            steps.Add(app => app.Keyboard.RaiseKeyDownEvent(Key.Space));
            steps.Add(app => app.Keyboard.RaiseKeyDownEvent(Key.CursorDown));
        }

        var clock = Stopwatch.StartNew();
        List<Screen> screens = CleanupHarness.Run(view, 100, 14, steps.ToArray());
        clock.Stop();

        Assert.Equal(Ticks, model.TickedCount);
        Assert.Equal(ItemCount, model.ItemCount);
        Assert.Equal(steps.Count + 1, screens.Count);
        Assert.True(clock.Elapsed < Limit, $"The steps took {clock.Elapsed}, over the limit of {Limit}.");
    }
}
