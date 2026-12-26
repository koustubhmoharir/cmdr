using Shared.Core;
using Shared.Tui;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Termex;

namespace Termex.Tests;

public sealed class ConflictDialogTests
{
    private static readonly FileConflict Item = new("/source/a", "/dest/a", false, true, null, null, null, null);
    private static readonly ConflictBatch Batch = new(FileJobKind.Copy, "/dest", [Item], 2, false, []);

    private static int? AskRule(params Key[] keys)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        var pending = new Queue<Key>(keys);
        bool shown = false;
        int ticks = 0;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (++ticks > 300) throw new TimeoutException();
            if (app.TopRunnableView is not ConflictRuleDialog) return !shown;
            shown = true;
            app.Keyboard.RaiseKeyDownEvent(pending.Count > 0 ? pending.Dequeue() : Key.Esc);
            return true;
        });
        int? answer = null;
        ConflictRuleDialog.Ask(app, null!, Batch, value => answer = value);
        return answer;
    }

    [Fact]
    public void Initial_enter_does_not_select_a_destructive_rule()
    {
        Assert.Null(AskRule(Key.Enter, Key.Esc));
    }

    [Fact]
    public void Space_selects_a_rule_and_enter_applies_it()
    {
        Assert.Equal(ConflictRuleDialog.Merge, AskRule(Key.Space, Key.Enter));
    }

    [Fact]
    public void Click_selects_a_rule_and_enter_applies_it()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        int step = 0;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not ConflictRuleDialog dialog) return step == 0;
            if (step++ == 0)
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = dialog.FirstRow.ViewportToScreen(new System.Drawing.Point(2, 0)) });
            else if (step == 2)
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            else
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            return true;
        });
        int? answer = null;
        ConflictRuleDialog.Ask(app, null!, Batch, value => answer = value);
        Assert.Equal(ConflictRuleDialog.Merge, answer);
    }

    [Fact]
    public void Initial_single_enter_cancels()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        bool shown = false;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not SingleQuestion) return !shown;
            shown = true;
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            return false;
        });
        int? answer = null;
        SingleQuestion.Ask(app, null!, Batch, Item, null, value => answer = value);
        Assert.Equal(SingleQuestion.Cancel, answer);
    }
    [Fact]
    public void Hosted_suffix_refuses_occupied_name_then_accepts_correction()
    {
        string folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a_bkp.txt"), "occupied");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null);
            var first = new FileConflict(Path.Combine(folder, "src", "a.txt"), Path.Combine(folder, "a.txt"), false, true, null, null, null, null);
            var second = first with { Source = Path.Combine(folder, "src", "b.txt"), Target = Path.Combine(folder, "b.txt") };
            var batch = new ConflictBatch(FileJobKind.Copy, folder, [first, second], 2, false, []);
            IReadOnlyDictionary<string, ConflictDecision>? answer = null;
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<View> Descendants(View view) => view.SubViews.SelectMany(child => new[] { child }.Concat(Descendants(child)));
            IEnumerable<bool> Steps()
            {
                workspace.Browse();
                BrowserView browser = Descendants(workspace).OfType<BrowserView>().Single();
                DialogScope scope = DialogScope.Of(browser)!;
                ConflictPrompts.Rename(app, browser, batch, batch.Items, true, new Dictionary<string, ConflictDecision>(), result => answer = result);
                foreach (bool tick in UiScenario.Until(() => scope.TopDialog is ConflictRenameDialog, "rename dialog")) yield return tick;
                View dialog = scope.TopDialog!;
                TextField field = Descendants(dialog).OfType<TextField>().Single();
                Assert.Equal("_bkp", field.Text);
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                yield return true;
                Assert.Same(dialog, scope.TopDialog);
                Assert.Null(answer);
                Assert.Equal("_bkp", field.Text);
                field.Text = "_backup";
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                foreach (bool tick in UiScenario.Until(() => answer is not null, "rename answer")) yield return tick;
                Assert.Equal("a_backup.txt", answer![first.Source].Name);
                Assert.Equal("b_backup.txt", answer[second.Source].Name);
            }
        }
        finally { Directory.Delete(folder, true); }
    }
}
