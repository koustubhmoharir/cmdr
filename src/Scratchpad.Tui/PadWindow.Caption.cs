using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Scratchpad.Tui;

/// <summary>
/// The caption of a block, edited in a field on its top border. Enter and Tab write it, Esc keeps the old one, and losing the focus
/// writes it. The canvas scrolls as far as the field needs, and comes back when a key closes the field.
/// </summary>
internal sealed partial class PadWindow
{
    // The narrowest field, and the column of the border where the caption text starts.
    private const int MinCaptionWidth = 20;
    private const int CaptionColumn = 2;

    // The field over the top border of the captioned block, or null while no caption is edited.
    private CellField? _caption;
    private int _captionBlock;

    // The origin of the canvas before the field was opened; it comes back when a key closes the field.
    private PadPoint _captionOrigin;

    /// <summary>Whether a caption is edited: the keys and the mouse then belong to its field.</summary>
    internal bool EditingCaption => _caption is not null;

    /// <summary>Writes the caption that is edited, if one is. A save needs it in the pad.</summary>
    internal void CommitCaption() => CloseCaption(commit: true, refocus: _caption?.HasFocus == true);

    private void EditCaption()
    {
        if (_caption is not null || _editor.Cursor is not BlockBoundCursor bound)
        {
            return;
        }

        PadBlock block = _editor.Pad.Blocks.First(entry => entry.Id == bound.Block);
        var field = new CellField(block.Caption ?? string.Empty, MinCaptionWidth)
        {
            KeyHandler = key => key == Key.F2 || key == Key.CursorUp || key == Key.CursorDown,
        };
        field.ActionRequested += action => OnCaptionAction(field, action);
        field.HasFocusChanged += (_, e) =>
        {
            if (!e.NewValue)
            {
                CloseCaption(commit: true, refocus: false);
            }
        };

        _captionBlock = block.Id;
        _captionOrigin = _view.Origin;
        _caption = field;
        Add(field);
        PlaceCaption();
        field.SetFocus();
        field.SelectAll();
        ShowHints();
    }

    private void OnCaptionAction(CellField field, CellFieldAction action)
    {
        if (_caption != field)
        {
            return;
        }

        CloseCaption(commit: action != CellFieldAction.Cancel, refocus: true);
    }

    /// <summary>Scrolls the canvas as far as the field needs, and puts the field on the top border of its block.</summary>
    private void PlaceCaption()
    {
        if (_caption is not { } field || _editor.Layout.Block(_captionBlock)?.Rect is not { } rect)
        {
            return;
        }

        var at = new PadPoint(rect.X + CaptionColumn, rect.Y);
        _view.Reveal(at, Math.Max(MinCaptionWidth, TextWidth.Columns(field.Text) + 2));
        field.X = at.X - _view.Origin.X;
        field.Y = at.Y - _view.Origin.Y;
    }

    /// <summary>
    /// Closes the field. A changed caption is written to the pad, as one undo step. With <paramref name="refocus"/>
    /// the focus goes back to the canvas, and the canvas to where it was before the field.
    /// </summary>
    private void CloseCaption(bool commit, bool refocus)
    {
        if (_caption is not { } field)
        {
            return;
        }

        // Cleared first: removing the field takes the focus from it, which must not close it again.
        _caption = null;
        string text = field.Text;
        Remove(field);
        field.Dispose();

        PadPoint shown = _view.Origin;
        _view.Origin = _captionOrigin;
        _view.Follow();

        string current = _editor.Pad.Blocks.FirstOrDefault(entry => entry.Id == _captionBlock)?.Caption ?? string.Empty;
        if (commit && text != current)
        {
            _editor.SetCaption(text);
        }

        if (refocus)
        {
            _view.SetFocus();
        }
        else
        {
            // A click that closes the field is for what is under the pointer, so the canvas must not move under it.
            _view.Origin = shown;
        }

        ShowHints();
    }

    protected override void OnViewportChanged(DrawEventArgs e)
    {
        base.OnViewportChanged(e);
        PlaceCaption();
    }
}
