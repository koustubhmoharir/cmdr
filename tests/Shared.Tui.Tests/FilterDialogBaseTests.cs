using System.Diagnostics;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests;

/// <summary>
/// The frame shared by the filter dialogs, through a minimal derived dialog: the filter field gets the keys first, Esc cancels with no result,
/// Finish ends the dialog with its result, and the dialog is no wider than the screen. The steps run on the loop while the dialog runs; a dialog the
/// steps leave open is closed after a while, so a failing test does not hang.
/// </summary>
[Collection("Terminal GUI")]
public sealed class FilterDialogBaseTests
{
    [Fact]
    public void Esc_cancels_the_dialog_with_no_result()
    {
        Probe probe = Run(20, 5, (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Esc));

        Assert.Null(probe.Result);
    }

    [Fact]
    public void The_filter_field_passes_its_keys_to_the_derived_dialog_and_Finish_ends_it_with_the_result()
    {
        Probe probe = Run(20, 5, (app, _) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        });

        Assert.Equal([Key.CursorDown, Key.Enter], probe.Keys);
        Assert.Equal("chosen", probe.Result);
    }

    [Fact]
    public void The_dialog_is_no_wider_than_the_screen_even_when_the_limit_is_wider()
    {
        int width = 0;
        Run(30, 5, (app, probe) =>
        {
            app.LayoutAndDraw();
            width = probe.Frame.Width;
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        }, maxWidth: 60);

        Assert.Equal(30, width);
    }

    [Fact]
    public void Esc_in_the_filter_goes_to_the_derived_dialog_when_the_dialog_keeps_Esc()
    {
        Probe probe = Run(20, 5, (app, _) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        }, escGoesToFilter: true);

        // Esc is handed to the derived dialog and taken there, so the dialog is still open for Enter to choose.
        Assert.Equal([Key.Esc, Key.Enter], probe.Keys);
        Assert.Equal("chosen", probe.Result);
    }

    // Runs the probe over a screen of the given width, with the steps running once it is open. Returns the probe after it closed.
    private static Probe Run(int screenWidth, int screenHeight, Action<IApplication, Probe> whileOpen, int maxWidth = 60, bool escGoesToFilter = false)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(screenWidth, screenHeight);
        var probe = new Probe(app, maxWidth) { EscGoesToFilter = escGoesToFilter };
        probe.FocusFilter();

        bool opened = false;
        bool stoppedByTimeout = false;
        Exception? failure = null;
        var waited = Stopwatch.StartNew();
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (opened)
            {
                if (!stoppedByTimeout && waited.Elapsed > TimeSpan.FromSeconds(5) && app.TopRunnableView == probe)
                {
                    stoppedByTimeout = true;
                    app.RequestStop(probe);
                }

                return !stoppedByTimeout;
            }

            if (app.TopRunnableView != probe)
            {
                return true;
            }

            opened = true;
            waited.Restart();
            try
            {
                whileOpen(app, probe);
            }
            catch (Exception ex)
            {
                failure = ex;
                app.RequestStop(probe);
            }

            return true;
        });

        app.Run(probe);
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        Assert.True(opened, "the dialog did not open");
        Assert.False(stoppedByTimeout, "the steps did not close the dialog");
        return probe;
    }

    // A dialog over the base whose keys are recorded, and whose Enter finishes it with a result.
    private sealed class Probe(IApplication app, int maxWidth) : FilterDialogBase<string?>(app, "Probe", maxWidth)
    {
        public List<Key> Keys { get; } = [];

        // Whether Esc in the filter goes to the derived dialog, which takes it, instead of cancelling.
        public bool EscGoesToFilter { get; init; }

        // The derived dialog focuses the filter once its content is added, as the base requires.
        public void FocusFilter() => Filter.SetFocus();

        protected override int DesiredHeight(int available) => 5;

        protected override bool CancelOnFilterEsc => !EscGoesToFilter;

        protected override bool OnFilterKey(Key key)
        {
            Keys.Add(key);
            if (key == Key.Esc)
            {
                return true;
            }

            if (key != Key.Enter)
            {
                return false;
            }

            Finish("chosen");
            return true;
        }
    }
}
