using Cleanup.Tui;

namespace Cleanup.Tests;

public sealed class ViewStateTests
{
    [Fact]
    public void Cursor_and_expansion_survive_async_scan_without_restoring_ticks()
    {
        var category = CleanupFixtures.Category("goBuildTemp", "Go", false, ("/work/a", 10), ("/work/b", 20));
        var first = new CleanupModel();
        first.SetResult(CleanupFixtures.Scan([category]));
        first.Expand(1);
        int item = first.Rows.ToList().FindIndex(r => r.Key.Id == "/work/b");
        first.CursorTo(item);
        first.TickAt(item);
        var saved = first.CaptureVisualState(2);

        var second = new CleanupModel();
        second.RestoreVisualState(saved);
        second.BeginCheck();
        second.AddCategory(category);
        second.SetResult(CleanupFixtures.Scan([category]));
        Assert.Equal("/work/b", second.Cursor?.Id);
        Assert.Equal(0, second.TickedCount);
        Assert.Contains(second.Rows, r => r.Key.Kind == CleanupRowKind.Category && r.Expanded);
    }

    [Fact]
    public void Unknown_version_is_ignored()
    {
        var model = new CleanupModel();
        var before = model.CaptureVisualState(0);
        model.RestoreVisualState(before with { Version = 999, Expanded = [] });
        Assert.Equal(before.Expanded, model.CaptureVisualState(0).Expanded);
    }
}
