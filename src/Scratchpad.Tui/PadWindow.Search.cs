using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Scratchpad.Tui;

/// <summary>
/// The search of the canvas: Ctrl+F opens the bar above it, F3 and Shift+F3 go to the next and previous match, and Esc closes the bar.
/// The search itself is mdedit's <see cref="DocumentSearch"/>, over the texts of the pad (see <see cref="PadSearchTarget"/>).
/// </summary>
internal sealed partial class PadWindow
{
    /// <summary>Ctrl+F: the search bar, with the focus in its field.</summary>
    internal static readonly Key FindKey = Key.F.WithCtrl;

    /// <summary>F3 goes to the next match, and Shift+F3 to the previous one.</summary>
    internal static readonly Key FindNextKey = Key.F3;
    internal static readonly Key FindPreviousKey = Key.F3.WithShift;

    /// <summary>The search of the canvas, as the window shows it.</summary>
    internal DocumentSearch Search => _search;

    /// <summary>Opens the search bar with the focus in its field. An open caption is written first, as the bar is over the canvas.</summary>
    internal void OpenSearch()
    {
        CommitCaption();
        _search.Open(focusBar: true);
    }

    /// <summary>
    /// The keys of the search on the canvas: Ctrl+F opens the bar, F3 and Shift+F3 move to a match, and Esc closes an open bar. Esc with the
    /// bar closed is the editor's, as before. Returns false for a key it does not bind.
    /// </summary>
    private bool HandleSearchKey(Key key)
    {
        if (key == FindKey)
        {
            OpenSearch();
        }
        else if (key == FindNextKey || key == FindPreviousKey)
        {
            _search.Find(next: key == FindNextKey);
        }
        else if (key == ReplaceKey)
        {
            Replace();
        }
        else if (key == Key.Esc && _search.IsOpen)
        {
            _search.Close();
        }
        else
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Ctrl+F and Ctrl+P from the bar's field, which the bar passes on: Ctrl+F goes to the field, and the palette is that of the canvas.
    /// </summary>
    protected override bool OnKeyDown(Key key)
    {
        if (key == FindKey)
        {
            OpenSearch();
            return true;
        }

        if (key == ReplaceKey)
        {
            Replace();
            return true;
        }

        if (key == CommandPalette.OpenKey && _search.Bar.HasFieldFocus)
        {
            CommandPalette.Show(Ui, _search.Bar, () => _view.SetFocus(), Commands);
            return true;
        }

        return base.OnKeyDown(key);
    }

    /// <inheritdoc/>
    void ISearchHost.ShowSearchBar(bool open)
    {
        // The canvas starts one row lower and is one row shorter while the bar is open, as mdedit's document is.
        _view.Y = open ? 1 : 0;
        _view.Height = Dim.Fill(2);
        _search.Bar.Visible = open;
        SetNeedsLayout();
    }

    /// <inheritdoc/>
    void ISearchHost.FocusDocument() => _view.SetFocus();

    /// <inheritdoc/>
    void ISearchHost.ShowMessage(string text, bool error) => ShowMessage(text, error);
}
