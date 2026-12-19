using System.Collections.ObjectModel;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

internal sealed class LanguageServersDialog : Dialog<(int Index, bool Restart)?>
{
    internal bool ManageTrustRequested { get; private set; }

    internal LanguageServersDialog(IApplication app, IReadOnlyList<string> rows)
    {
        Title = $"Language servers ({rows.Count})";
        Width = Dim.Func(_ => Math.Max(1, Math.Min(112, app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(Math.Max(6, rows.Count + 4), app.Screen.Height)));
        ListView? list = null;
        if (rows.Count > 0)
        {
            list = new ListView { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
            var serverList = list;
            int previousWidth = -1;
            void RefreshRows()
            {
                int? selected = serverList.SelectedItem;
                int width = Math.Max(1, serverList.Viewport.Width);
                if (previousWidth == width) return;
                previousWidth = width;
                serverList.Source = new ListWrapper<string>(new ObservableCollection<string>(rows.Select(row => FilePaths.CutMiddle(row, width))));
                serverList.SelectedItem = selected ?? 0;
            }
            serverList.ViewportChanged += (_, _) => RefreshRows();
            RefreshRows();
            Add(serverList);
        }
        else Add(new Label { X = 0, Y = 0, Width = Dim.Fill(), Height = 1, Text = "No language servers are running." });
        void Choose(bool restart)
        {
            if (list?.SelectedItem is not int index || index < 0 || index >= rows.Count) return;
            Result = (index, restart);
            RequestStop();
        }
        var stop = new Button { Text = "_Stop", Enabled = rows.Count > 0 };
        stop.Accepting += (_, e) => { e.Handled = true; Choose(false); };
        var restart = new Button { Text = "_Restart", Enabled = rows.Count > 0 };
        restart.Accepting += (_, e) => { e.Handled = true; Choose(true); };
        var close = new Button { Text = "_Close" };
        close.Accepting += (_, e) => { e.Handled = true; RequestStop(); };
        var trust = new Button { Text = "_Manage trusted folders" };
        trust.Accepting += (_, e) => { e.Handled = true; ManageTrustRequested = true; RequestStop(); };
        AddButton(stop);
        AddButton(restart);
        AddButton(trust);
        AddButton(close);
        DefaultButtonIndex = 3;
        Initialized += (_, _) => (list ?? (View)close).SetFocus();
        TabRing.Attach(this);
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc) { RequestStop(); return true; }
        return base.OnKeyDown(key);
    }
}
