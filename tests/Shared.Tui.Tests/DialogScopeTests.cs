using System.Drawing;
using System.Text;
using Shared.Tui;
using Shared.Tui.TestSupport;
using Terminal.Gui.App;
using Terminal.Gui.Configuration;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

// Dialog scopes: dialogs shown from a tab's content are hosted in the tab's root, and the other tabs stay usable. A test's steps run
// on ticks of the application's loop, and a step that relies on deferred work, such as a teardown, waits until it has happened.
[Collection("Terminal GUI")]
public sealed class DialogScopeTests
{
    private const int W = 80;
    private const int H = 24;
    private const int MaxWatchTicks = 400;

    // A focusable tab content view. It logs the keys and mouse events it receives and draws a recognisable pattern.
    private sealed class Content : View
    {
        private readonly List<string> _log;

        public Content(string id, List<string> log)
        {
            Id = id;
            _log = log;
            X = 0;
            Y = 0;
            Width = Dim.Fill();
            Height = Dim.Fill();
            CanFocus = true;
            Text = string.Join("\n", Enumerable.Range(0, H).Select(i => $"{id}{i:00} " + new string('.', 60)));
        }

        protected override bool OnKeyDown(Key key)
        {
            _log.Add($"{Id}.key {key}");

            return false;
        }

        protected override bool OnMouseEvent(Mouse mouse)
        {
            _log.Add($"{Id}.mouse {mouse.Flags}");

            return false;
        }
    }

    // A scoped dialog with two fields and Cancel/OK. OK is the default, as in a message box. Dispose is recorded.
    private sealed class ScopedDialog : Dialog, IScopedDialog
    {
        public ScopedDialog(string title)
        {
            Title = title;
            X = Pos.Center();
            Y = Pos.Center();
            First = new TextField { Id = "first", Text = "first", Width = 20 };
            Add(First);
            Cancel = new Button { Text = "Cancel" };
            Ok = new Button { Text = "OK" };
            AddButton(Cancel);
            AddButton(Ok);
            TabRing.Attach(this);
        }

        public TextField First { get; }

        public Button Ok { get; }

        public Button Cancel { get; }

        public bool Disposed { get; private set; }

        public int RequestStopCount { get; private set; }

