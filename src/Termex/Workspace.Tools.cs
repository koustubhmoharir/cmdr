using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Termex;

public sealed partial class Workspace
{
    // Opens a tab that owns no file. In the background it is only added, and the tab that is shown keeps the focus.
    private void OpenTool(ToolSession session, bool background = false)
    {
        var tab = new Tab(session, null, "");
        View view = session.View;
        view.Width = Dim.Fill();
        view.Height = Dim.Fill();
        view.Visible = false;
        DialogScope.Mark(view);
        _tabs.Add(tab);
        _area.Add(view);
        session.Changed += Refresh;
        if (background)
        {
            Refresh();
            return;
        }

        if (Select(tab)) return;
        session.Changed -= Refresh;
        _tabs.Remove(tab);
        _area.Remove(view);
        session.Dispose();
    }
}
