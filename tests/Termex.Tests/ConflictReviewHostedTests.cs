using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

public sealed class ConflictReviewHostedTests
{
    [Fact]
    public void Keyboard_selects_and_submits_a_pending_decision()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        using var window = new Window();
        DialogScope.Mark(window);
        var item = new FileConflict("/src/a", "/dest/a", false, true, 1, null, 2, null);
        var batch = new ConflictBatch(FileJobKind.Copy, "/dest", [item], 1, true, []);
        ConflictResolution? answer = null;
        UiScenario.Run(app, window, Steps);
        IEnumerable<bool> Steps()
        {
            ConflictReviewDialog.Ask(app, window, batch, null, value => answer = value);
            yield return true;
            app.Keyboard.RaiseKeyDownEvent(Key.S);
            yield return true;
            app.Keyboard.RaiseKeyDownEvent(Key.Enter.WithCtrl);
            yield return true;
            Assert.NotNull(answer);
            Assert.Equal(ConflictAction.Skip, answer.Decisions[item.Source].Action);
        }
    }
    [Fact]
    public void Mouse_checks_a_row_and_action_applies_to_it()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        using var window = new Window();
        DialogScope.Mark(window);
        var first = new FileConflict("/src/a", "/dest/a", false, true, 1, null, 2, null);
        var second = new FileConflict("/src/b", "/dest/b", false, true, 1, null, 2, null);
        var batch = new ConflictBatch(FileJobKind.Copy, "/dest", [first, second], 2, true, []);
        ConflictResolution? answer = null;
        UiScenario.Run(app, window, Steps);
        IEnumerable<bool> Steps()
        {
            ConflictReviewDialog.Ask(app, window, batch, null, value => answer = value);
            yield return true;
            int row = Enumerable.Range(0, app.Screen.Height).Single(y => UiScenario.Row(app, y).Contains(" b "));
            string line = UiScenario.Row(app, row);
            int box = line.IndexOf("[ ]", StringComparison.Ordinal);
            Assert.True(box >= 0);
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new System.Drawing.Point(box, row) });
            yield return true;
            app.Keyboard.RaiseKeyDownEvent(Key.S);
            yield return true;
            app.Keyboard.RaiseKeyDownEvent(Key.Enter.WithCtrl);
            yield return true;
            Assert.NotNull(answer);
            Assert.Single(answer.Decisions);
            Assert.Equal(ConflictAction.Skip, answer.Decisions[second.Source].Action);
        }
    }
    [Fact]
    public void Single_prompt_returns_to_review_before_applying()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        using var window = new Window();
        DialogScope.Mark(window);
        var item = new FileConflict("/src/a", "/dest/a", false, true, 1, null, 2, null);
        var batch = new ConflictBatch(FileJobKind.Copy, "/dest", [item], 1, true, []);
        UiScenario.Run(app, window, Steps);
        IEnumerable<bool> Steps()
        {
            ConflictReviewDialog.Ask(app, window, batch, null, _ => { });
            yield return true;
            var review = DialogScope.Of(window)!.TopDialog;
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            yield return true;
            Assert.NotSame(review, DialogScope.Of(window)!.TopDialog);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            yield return true;
            Assert.Same(review, DialogScope.Of(window)!.TopDialog);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            yield return true;
        }
    }
}
