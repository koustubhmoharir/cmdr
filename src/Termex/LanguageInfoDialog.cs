using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>Language server information and actions. Full paths and arguments wrap in the available space.</summary>
internal sealed class LanguageInfoDialog : Dialog, IScopedDialog
{
    internal LanguageInfoDialog(IApplication app, string title, IReadOnlyList<DialogField> fields, string[] choices)
    {
        App = app;
        Title = title;
        Width = Dim.Func(_ => Math.Clamp(app.Screen.Width, 1, 100));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(app.Screen.Height, Math.Clamp(fields.Count + 8, 11, 22))));
        var list = new ListView { Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = false };
        int lastWidth = -1, count = 0;
        void Reflow()
        {
            int width = list.Viewport.Width;
            if (width <= 0) return;
            if (lastWidth != width)
            {
                lastWidth = width;
                var rows = DialogField.Wrap(fields, width);
                count = rows.Count;
                list.Source = DialogField.List(rows);
                list.SelectedItem = null;
            }
            list.CanFocus = count > list.Viewport.Height;
        }
        list.ViewportChanged += (_, _) => Reflow();
        Add(list);
        DefaultButtonIndex = 0;
        Buttons = choices.Select(choice => new Button { Text = choice }).ToArray();
        Buttons[0].SetFocus();
        Accepting += (_, e) =>
        {
            if (e.Handled) return;
            e.Handled = true;
            RequestStop();
        };
        TabRing.Attach(this);
    }

    public override void RequestStop()
    {
        if (!DialogScope.Stop(this)) base.RequestStop();
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key != Key.Esc) return base.OnKeyDown(key);
        RequestStop();
        return true;
    }
}
