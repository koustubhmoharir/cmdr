using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

internal sealed class TextInputDialog : Dialog<string?>, IScopedDialog
{
    private readonly TextField _field;
    private TextInputDialog(string title, string initial)
    {
        Title = title; Width = 50; Height = 5;
        _field = new TextField { X = 0, Y = 0, Width = Dim.Fill(), Text = initial };
        Add(_field);
        var ok = new Button { Text = "_OK" };
        ok.Accepting += (_, e) => { e.Handled = true; Accept(); };
        AddButton(ok);
        _field.SelectAll();
        TabRing.Attach(this);
    }

    /// <summary>
    /// Asks for a text in the scope of <paramref name="from"/> (see <see cref="DialogScope.Show{TDialog}"/>) and gives it to <paramref name="done"/>
    /// when the dialog closes, or null when it was cancelled.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that asks, such as the tab's content. May be <c>null</c> (application-modal).</param>
    /// <param name="title">The title.</param>
    /// <param name="initial">The text the field starts with, selected.</param>
    /// <param name="done">Receives the text, or null when cancelled.</param>
    internal static void Ask(IApplication app, View? from, string title, string initial, Action<string?> done)
    {
        ArgumentNullException.ThrowIfNull(done);
        var dialog = new TextInputDialog(title, initial);
        DialogScope.Show(app, from, dialog, closed => done(closed.Result));
    }

    private void Accept() { Result = _field.Text; RequestStop(); }

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc) { RequestStop(); return true; }
        if (key == Key.Enter) { Accept(); return true; }
        return base.OnKeyDown(key);
    }
}
