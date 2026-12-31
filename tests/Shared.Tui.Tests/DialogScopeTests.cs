using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Text;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Configuration;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

// Dialog scopes: dialogs shown from a tab's content are hosted in the tab's root, and the other tabs stay usable. Each step runs in
// its own timer, so the application's loop runs between steps and deferred teardowns happen before the next step looks.
[Collection("Terminal GUI")]
public sealed class DialogScopeTests
{
    private const int W = 80;
    private const int H = 24;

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

    // Runs the steps in order, each in its own timer, then stops the window. A failing step stops the later ones, and its exception is
    // rethrown after the application has stopped.
    private static void Drive(IApplication app, Window top, params Action[] steps)
    {
        Exception? failure = null;
        for (int i = 0; i < steps.Length; i++)
        {
            Action step = steps[i];
            app.AddTimeout(TimeSpan.FromMilliseconds(150 + (150 * i)), () =>
            {
                try
                {
                    if (failure is null)
                    {
                        app.LayoutAndDraw();
                        step();
                    }
                }
                catch (Exception ex)
                {
                    failure = ex;
                }

                return false;
            });
        }

        app.AddTimeout(TimeSpan.FromMilliseconds(150 + (150 * steps.Length)), () =>
        {
            app.RequestStop(top);

            return false;
        });
        app.Run(top);

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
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

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () =>
            {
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
            });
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

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () =>
            {
                layersBefore = t.RootA.SubViews.Count;
                DialogScope.Show(app, t.ContentA, dialog, d =>
                {
                    results.Add(d.Result);
                    disposedInCallback = dialog.Disposed;
                });
            },
            () =>
            {
                dialog.Ok.SetFocus();
                Press(app, Key.Enter);
            },
            () =>
            {
                Assert.Equal(new int?[] { 1 }, results);
                Assert.False(disposedInCallback);
                Assert.True(dialog.Disposed);
                Assert.Equal(layersBefore, t.RootA.SubViews.Count);
                Assert.False(DialogScope.Of(t.ContentA)!.HasOpenDialog);
                Assert.True(t.ContentA.HasFocus);
            });
    }

    [Fact]
    public void Esc_cancels_with_no_result_and_leaves_the_window_running()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var results = new List<int?>();
        ScopedDialog dialog = new("Esc");

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () => DialogScope.Show(app, t.ContentA, dialog, d => results.Add(d.Result)),
            () => Press(app, Key.Esc),
            () =>
            {
                Assert.Equal(new int?[] { null }, results);
                Assert.Same(t.Top, app.TopRunnableView);
                Assert.True(t.Top.IsRunning);
                Assert.False(t.Top.StopRequested);
                Assert.True(dialog.Disposed);
                Assert.True(t.ContentA.HasFocus);
            });
    }

    [Fact]
    public void Unhandled_keys_stop_at_the_layer_and_Tab_still_cycles_in_the_dialog()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        ScopedDialog dialog = new("Keys");
        DialogScope scope = DialogScope.Of(t.ContentA)!;

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () => DialogScope.Show(app, t.ContentA, dialog, _ => { }),
            () =>
            {
                dialog.Ok.SetFocus();
                t.Log.Clear();
                Press(app, Key.F7);
                Press(app, Key.X);
            },
            () =>
            {
                Assert.Empty(t.Log);
                Assert.True(scope.HasOpenDialog);
                Assert.True(dialog.Ok.HasFocus);
            },
            () =>
            {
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
            });
    }

    [Fact]
    public void A_click_outside_the_dialog_never_reaches_the_content_and_a_click_on_OK_accepts()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var results = new List<int?>();
        ScopedDialog dialog = new("Clicks");

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () => DialogScope.Show(app, t.ContentA, dialog, d => results.Add(d.Result)),
            () =>
            {
                t.Log.Clear();
                Click(app, new Point(2, 1));
            },
            () =>
            {
                Assert.DoesNotContain(t.Log, entry => entry.StartsWith("A.mouse", StringComparison.Ordinal));
                Assert.Empty(results);
                Assert.True(DialogScope.Of(t.ContentA)!.HasOpenDialog);
                Click(app, Center(dialog.Ok));
            },
            () => Assert.Equal(new int?[] { 1 }, results));
    }

    [Fact]
    public void Focus_comes_back_to_the_dialog_after_a_root_switch_and_a_content_focus_is_pulled_back()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var results = new List<int?>();
        ScopedDialog dialog = new("Focus");
        View? remembered = null;

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () =>
            {
                DialogScope.Show(app, t.ContentA, dialog, d => results.Add(d.Result));
                dialog.First.SetFocus();
            },
            () =>
            {
                // The view that had focus while the dialog was open, as the workspace would remember it.
                remembered = t.RootA.MostFocused;
                Assert.NotNull(remembered);
                t.RootA.Visible = false;
                t.RootB.Visible = true;
                t.RootB.SetFocus();
            },
            () =>
            {
                t.RootB.Visible = false;
                t.RootA.Visible = true;
                remembered!.SetFocus();
                Assert.True(dialog.First.HasFocus);
            },
            () =>
            {
                t.ContentA.SetFocus();
            },
            () =>
            {
                Assert.True(dialog.HasFocus);
                Assert.False(t.ContentA.HasFocus);
                Assert.Empty(results);
            });
    }

    // Shows a dialog in a state that must not host it: the callback must run before Show returns, and the dialog must have been run
    // application-modally (it is the top runnable while it is open). A watch closes it if it is never shown, so the test cannot hang.
    private static void AssertFallback(Action<Tabs> arrange, Func<Tabs, View?> from)
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        ScopedDialog dialog = new("Fallback");
        var order = new List<string>();
        bool wasTop = false;
        bool closedByWatch = false;

        Drive(app, t.Top,
            () => arrange(t),
            () =>
            {
                app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
                {
                    if (dialog.IsRunning)
                    {
                        wasTop = ReferenceEquals(app.TopRunnableView, dialog);
                        closedByWatch = true;
                        dialog.RequestStop();
                    }

                    return false;
                });

                DialogScope.Show(app, from(t), dialog, d => order.Add(d.Result is null ? "closed:null" : $"closed:{d.Result}"));
                order.Add("returned");
            },
            () =>
            {
                Assert.True(closedByWatch, "The dialog was not run application-modally.");
                Assert.True(wasTop);
                Assert.Equal(new[] { "closed:null", "returned" }, order);
                Assert.True(dialog.Disposed);
                Assert.Same(t.Top, app.TopRunnableView);
            });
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

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () =>
            {
                DialogScope.Show(app, t.ContentA, lower, d => lowerResults.Add(d.Result));
                lower.First.SetFocus();
            },
            () =>
            {
                // Shown from the lower dialog's own content, so the scope is found through the superviews.
                DialogScope.Show(app, lower, upper, d => upperResults.Add(d.Result));
                Assert.Same(upper, DialogScope.Of(lower)!.TopDialog);
                Assert.True(upper.HasFocus);
            },
            () => Press(app, Key.Esc),
            () =>
            {
                Assert.Equal(new int?[] { null }, upperResults);
                Assert.Same(lower, DialogScope.Of(t.ContentA)!.TopDialog);
                Assert.True(lower.First.HasFocus);
                Assert.Empty(lowerResults);
                lower.Ok.SetFocus();
                Press(app, Key.Enter);
            },
            () =>
            {
                Assert.Equal(new int?[] { 1 }, lowerResults);
                Assert.True(t.ContentA.HasFocus);
                Assert.False(DialogScope.Of(t.ContentA)!.HasOpenDialog);
            });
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

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () =>
            {
                DialogScope.Show(app, t.ContentA, lower, d => order.Add($"lower:{d.Result?.ToString() ?? "null"}"));
                DialogScope.Show(app, t.ContentA, upper, d => order.Add($"upper:{d.Result?.ToString() ?? "null"}"));
            },
            () =>
            {
                bool all = scope.CancelAll();

                // Both callbacks ran before CancelAll returned.
                Assert.True(all);
                Assert.Equal(new[] { "upper:null", "lower:null" }, order);
                Assert.False(scope.HasOpenDialog);
                Assert.Null(scope.TopDialog);
                Assert.True(upper.Disposed);
                Assert.True(lower.Disposed);
                Assert.True(t.ContentA.HasFocus);
            });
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

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () => DialogScope.Show(app, t.ContentA, first, _ => DialogScope.Show(app, t.ContentA, opened, _ => { })),
            () =>
            {
                all = scope.CancelAll();

                Assert.False(all);
                Assert.True(scope.HasOpenDialog);
                Assert.Same(opened, scope.TopDialog);
            },
            () =>
            {
                Assert.True(scope.CancelAll());
                Assert.False(scope.HasOpenDialog);
                Assert.True(opened.Disposed);
            });
    }

    [Fact]
    public void Confirm_Ask_in_a_scope_has_Yes_focused_and_answers_by_Enter_and_Esc()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var answers = new List<bool>();
        Dialog? shown = null;

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () =>
            {
                Confirm.Ask(app, t.ContentA, "Quit", "Really quit?", answered => answers.Add(answered));
                shown = DialogScope.Of(t.ContentA)!.TopDialog as Dialog;
                Assert.NotNull(shown);
                Assert.Equal(new[] { "_Yes", "_No" }, shown!.Buttons.Select(b => b.Text));
                Assert.True(shown.Buttons[0].HasFocus);
                Assert.Empty(answers);
                Press(app, Key.Enter);
            },
            () =>
            {
                Assert.Equal(new[] { true }, answers);
                Confirm.Ask(app, t.ContentA, "Quit", "Really quit?", answered => answers.Add(answered));
                Press(app, Key.Esc);
            },
            () => Assert.Equal(new[] { true, false }, answers));
    }

    [Fact]
    public void Confirm_Choose_in_a_scope_orders_buttons_maps_each_answer_and_cancels_with_null()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var answers = new List<int?>();
        string[] choices = ["Save", "Discard", "Cancel"];

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () =>
            {
                Confirm.Choose(app, t.ContentA, "Close", "Save changes?", choices, answers.Add);
                var shown = (Dialog)DialogScope.Of(t.ContentA)!.TopDialog!;
                Assert.Equal(new[] { "Save", "Discard", "Cancel" }, shown.Buttons.Select(b => b.Text));
                Assert.True(shown.Buttons[0].HasFocus);
                Press(app, Key.Enter);
            },
            () =>
            {
                Assert.Equal(new int?[] { 0 }, answers);
                Confirm.Choose(app, t.ContentA, "Close", "Save changes?", choices, answers.Add);
            },
            () =>
            {
                var shown = (Dialog)DialogScope.Of(t.ContentA)!.TopDialog!;
                Button discard = shown.Buttons.Single(b => b.Text == "Discard");
                Click(app, Center(discard));
            },
            () =>
            {
                Assert.Equal(new int?[] { 0, 1 }, answers);
                Confirm.Choose(app, t.ContentA, "Close", "Save changes?", choices, answers.Add);
                Press(app, Key.Esc);
            },
            () =>
            {
                Assert.Equal(new int?[] { 0, 1, null }, answers);
                Assert.True(t.ContentA.HasFocus);
            });
    }

    [Fact]
    public void Scrolling_a_long_question_does_not_accept_it_and_Esc_cancels()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var fields = Enumerable.Range(1, 50).Select(i => new DialogField("Line", $"Item {i}")).ToArray();
        var answers = new List<int?>();
        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () => Confirm.Choose(app, t.ContentA, "Question", fields, ["Yes", "No"], answers.Add),
            () => Press(app, Key.Tab.WithShift),
            () => Press(app, Key.End),
            () =>
            {
                var shown = (Dialog)DialogScope.Of(t.ContentA)!.TopDialog!;
                var body = shown.SubViews.OfType<ListView>().Single();
                Assert.True(body.HasFocus);
                Assert.Equal(49, body.SelectedItem);
                Press(app, Key.Enter);
            },
            () =>
            {
                Assert.Empty(answers);
                Press(app, Key.Esc);
            },
            () => Assert.Equal(new int?[] { null }, answers));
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

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () =>
            {
                // The application-modal path: the message box is the top runnable while it is open, so its properties are read then.
                app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
                {
                    if (app.TopRunnable is Dialog box)
                    {
                        fallback = Describe(box);
                        box.RequestStop();
                    }

                    return false;
                });
                Confirm.Choose(app, null, "Close", "Save changes?", choices, r => fallbackResult = r ?? -1);
                fallbackClosed = true;
            },
            () =>
            {
                Confirm.Choose(app, t.ContentA, "Close", "Save changes?", choices, _ => { });
                hosted = Describe((Dialog)DialogScope.Of(t.ContentA)!.TopDialog!);
                Press(app, Key.Esc);
            },
            () =>
            {
                Assert.True(fallbackClosed);
                Assert.Equal(-1, fallbackResult);
                Assert.NotNull(fallback);
                Assert.Equal(fallback, hosted);
            });
    }

    [Fact]
    public void Confirm_Error_in_a_scope_stacks_over_the_dialog_and_returns_focus_to_it()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        var lower = new ScopedDialog("Form");
        int closedCount = 0;
        View? remembered = null;

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () =>
            {
                DialogScope.Show(app, t.ContentA, lower, _ => { });
                lower.First.SetFocus();
            },
            () =>
            {
                remembered = t.Top.MostFocused;
                Confirm.Error(app, lower, "Value", "Not a number.", () => closedCount++);
                var error = (Dialog)DialogScope.Of(t.ContentA)!.TopDialog!;
                Assert.NotSame(lower, error);
                Assert.Equal(SchemeManager.SchemesToSchemeName(Schemes.Error), error.SchemeName);
                Assert.Equal(0, closedCount);
                Press(app, Key.Enter);
            },
            () =>
            {
                Assert.Equal(1, closedCount);
                Assert.Same(lower, DialogScope.Of(t.ContentA)!.TopDialog);
                Assert.Same(remembered, t.Top.MostFocused);
            });
    }

    [Fact]
    public void Confirm_Error_fallback_matches_the_error_message_box()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        string? fallback = null;
        string? hosted = null;
        int closedCount = 0;

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () =>
            {
                app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
                {
                    if (app.TopRunnable is Dialog box)
                    {
                        fallback = Describe(box);
                        box.RequestStop();
                    }

                    return false;
                });
                Confirm.Error(app, null, "Value", "Not a number.", () => closedCount++);
            },
            () =>
            {
                Assert.Equal(1, closedCount);
                Confirm.Error(app, t.ContentA, "Value", "Not a number.", () => closedCount++);
                hosted = Describe((Dialog)DialogScope.Of(t.ContentA)!.TopDialog!);
                Press(app, Key.Enter);
            },
            () =>
            {
                Assert.Equal(2, closedCount);
                Assert.NotNull(fallback);
                Assert.Equal(fallback, hosted);
            });
    }

    [Fact]
    public void A_redraw_of_the_content_alone_keeps_the_dialog_on_the_screen()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        ScopedDialog dialog = new("Redraw");

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () => DialogScope.Show(app, t.ContentA, dialog, _ => { }),
            () =>
            {
                string[] before = Rows(app);
                Assert.Contains(before, row => row.Contains("Redraw", StringComparison.Ordinal));

                t.ContentA.SetNeedsDraw();
                app.LayoutAndDraw();

                string[] after = Rows(app);
                Assert.True(before.SequenceEqual(after), string.Join("\n", after));
                Press(app, Key.Esc);
            });
    }

    [Fact]
    public void A_redraw_of_changed_content_updates_it_around_the_dialog()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        ScopedDialog dialog = new("Redraw");

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () => DialogScope.Show(app, t.ContentA, dialog, _ => { }),
            () =>
            {
                string before = Area(app, dialog);
                Assert.Contains("Redraw", before, StringComparison.Ordinal);
                Assert.StartsWith("A00", RowText(app, 0), StringComparison.Ordinal);

                t.ContentA.Text = string.Join("\n", Enumerable.Range(0, H).Select(i => $"C{i:00} " + new string(':', 60)));
                t.ContentA.SetNeedsDraw();
                app.LayoutAndDraw();

                Assert.StartsWith("C00", RowText(app, 0), StringComparison.Ordinal);
                Assert.True(before == Area(app, dialog), string.Join("\n", Rows(app)));
                Press(app, Key.Esc);
            });
    }

    [Fact]
    public void A_redraw_of_the_lower_dialog_keeps_the_upper_one_whole()
    {
        using IApplication app = NewApp();
        var t = new Tabs();
        ScopedDialog lower = new("Lower");
        ScopedDialog upper = new("Upper") { X = Pos.Center() + 8, Y = Pos.Center() + 3 };

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () => DialogScope.Show(app, t.ContentA, lower, _ => { }),
            () => DialogScope.Show(app, lower, upper, _ => { }),
            () =>
            {
                string before = Area(app, upper);
                Assert.Contains("Upper", before, StringComparison.Ordinal);
                Assert.True(lower.Border.FrameToScreen().IntersectsWith(upper.Border.FrameToScreen()));

                lower.SetNeedsDraw();
                app.LayoutAndDraw();

                Assert.True(before == Area(app, upper), string.Join("\n", Rows(app)));
                Press(app, Key.Esc);
            },
            () => Press(app, Key.Esc));
    }

    [Fact]
    public void CancelAll_on_an_empty_scope_returns_true()
    {
        using IApplication app = NewApp();
        var t = new Tabs();

        Drive(app, t.Top,
            () => t.ContentA.SetFocus(),
            () => Assert.True(DialogScope.Of(t.ContentA)!.CancelAll()));
    }
}
