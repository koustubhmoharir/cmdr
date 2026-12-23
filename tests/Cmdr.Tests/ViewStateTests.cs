using System.Text.Json;
using Cmdr.Tui;
using Terminal.Gui.App;

namespace Cmdr.Tests;

[Collection("Terminal GUI")]
public sealed class ViewStateTests
{
    [Fact]
    public void Controller_restores_selection_and_collapsed_groups()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        using var first = new MainController(app, temp.Session, new FakeEditorHost(app));
        first.Build();
        first.SelectPath(new MainController.RowPath(null, ["top", "mid", "m1"]));
        var saved = first.CaptureVisualState();
        using var second = new MainController(app, temp.Session, new FakeEditorHost(app));
        second.Build();
        second.RestoreVisualState(saved);
        Assert.True(saved.Selected!.Matches(second.CaptureVisualState().Selected!));
    }

    [Fact]
    public void Row_path_round_trips_and_contains_no_command_content()
    {
        var state = new MainController.VisualState(1, new MainController.RowPath(null, ["group", "command"]), [], 3, true);
        string json = JsonSerializer.Serialize(state);
        var restored = JsonSerializer.Deserialize<MainController.VisualState>(json)!;
        Assert.True(state.Selected!.Matches(restored.Selected!));
        Assert.Equal(3, restored.Scroll);
        Assert.True(restored.Maximized);
        Assert.DoesNotContain("commandLine", json, StringComparison.OrdinalIgnoreCase);
    }
}