        public override void RequestStop()
        {
            RequestStopCount++;
            if (!DialogScope.Stop(this))
            {
                base.RequestStop();
            }
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    // The tabs: an area holding two tab roots, one visible, inside a window that is the application's main runnable.
    private sealed class Tabs
    {
        public Tabs()
        {
            Log = [];
            ContentA = new Content("A", Log);
            ContentB = new Content("B", Log);
            RootA = new View { Id = "rootA", X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
            RootB = new View { Id = "rootB", X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true, Visible = false };
            RootA.Add(ContentA);
            RootB.Add(ContentB);
            Area = new View { Id = "area", X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
            Area.Add(RootA, RootB);
            Top = new Window { Id = "top", BorderStyle = LineStyle.None, X = 0, Y = 0, Width = W, Height = H };
            Top.Add(Area);

            RootA.KeyDown += (_, k) => Log.Add($"rootA.key {k}");
            Top.KeyDown += (_, k) => Log.Add($"top.key {k}");
            DialogScope.Mark(RootA);
            DialogScope.Mark(RootB);
        }

        public List<string> Log { get; }

        public Window Top { get; }

        public View Area { get; }

        public View RootA { get; }

        public View RootB { get; }

        public Content ContentA { get; }

        public Content ContentB { get; }
    }

    // Ends the tick, waits for the condition if there is one, then lays out and draws for the next step.
    private static IEnumerable<bool> Next(IApplication app, Func<bool>? ready = null, string what = "")
    {
        yield return true;
        if (ready is not null)
        {
            foreach (bool tick in UiScenario.Until(ready, what)) yield return tick;
        }

        app.LayoutAndDraw();
    }

    // For a check that something did not happen, which cannot be waited for: lets the work queued so far run first. A teardown or a
    // pull of focus is posted with a zero timeout, and those run in the order they were posted, so before the one posted here.
    private static IEnumerable<bool> Settled(IApplication app)
    {
        bool ran = false;
        app.AddTimeout(TimeSpan.Zero, () =>
        {
            ran = true;

            return false;
        });

        return Next(app, () => ran, "The queued work");
    }

    // Acts once on a dialog that a step runs modally, when it is the wanted top runnable. The step is blocked in the dialog's run
    // loop, where the scenario does not tick, so the watch has its own limit: then it closes the dialog on top, so the test cannot
    // hang, and the test's assertions fail.
    private static void Watch(IApplication app, Func<bool> wanted, Action act)
    {
        int ticks = 0;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (wanted())
            {
                act();

                return false;
            }

            if (++ticks > MaxWatchTicks && app.TopRunnable is Dialog box)
            {
                box.RequestStop();

                return false;
            }

            return true;
        });
    }

    private static IApplication NewApp()
    {
        IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(W, H);

        return app;
    }

    private static string RowText(IApplication app, int row)
    {
        var sb = new StringBuilder();
        for (int c = 0; c < W; c++)
        {
            sb.Append(app.Driver!.Contents![row, c].Grapheme);
        }

        return sb.ToString().TrimEnd();
    }

    private static string[] Rows(IApplication app) => Enumerable.Range(0, H).Select(row => RowText(app, row)).ToArray();

    // The text of the screen inside a view's border.
    private static string Area(IApplication app, Dialog d)
    {
        Rectangle r = d.Border.FrameToScreen();
        string[] rows = Rows(app);

        return string.Join("\n", Enumerable.Range(r.Y, r.Height).Select(row => rows[row].PadRight(W).Substring(r.X, r.Width)));
    }

    private static Point Center(View v)
    {
        Rectangle r = v.FrameToScreen();

        return new Point(r.X + (r.Width / 2), r.Y);
    }

    private static void Click(IApplication app, Point p)
    {
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = p });
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = p });
    }

    private static void Press(IApplication app, Key key) => app.Keyboard.RaiseKeyDownEvent(key);

    // The properties a message box is built from. Compared between a hosted ConfirmDialog and the MessageBox it replaces.
    private static string Describe(Dialog d) =>
        $"{d.Title}|{d.Text}|{d.BorderStyle}|{d.ButtonAlignment}|{d.SchemeName}|{d.TextAlignment}|{d.VerticalTextAlignment}" +
        $"|{d.TextFormatter.WordWrap}|{d.TextFormatter.MultiLine}|{d.HotKeySpecifier}" +
        $"|{string.Join(",", d.Buttons.Select(b => b.Text + (b.IsDefault ? "*" : string.Empty)))}";

    [Fact]
    public void Mark_is_idempotent_and_Of_finds_the_nearest_scope()
    {
        var root = new View();
        var child = new View();
        var grandchild = new View();
        root.Add(child);
        child.Add(grandchild);

        DialogScope scope = DialogScope.Mark(root);

        Assert.Same(scope, DialogScope.Mark(root));
        Assert.Same(scope, DialogScope.Of(grandchild));
        Assert.Null(DialogScope.Of(new View()));
        Assert.Null(DialogScope.Of(null));
        Assert.False(DialogScope.Stop(new View()));
    }

    [Fact]
    public void Show_in_a_usable_scope_hosts_the_dialog_without_running_it()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var results = new List<int?>();
        ScopedDialog dialog = new("Hosted");
        DialogScope scope = DialogScope.Of(t.ContentA)!;

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            DialogScope.Show(app, t.ContentA, dialog, d => results.Add(d.Result));

            Assert.Same(t.Top, app.TopRunnableView);
            Assert.False(dialog.IsRunning);
            Assert.Empty(results);
            Assert.True(scope.HasOpenDialog);
            Assert.True(DialogScope.Of(t.ContentA)!.HasOpenDialog);
            Assert.Same(dialog, scope.TopDialog);
            Assert.True(dialog.HasFocus);

            // The tab's content still draws outside the dialog.
            app.LayoutAndDraw();
            Assert.StartsWith("A00", RowText(app, 0), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Enter_on_OK_runs_the_callback_once_and_closes_the_layer()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var results = new List<int?>();
        ScopedDialog dialog = new("Enter");
        bool disposedInCallback = true;
        int layersBefore = 0;

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            layersBefore = t.RootA.SubViews.Count;
            DialogScope.Show(app, t.ContentA, dialog, d =>
            {
                results.Add(d.Result);
                disposedInCallback = dialog.Disposed;
            });
            foreach (bool tick in Next(app)) yield return tick;
            dialog.Ok.SetFocus();
            Press(app, Key.Enter);
            foreach (bool tick in Next(app, () => dialog.Disposed, "The dialog's teardown")) yield return tick;
            Assert.Equal(new int?[] { 1 }, results);
            Assert.False(disposedInCallback);
            Assert.True(dialog.Disposed);
            Assert.Equal(layersBefore, t.RootA.SubViews.Count);
            Assert.False(DialogScope.Of(t.ContentA)!.HasOpenDialog);
            Assert.True(t.ContentA.HasFocus);
        }
    }

    [Fact]
    public void Esc_cancels_with_no_result_and_leaves_the_window_running()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var results = new List<int?>();
        ScopedDialog dialog = new("Esc");

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            DialogScope.Show(app, t.ContentA, dialog, d => results.Add(d.Result));
            foreach (bool tick in Next(app)) yield return tick;
            Press(app, Key.Esc);
            foreach (bool tick in Next(app, () => dialog.Disposed, "The dialog's teardown")) yield return tick;
            Assert.Equal(new int?[] { null }, results);
            Assert.Same(t.Top, app.TopRunnableView);
            Assert.True(t.Top.IsRunning);
            Assert.False(t.Top.StopRequested);
            Assert.True(dialog.Disposed);
            Assert.True(t.ContentA.HasFocus);
        }
    }

    [Fact]
    public void Unhandled_keys_stop_at_the_layer_and_Tab_still_cycles_in_the_dialog()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        ScopedDialog dialog = new("Keys");
        DialogScope scope = DialogScope.Of(t.ContentA)!;

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            DialogScope.Show(app, t.ContentA, dialog, _ => { });
            foreach (bool tick in Next(app)) yield return tick;
            dialog.Ok.SetFocus();
            t.Log.Clear();
            Press(app, Key.F7);
            Press(app, Key.X);
            foreach (bool tick in Settled(app)) yield return tick;
            Assert.Empty(t.Log);
            Assert.True(scope.HasOpenDialog);
            Assert.True(dialog.Ok.HasFocus);
            foreach (bool tick in Next(app)) yield return tick;
            // From OK, Tab wraps to the field and goes round the ring; the tab's root, which may bind Tab itself, never gets it.
            View[] expected = [dialog.First, dialog.Cancel, dialog.Ok, dialog.First];
            for (int i = 0; i < expected.Length; i++)
            {
                Press(app, Key.Tab);
                Assert.True(expected[i].HasFocus, $"Tab {i + 1} did not focus {expected[i].Id ?? expected[i].Text}");
                Assert.False(t.ContentA.HasFocus);
            }

            Press(app, Key.Tab.WithShift);
            Assert.True(dialog.Ok.HasFocus);
            Assert.DoesNotContain(t.Log, entry => entry.Contains("Tab", StringComparison.Ordinal));

            Press(app, Key.Esc);
            foreach (bool tick in Next(app, () => dialog.Disposed, "The dialog's teardown")) yield return tick;
        }
    }

    [Fact]
    public void A_click_outside_the_dialog_never_reaches_the_content_and_a_click_on_OK_accepts()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var results = new List<int?>();
        ScopedDialog dialog = new("Clicks");

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            DialogScope.Show(app, t.ContentA, dialog, d => results.Add(d.Result));
            foreach (bool tick in Next(app)) yield return tick;
            t.Log.Clear();
            Click(app, new Point(2, 1));
            foreach (bool tick in Settled(app)) yield return tick;
            Assert.DoesNotContain(t.Log, entry => entry.StartsWith("A.mouse", StringComparison.Ordinal));
            Assert.Empty(results);
            Assert.True(DialogScope.Of(t.ContentA)!.HasOpenDialog);
            Click(app, Center(dialog.Ok));
            foreach (bool tick in Next(app, () => dialog.Disposed, "The click on OK closing the dialog")) yield return tick;
            Assert.Equal(new int?[] { 1 }, results);
        }
    }

    [Fact]
    public void Focus_comes_back_to_the_dialog_after_a_root_switch_and_a_content_focus_is_pulled_back()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var results = new List<int?>();
        ScopedDialog dialog = new("Focus");
        View? remembered = null;

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            DialogScope.Show(app, t.ContentA, dialog, d => results.Add(d.Result));
            dialog.First.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            // The view that had focus while the dialog was open, as the workspace would remember it.
            remembered = t.RootA.MostFocused;
            Assert.NotNull(remembered);
            t.RootA.Visible = false;
            t.RootB.Visible = true;
            t.RootB.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            t.RootB.Visible = false;
            t.RootA.Visible = true;
            remembered!.SetFocus();
            Assert.True(dialog.First.HasFocus);
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app, () => dialog.HasFocus, "Pulling the focus back to the dialog")) yield return tick;
            foreach (bool tick in Settled(app)) yield return tick;
            Assert.True(dialog.HasFocus);
            Assert.False(t.ContentA.HasFocus);
            Assert.Empty(results);
        }
    }

    // Shows a dialog in a state that must not host it: the callback must run before Show returns, and the dialog must have been run
    // application-modally (it is the top runnable while it is open). A watch closes it, or whatever else is run in its place.
    private static void AssertFallback(Action<Tabs> arrange, Func<Tabs, View?> from)
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        ScopedDialog dialog = new("Fallback");
        var order = new List<string>();
        bool wasTop = false;
        bool closedByWatch = false;

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            arrange(t);
            foreach (bool tick in Next(app)) yield return tick;
            Watch(app, () => ReferenceEquals(app.TopRunnableView, dialog), () =>
            {
                wasTop = dialog.IsRunning;
                closedByWatch = true;
                dialog.RequestStop();
            });

            DialogScope.Show(app, from(t), dialog, d => order.Add(d.Result is null ? "closed:null" : $"closed:{d.Result}"));
            order.Add("returned");
            foreach (bool tick in Next(app)) yield return tick;
            Assert.True(closedByWatch, "The dialog was not run application-modally.");
            Assert.True(wasTop);
            Assert.Equal(new[] { "closed:null", "returned" }, order);
            Assert.True(dialog.Disposed);
            Assert.Same(t.Top, app.TopRunnableView);
        }
    }

    [Fact]
    public void Fallback_when_the_tab_is_hidden_runs_the_dialog_application_modally()
    {
        AssertFallback(t =>
        {
            t.RootA.Visible = false;
            t.RootB.Visible = true;
        }, t => t.ContentA);
    }

    [Fact]
    public void Fallback_when_an_ancestor_is_disabled_runs_the_dialog_application_modally()
    {
        AssertFallback(t => t.Area.Enabled = false, t => t.ContentA);
    }

    [Fact]
    public void Fallback_without_a_scope_runs_the_dialog_application_modally()
    {
        AssertFallback(_ => { }, _ => null);
    }

    [Fact]
    public void Stacked_dialog_closing_restores_focus_to_the_dialog_below()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var lower = new ScopedDialog("Lower");
        var upper = new ScopedDialog("Upper");
        var lowerResults = new List<int?>();
        var upperResults = new List<int?>();

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            DialogScope.Show(app, t.ContentA, lower, d => lowerResults.Add(d.Result));
            lower.First.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            // Shown from the lower dialog's own content, so the scope is found through the superviews.
            DialogScope.Show(app, lower, upper, d => upperResults.Add(d.Result));
            Assert.Same(upper, DialogScope.Of(lower)!.TopDialog);
            Assert.True(upper.HasFocus);
            foreach (bool tick in Next(app)) yield return tick;
            Press(app, Key.Esc);
            foreach (bool tick in Next(app, () => upper.Disposed, "The upper dialog's teardown")) yield return tick;
            foreach (bool tick in Settled(app)) yield return tick;
            Assert.Equal(new int?[] { null }, upperResults);
            Assert.Same(lower, DialogScope.Of(t.ContentA)!.TopDialog);
            Assert.True(lower.First.HasFocus);
            Assert.Empty(lowerResults);
            lower.Ok.SetFocus();
            Press(app, Key.Enter);
            foreach (bool tick in Next(app, () => lower.Disposed, "The lower dialog's teardown")) yield return tick;
            Assert.Equal(new int?[] { 1 }, lowerResults);
            Assert.True(t.ContentA.HasFocus);
            Assert.False(DialogScope.Of(t.ContentA)!.HasOpenDialog);
        }
    }

    [Fact]
    public void CancelAll_cancels_every_dialog_top_first_and_synchronously()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var lower = new ScopedDialog("Lower");
        var upper = new ScopedDialog("Upper");
        var order = new List<string>();
        DialogScope scope = DialogScope.Of(t.ContentA)!;

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            DialogScope.Show(app, t.ContentA, lower, d => order.Add($"lower:{d.Result?.ToString() ?? "null"}"));
            DialogScope.Show(app, t.ContentA, upper, d => order.Add($"upper:{d.Result?.ToString() ?? "null"}"));
            foreach (bool tick in Next(app)) yield return tick;
            bool all = scope.CancelAll();

            // Both callbacks ran before CancelAll returned.
            Assert.True(all);
            Assert.Equal(new[] { "upper:null", "lower:null" }, order);
            Assert.False(scope.HasOpenDialog);
            Assert.Null(scope.TopDialog);
            Assert.True(upper.Disposed);
            Assert.True(lower.Disposed);
            Assert.True(t.ContentA.HasFocus);
        }
    }

    [Fact]
    public void CancelAll_returns_false_when_a_callback_opens_another_dialog()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var first = new ScopedDialog("First");
        var opened = new ScopedDialog("Opened");
        DialogScope scope = DialogScope.Of(t.ContentA)!;
        bool all = true;

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            DialogScope.Show(app, t.ContentA, first, _ => DialogScope.Show(app, t.ContentA, opened, _ => { }));
            foreach (bool tick in Next(app)) yield return tick;
            all = scope.CancelAll();

            Assert.False(all);
            Assert.True(scope.HasOpenDialog);
            Assert.Same(opened, scope.TopDialog);
            foreach (bool tick in Next(app)) yield return tick;
            Assert.True(scope.CancelAll());
            Assert.False(scope.HasOpenDialog);
            Assert.True(opened.Disposed);
        }
    }

    [Fact]
    public void Confirm_Ask_in_a_scope_has_Yes_focused_and_answers_by_Enter_and_Esc()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var answers = new List<bool>();
        Dialog? shown = null;

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            Confirm.Ask(app, t.ContentA, "Quit", "Really quit?", answered => answers.Add(answered));
            shown = DialogScope.Of(t.ContentA)!.TopDialog as Dialog;
            Assert.NotNull(shown);
            Assert.Equal(new[] { "_Yes", "_No" }, shown!.Buttons.Select(b => b.Text));
            Assert.True(shown.Buttons[0].HasFocus);
            Assert.Empty(answers);
            Press(app, Key.Enter);
            foreach (bool tick in Next(app, () => answers.Count >= 1, "The answer to Enter")) yield return tick;
            Assert.Equal(new[] { true }, answers);
            Confirm.Ask(app, t.ContentA, "Quit", "Really quit?", answered => answers.Add(answered));
            Press(app, Key.Esc);
            foreach (bool tick in Next(app, () => answers.Count >= 2, "The answer to Esc")) yield return tick;
            Assert.Equal(new[] { true, false }, answers);
        }
    }

    [Fact]
    public void Confirm_Choose_in_a_scope_orders_buttons_maps_each_answer_and_cancels_with_null()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var answers = new List<int?>();
        string[] choices = ["Save", "Discard", "Cancel"];

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            Confirm.Choose(app, t.ContentA, "Close", "Save changes?", choices, answers.Add);
            var first = (Dialog)DialogScope.Of(t.ContentA)!.TopDialog!;
            Assert.Equal(new[] { "Save", "Discard", "Cancel" }, first.Buttons.Select(b => b.Text));
            Assert.True(first.Buttons[0].HasFocus);
            Press(app, Key.Enter);
            foreach (bool tick in Next(app, () => answers.Count >= 1, "The answer to Enter")) yield return tick;
            Assert.Equal(new int?[] { 0 }, answers);
            Confirm.Choose(app, t.ContentA, "Close", "Save changes?", choices, answers.Add);
            foreach (bool tick in Next(app)) yield return tick;
            var second = (Dialog)DialogScope.Of(t.ContentA)!.TopDialog!;
            Button discard = second.Buttons.Single(b => b.Text == "Discard");
            Click(app, Center(discard));
            foreach (bool tick in Next(app, () => answers.Count >= 2, "The answer to the click")) yield return tick;
            Assert.Equal(new int?[] { 0, 1 }, answers);
            Confirm.Choose(app, t.ContentA, "Close", "Save changes?", choices, answers.Add);
            Press(app, Key.Esc);
            foreach (bool tick in Next(app, () => answers.Count >= 3, "The answer to Esc")) yield return tick;
            Assert.Equal(new int?[] { 0, 1, null }, answers);
            Assert.True(t.ContentA.HasFocus);
        }
    }

    [Fact]
    public void Scrolling_a_long_question_does_not_accept_it_and_Esc_cancels()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var fields = Enumerable.Range(1, 50).Select(i => new DialogField("Line", $"Item {i}")).ToArray();
        var answers = new List<int?>();
        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            Confirm.Choose(app, t.ContentA, "Question", fields, ["Yes", "No"], answers.Add);
            foreach (bool tick in Next(app)) yield return tick;
            Press(app, Key.Tab.WithShift);
            foreach (bool tick in Next(app)) yield return tick;
            Press(app, Key.End);
            foreach (bool tick in Next(app)) yield return tick;
            var shown = (Dialog)DialogScope.Of(t.ContentA)!.TopDialog!;
            var body = shown.SubViews.OfType<ListView>().Single();
            Assert.True(body.HasFocus);
            Assert.Equal(49, body.SelectedItem);
            Press(app, Key.Enter);
            foreach (bool tick in Settled(app)) yield return tick;
            Assert.Empty(answers);
            Press(app, Key.Esc);
            foreach (bool tick in Next(app, () => answers.Count >= 1, "The answer to Esc")) yield return tick;
            Assert.Equal(new int?[] { null }, answers);
        }
    }

    [Fact]
    public void Confirm_dialog_has_the_same_properties_as_the_message_box_it_replaces()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        string[] choices = ["Save", "Discard", "Cancel"];
        string? fallback = null;
        string? hosted = null;
        bool fallbackClosed = false;
        int? fallbackResult = null;

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            // The application-modal path: the message box is the top runnable while it is open, so its properties are read then.
            Watch(app, () => app.TopRunnable is Dialog, () =>
            {
                var box = (Dialog)app.TopRunnable!;
                fallback = Describe(box);
                box.RequestStop();
            });
            Confirm.Choose(app, null, "Close", "Save changes?", choices, r => fallbackResult = r ?? -1);
            fallbackClosed = true;
            foreach (bool tick in Next(app)) yield return tick;
            Confirm.Choose(app, t.ContentA, "Close", "Save changes?", choices, _ => { });
            hosted = Describe((Dialog)DialogScope.Of(t.ContentA)!.TopDialog!);
            Press(app, Key.Esc);
            foreach (bool tick in Next(app, () => !DialogScope.Of(t.ContentA)!.HasOpenDialog, "Esc closing the hosted dialog")) yield return tick;
            Assert.True(fallbackClosed);
            Assert.Equal(-1, fallbackResult);
            Assert.NotNull(fallback);
            Assert.Equal(fallback, hosted);
        }
    }

    [Fact]
    public void Confirm_Error_in_a_scope_stacks_over_the_dialog_and_returns_focus_to_it()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var lower = new ScopedDialog("Form");
        int closedCount = 0;
        View? remembered = null;

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            DialogScope.Show(app, t.ContentA, lower, _ => { });
            lower.First.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            remembered = t.Top.MostFocused;
            Confirm.Error(app, lower, "Value", "Not a number.", () => closedCount++);
            var error = (Dialog)DialogScope.Of(t.ContentA)!.TopDialog!;
            Assert.NotSame(lower, error);
            Assert.Equal(SchemeManager.SchemesToSchemeName(Schemes.Error), error.SchemeName);
            Assert.Equal(0, closedCount);
            Press(app, Key.Enter);
            foreach (bool tick in Next(app, () => closedCount >= 1, "Enter closing the error")) yield return tick;
            Assert.Equal(1, closedCount);
            Assert.Same(lower, DialogScope.Of(t.ContentA)!.TopDialog);
            Assert.Same(remembered, t.Top.MostFocused);
        }
    }

    [Fact]
    public void Confirm_Error_fallback_matches_the_error_message_box()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        string? fallback = null;
        string? hosted = null;
        int closedCount = 0;

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            Watch(app, () => app.TopRunnable is Dialog, () =>
            {
                var box = (Dialog)app.TopRunnable!;
                fallback = Describe(box);
                box.RequestStop();
            });
            Confirm.Error(app, null, "Value", "Not a number.", () => closedCount++);
            foreach (bool tick in Next(app)) yield return tick;
            Assert.Equal(1, closedCount);
            Confirm.Error(app, t.ContentA, "Value", "Not a number.", () => closedCount++);
            hosted = Describe((Dialog)DialogScope.Of(t.ContentA)!.TopDialog!);
            Press(app, Key.Enter);
            foreach (bool tick in Next(app, () => closedCount >= 2, "Enter closing the hosted error")) yield return tick;
            Assert.Equal(2, closedCount);
            Assert.NotNull(fallback);
            Assert.Equal(fallback, hosted);
        }
    }

    [Fact]
    public void A_redraw_of_the_content_alone_keeps_the_dialog_on_the_screen()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        ScopedDialog dialog = new("Redraw");

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            DialogScope.Show(app, t.ContentA, dialog, _ => { });
            foreach (bool tick in Next(app)) yield return tick;
            string[] before = Rows(app);
            Assert.Contains(before, row => row.Contains("Redraw", StringComparison.Ordinal));

            t.ContentA.SetNeedsDraw();
            app.LayoutAndDraw();

            string[] after = Rows(app);
            Assert.True(before.SequenceEqual(after), string.Join("\n", after));
            Press(app, Key.Esc);
            foreach (bool tick in Next(app, () => dialog.Disposed, "The dialog's teardown")) yield return tick;
        }
    }

    [Fact]
    public void A_redraw_of_changed_content_updates_it_around_the_dialog()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        ScopedDialog dialog = new("Redraw");

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            DialogScope.Show(app, t.ContentA, dialog, _ => { });
            foreach (bool tick in Next(app)) yield return tick;
            string before = Area(app, dialog);
            Assert.Contains("Redraw", before, StringComparison.Ordinal);
            Assert.StartsWith("A00", RowText(app, 0), StringComparison.Ordinal);

            t.ContentA.Text = string.Join("\n", Enumerable.Range(0, H).Select(i => $"C{i:00} " + new string(':', 60)));
            t.ContentA.SetNeedsDraw();
            app.LayoutAndDraw();

            Assert.StartsWith("C00", RowText(app, 0), StringComparison.Ordinal);
            Assert.True(before == Area(app, dialog), string.Join("\n", Rows(app)));
            Press(app, Key.Esc);
            foreach (bool tick in Next(app, () => dialog.Disposed, "The dialog's teardown")) yield return tick;
        }
    }

    [Fact]
    public void A_redraw_of_the_lower_dialog_keeps_the_upper_one_whole()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        ScopedDialog lower = new("Lower");
        ScopedDialog upper = new("Upper") { X = Pos.Center() + 8, Y = Pos.Center() + 3 };

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            DialogScope.Show(app, t.ContentA, lower, _ => { });
            foreach (bool tick in Next(app)) yield return tick;
            DialogScope.Show(app, lower, upper, _ => { });
            foreach (bool tick in Next(app)) yield return tick;
            string before = Area(app, upper);
            Assert.Contains("Upper", before, StringComparison.Ordinal);
            Assert.True(lower.Border.FrameToScreen().IntersectsWith(upper.Border.FrameToScreen()));

            lower.SetNeedsDraw();
            app.LayoutAndDraw();

            Assert.True(before == Area(app, upper), string.Join("\n", Rows(app)));
            Press(app, Key.Esc);
            foreach (bool tick in Next(app, () => upper.Disposed, "The upper dialog's teardown")) yield return tick;
            Press(app, Key.Esc);
            foreach (bool tick in Next(app, () => lower.Disposed, "The lower dialog's teardown")) yield return tick;
        }
    }

    [Fact]
    public void CancelAll_on_an_empty_scope_returns_true()
    {
        using IApplication app = NewApp();
        var t = new Tabs();

        UiScenario.Run(app, t.Top, Steps);

        IEnumerable<bool> Steps()
        {
            foreach (bool tick in Next(app)) yield return tick;
            t.ContentA.SetFocus();
            foreach (bool tick in Next(app)) yield return tick;
            Assert.True(DialogScope.Of(t.ContentA)!.CancelAll());
        }
    }
}
