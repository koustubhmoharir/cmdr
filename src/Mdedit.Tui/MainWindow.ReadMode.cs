using Mdedit.Core.Render;
using Terminal.Gui.Input;

namespace Mdedit.Tui;

/// <summary>
/// The keys and clicks of read mode (see <b>Read mode</b> in <see cref="MainWindow"/>): a bare key of <see cref="ReadKeys"/> runs the command it
/// stands for, and a plain click on a link follows it.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>
    /// Runs the command of a read-mode key. A key that has a mapped key is sent again through the window's keys (<see cref="NewKeyDownEvent"/>), so the
    /// view moves the caret or scrolls, and the window runs its command, exactly as the modifier key does. A key that is not a read-mode key returns
    /// false, and the window then refuses a typed character. A read-mode key with no target where the caret is (Enter off a link, the table keys
    /// outside a table) does nothing and says nothing: it is not a typed character, so it is not refused.
    /// </summary>
    /// <param name="key">The key.</param>
    private bool HandleReadKey(Key key)
    {
        if (ReadKeys.Find(_readKeys, key) is not { } entry)
        {
            return false;
        }

        switch (entry.Action)
        {
            case ReadAction.Key when entry.Mapped is { } mapped:
                NewKeyDownEvent(mapped);
                break;
            case ReadAction.EditableView:
                ShowEditableView();
                break;
            case ReadAction.ScrollTableLeft:
                _view.ScrollTableAtCaret(-RenderedView.ScrollColumns);
                break;
            case ReadAction.ScrollTableRight:
                _view.ScrollTableAtCaret(RenderedView.ScrollColumns);
                break;
            case ReadAction.FollowLink when _view.CaretLink is { } link:
                FollowLink(link);
                break;
        }

        return true;
    }

    /// <summary>
    /// A plain click on a link (see <see cref="RenderedView.LinkClicked"/>): in read mode the link is followed, as a Ctrl+click follows it in view
    /// mode. In view mode the click only places the cursor, so nothing happens.
    /// </summary>
    /// <param name="link">The link that was clicked.</param>
    private void FollowClickedLink(LinkInfo link)
    {
        if (_reading)
        {
            FollowLink(link);
        }
    }
}
