using System.Reflection;
using System.Runtime.ExceptionServices;
using Logvu.Core.Filter;
using Logvu.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Logvu.Tests;

/// <summary>
/// The filter editor of the timeline is hosted in its tab (see the design doc's "Dialogs in a tab"): it is shown over the tab with the application's
/// top runnable unchanged, its validation error stacks over it, and Esc on the error returns the focus to the editor, which stays open until it is
/// applied or cancelled. Its answer reaches the callback one step after the editor has closed.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ScopedDialogTests
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("Test+02", TimeSpan.FromHours(2), "Test+02", "Test+02");

    // The most ticks a scenario runs, and the most a wait for a condition takes: each tick is 20 ms.
    private const int MaxTicks = 3000;
    private const int MaxWaitTicks = 400;

    [Fact]
    public void A_validation_error_stacks_over_the_filter_editor_in_its_tab_and_Esc_returns_to_the_editor_until_it_is_cancelled()
    {
        Scenario(Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            bool answered = false;
            FilterEdit? result = null;
            FilterDialog.Ask(rig.App, rig.Tab, null, Zone, edit =>
            {
                answered = true;
                result = edit;
            });
            FilterDialog dialog = Assert.IsType<FilterDialog>(rig.Scope.TopDialog);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);

            // A time to without a time of day is not a time, so Apply refuses it with a message that names the field.
            Control<TextField>(dialog, "_to").Text = "2026-11-18";
            dialog.Buttons[2].NewKeyDownEvent(Key.Enter);

            Dialog error = Assert.IsAssignableFrom<Dialog>(rig.Scope.TopDialog);
            Assert.NotSame(dialog, error);
            Assert.Equal("Filter", error.Title);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
            Assert.False(answered);

            // Esc closes the message, one step later, and the focus returns to the editor, which is still open.
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => ReferenceEquals(rig.Scope.TopDialog, dialog), "the message closed")) yield return tick;
            Assert.True(dialog.HasFocus);
            Assert.False(answered);

            // Esc on the editor cancels it: its callback receives no filter.
            rig.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the editor closed")) yield return tick;
            Assert.True(answered);
            Assert.Null(result);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    [Fact]
    public void Apply_with_valid_fields_closes_the_filter_editor_in_its_tab_and_answers_the_filter_one_step_later()
    {
        Scenario(Steps);

        IEnumerable<bool> Steps(Rig rig)
        {
            bool answered = false;
            FilterEdit? result = null;
            FilterDialog.Ask(rig.App, rig.Tab, null, Zone, edit =>
            {
                answered = true;
                result = edit;
            });
            FilterDialog dialog = Assert.IsType<FilterDialog>(rig.Scope.TopDialog);
            Control<TextField>(dialog, "_file").Text = "app";

            dialog.Buttons[2].NewKeyDownEvent(Key.Enter);

            // The answer is delivered when the editor has closed, one step later.
            Assert.True(rig.Scope.HasOpenDialog);
            foreach (bool tick in Until(() => !rig.Scope.HasOpenDialog, "the editor closed")) yield return tick;
            Assert.True(answered);
            Assert.NotNull(result?.Filter);
            Assert.Same(rig.Outer, rig.App.TopRunnableView);
        }
    }

    private static T Control<T>(FilterDialog dialog, string name) where T : class =>
        (T)typeof(FilterDialog).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(dialog)!;

    // The tab's view, marked as the scope of its dialogs, in the application's top window. The steps run on the application's loop.
    private static void Scenario(Func<Rig, IEnumerable<bool>> steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        var tab = new View { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        var outer = new Window { X = 0, Y = 0, Width = 80, Height = 24 };
        outer.Add(tab);
        DialogScope scope = DialogScope.Mark(tab);

        RunScenario(app, outer, () => steps(new Rig(app, outer, tab, scope)));
    }

    // Runs the steps on timer ticks: a step that yields waits one tick, so that the deferred teardown of a dialog runs. A step that fails, or
    // that does not finish in time, stops the loop, so a dialog left open cannot hang the run.
    private static void RunScenario(IApplication app, Window root, Func<IEnumerable<bool>> steps)
    {
        IEnumerator<bool> scenario = steps().GetEnumerator();
        Exception? error = null;
        int ticks = 0;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            try
            {
                if (++ticks > MaxTicks)
                {
                    throw new TimeoutException("The scenario did not finish.");
                }

                if (scenario.MoveNext())
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex;
            }

            if (app.TopRunnable is { } top)
            {
                app.RequestStop(top);
            }

            app.RequestStop(root);
            return false;
        });
        app.Run(root);

        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    // Waits, one tick at a time, until the condition is true.
    private static IEnumerable<bool> Until(Func<bool> condition, string what)
    {
        int waited = 0;
        while (!condition())
        {
            if (++waited > MaxWaitTicks)
            {
                throw new TimeoutException($"{what} did not come true.");
            }

            yield return true;
        }
    }

    // What a step needs: the application, the top window, the tab that is the scope's root, and the scope.
    private sealed record Rig(IApplication App, Window Outer, View Tab, DialogScope Scope);
}
