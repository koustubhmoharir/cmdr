namespace Termex;

/// <summary>The find row: every change of its text searches the folder below the list.</summary>
internal sealed partial class BrowserView
{
    // Ctrl+F shows the find row, or takes the focus back to it when it is shown.
    private void ShowFind()
    {
        _findRow.Visible = true;
        UpdateListHeight();
        _find.SetFocus();
    }

    // Closes the find row: its text is cleared, which ends the search. The focus goes to the list when it was in the row, or when asked.
    private void CloseFindRow(bool focusList)
    {
        bool hadFocus = _find.HasFocus;
        _findRow.Visible = false;
        UpdateListHeight();
        if (_find.Text.Length > 0) _find.Text = string.Empty;
        _list.Search(string.Empty);
        if (focusList || hadFocus) _list.SetFocus();
    }
}
