using System.Collections.ObjectModel;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

internal sealed class TrustedFoldersDialog : Dialog
{
    internal bool AddRequested { get; private set; }
    internal int? RemovedIndex { get; private set; }

    internal TrustedFoldersDialog(IApplication app, IReadOnlyList<string> folders)
    {
        Title = "Trusted folders (Logvu and Termex)";
        Width = Dim.Func(_ => Math.Max(1, Math.Min(112, app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(Math.Max(6, folders.Count + 4), app.Screen.Height)));
        var list = new ListView { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
        int previousWidth = -1;
        void RefreshRows()
        {
            int width = Math.Max(1, list.Viewport.Width);
            if (width == previousWidth) return;
            previousWidth = width;
            int selected = list.SelectedItem ?? 0;
            list.Source = new ListWrapper<string>(new ObservableCollection<string>(folders.Select(path => FilePaths.CutMiddle(path, width))));
            list.SelectedItem = selected;
        }
        list.ViewportChanged += (_, _) => RefreshRows();
        if (folders.Count > 0)
        {
            RefreshRows();
            Add(list);
        }
        else
        {
            list.Dispose();
            Add(new Label { Text = "No folders are trusted.", Width = Dim.Fill(), Height = 1 });
        }
        var add = new Button { Text = "_Add directory" };
        add.Accepting += (_, e) => { e.Handled = true; AddRequested = true; RequestStop(); };
        var remove = new Button { Text = "_Remove", Enabled = folders.Count > 0 };
        remove.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (list.SelectedItem is not int i || i < 0 || i >= folders.Count) return;
            RemovedIndex = i;
            RequestStop();
        };
        var close = new Button { Text = "_Close" };
        close.Accepting += (_, e) => { e.Handled = true; RequestStop(); };
        AddButton(add);
        AddButton(remove);
        AddButton(close);
        DefaultButtonIndex = 2;
        Initialized += (_, _) => (folders.Count > 0 ? (View)list : close).SetFocus();
        TabRing.Attach(this);
    }
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc) { RequestStop(); return true; }
        return base.OnKeyDown(key);
    }
}
