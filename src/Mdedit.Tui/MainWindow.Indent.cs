using Mdedit.Core.Editing;
using Terminal.Gui.Input;

namespace Mdedit.Tui;

internal sealed partial class MainWindow
{
    private bool TryIndentInView(Key key)
    {
        if (key != Key.Tab && key != Key.Tab.WithShift && key != Key.Backspace) return false;
        if (_view.SelectionRange is not null || _view.Pending is not null || HasEmptyPosition || _view.CaretLink is not null) return false;
        ViewEditResult? result = ViewEdit.Indent(_view.Document, _view.CursorOffset, key != Key.Tab, key == Key.Backspace);
        if (result is null) return false;
        if (RefusedOnFoldedHead()) return true;
        EndRun();
        ApplyViewEdit(result, RunKind.Structure, shared: null, typedSpace: false);
        EndRun();
        return true;
    }
}
