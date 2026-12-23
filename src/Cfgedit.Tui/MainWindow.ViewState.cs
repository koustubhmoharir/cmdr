using System.Text.Json;

namespace Cfgedit.Tui;

internal sealed partial class MainWindow
{
    private sealed record ViewState(int Version, string Mode, TreeView.SavedTree Tree, int TextCaret, int TextTop, int TableRow, int TableColumn, int TableTop, int TableLeft, int TextLeft = 0);

    internal string CaptureViewState() => JsonSerializer.Serialize(new ViewState(1,
        _controller.Mode == EditMode.Text ? "text" : InTable ? "table" : "tree",
        _tree.CaptureViewState(), _textView.CaretOffset, _textView.SavedViewport.Top, _tableView.CursorRow, _tableView.CursorColumn,
        _tableView.SavedScroll.Top, _tableView.SavedScroll.Left, _textView.SavedViewport.Left));

    internal void RestoreViewState(string state)
    {
        if (state is null || state.Length > 65536) return;
        try
        {
            ViewState? saved = JsonSerializer.Deserialize<ViewState>(state);
            if (saved is not { Version: 1, Tree: not null } || saved.Mode is not ("tree" or "table" or "text")) return;
            _tree.RestoreViewState(saved.Tree);
            if (saved.Mode == "text" && _controller.Mode == EditMode.Tree)
            {
                _controller.EnterText(Math.Max(0, saved.TextCaret));
                ShowText(saved.TextCaret, focus: false);
                _textView.RestoreViewport(saved.TextLeft, saved.TextTop);
                return;
            }
            else if (saved.Mode == "text" && _controller.Mode == EditMode.Text)
            {
                MoveTextCursor(saved.TextCaret);
                _textView.RestoreViewport(saved.TextLeft, saved.TextTop);
            }
            else if (saved.Mode == "table" && _controller.Mode == EditMode.Tree && _tree.CursorNode is { } node && TableFor(node) is { } table)
            {
                _table = table;
                _tableView.SetTable(table, saved.TableRow, saved.TableColumn);
                _tableView.RestoreScroll(saved.TableTop, saved.TableLeft);
                _tree.Visible = false;
                _tableView.Visible = true;
            }
            UpdateTitle();
            ShowHints();
        }
        catch (JsonException) { }
        catch (NotSupportedException) { }
    }
}
