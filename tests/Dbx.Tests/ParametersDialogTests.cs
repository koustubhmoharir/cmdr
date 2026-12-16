using Dbx.Core.Config;
using Dbx.Core.Execution;
using Dbx.Tui;
using Shared.Tui.TestSupport;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tests;

/// <summary>
/// The parameters dialog on a short screen: its rows scroll, and the focused field is in view. The window tests cover the values and the runs.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ParametersDialogTests : IDisposable
{
    // A screen too short for all the fields: eight fields need more rows than the dialog has on it.
    private const int Width = 40;
    private const int Height = 12;

    private readonly IApplication _app;
    private bool _disposed;

    public ParametersDialogTests()
    {
        _app = Application.Create();
        _app.Init("ansi");
        _app.Driver!.SetScreenSize(Width, Height);
    }

    [Fact]
    public void A_field_below_the_screen_scrolls_into_view_when_it_takes_the_focus_and_the_dialog_fits_the_screen()
    {
        var fields = Enumerable.Range(1, 8)
            .Select(index => new ParameterField("p" + index, new ParameterSpec("p" + index, ParameterType.Text, false, null, false)))
            .ToList();
        var dialog = new ParametersDialog(_app, fields, new Dictionary<string, ParameterEntry>(), _ => throw new InvalidOperationException("not run"));
        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ParametersDialog>(d =>
            {
                Assert.Equal(0, d.Top);
                d.FieldOf("p8")!.SetFocus();
            }),
            PlayerStep.On<ParametersDialog>(d =>
            {
                Assert.True(d.Top > 0);
                TerminalScreen screen = ScreenReader.Read(_app, Width, Height);
                Assert.Equal(Height, screen.Cells.Count);
                Assert.Contains(Enumerable.Range(0, Height).Select(screen.Text), row => row.Contains("p8", StringComparison.Ordinal));
                Assert.DoesNotContain(Enumerable.Range(0, Height).Select(screen.Text), row => row.StartsWith(" p1 ", StringComparison.Ordinal));
                Choose(d, "Cancel");
            }));

        Assert.Null(dialog.Result);
    }

    [Fact]
    public void Tab_moves_through_every_field_and_button_and_wraps()
    {
        var fields = new List<ParameterField>
        {
            new("a", new ParameterSpec("a", ParameterType.Text, false, null, false)),
            new("n", new ParameterSpec("n", ParameterType.Int, false, null, false)),
        };
        var dialog = new ParametersDialog(_app, fields, new Dictionary<string, ParameterEntry>(), _ => throw new InvalidOperationException("not run"));
        View[] stops = [dialog.FieldOf("a")!, dialog.FieldOf("n")!, .. dialog.Buttons];

        TabOrder.Run(_app, dialog, stops);
    }

    [Fact]
    public void Ok_with_a_bad_value_names_the_parameter_and_focuses_its_field()
    {
        var fields = new List<ParameterField>
        {
            new("a", new ParameterSpec("a", ParameterType.Text, false, null, false)),
            new("n", new ParameterSpec("n", ParameterType.Int, false, null, false)),
        };
        var dialog = new ParametersDialog(_app, fields, new Dictionary<string, ParameterEntry>(), _ => throw new InvalidOperationException("not run"));
        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ParametersDialog>(d =>
            {
                d.FieldOf("n")!.Text = "12x";
                Choose(d, "OK");
            }),
            PlayerStep.On<ParametersDialog>(d =>
            {
                Assert.Equal("Parameter 'n': '12x' is not a whole number", d.Message);
                Assert.True(d.FieldOf("n")!.HasFocus);
                Choose(d, "Cancel");
            }));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _app.Dispose();
    }

    private static void Choose<T>(Dialog<T> dialog, string label) =>
        dialog.Buttons.Single(button => button.Text.TrimStart('_') == label).InvokeCommand(Terminal.Gui.Input.Command.Accept);
}
