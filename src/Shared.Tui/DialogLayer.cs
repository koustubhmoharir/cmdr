using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// The full-size view that a hosted dialog sits in. It is the last subview of a scope's root, so it takes every click over the tab
/// (the content beneath never gets one) and every key the dialog did not handle. It is transparent, so the tab's content still draws
/// through around the dialog.
/// </summary>
internal sealed class DialogLayer : View
{
    private readonly Runnable _dialog;

    /// <summary>Creates the layer for a dialog. The dialog is positioned by its own settings, inside the layer.</summary>
    /// <param name="dialog">The dialog the layer hosts. Esc asks it to stop.</param>
    public DialogLayer(Runnable dialog)
    {
        _dialog = dialog;
        X = 0;
        Y = 0;
        Width = Dim.Fill();
        Height = Dim.Fill();

        // Transparent (not TransparentMouse): the content beneath still draws, but the layer takes the mouse.
        ViewportSettings |= ViewportSettingsFlags.Transparent;

        // Focusable, so focus can move onto the dialog's container and keys bubble up to this layer.
        CanFocus = true;
    }

    /// <inheritdoc/>
    protected override void OnDrawComplete(DrawContext? context)
    {
        // A transparent view keeps what is beneath from drawing only over the cells it drew in the same pass. When only the content
        // redraws, the dialog draws nothing, so its area is always reported here. Otherwise the content is drawn over the dialog.
        context?.AddDrawnRectangle(_dialog.Border.FrameToScreen());
    }

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        // Clicks over the tab outside the dialog go nowhere: the content beneath must not react to them.
        return true;
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        // Esc cancels the dialog. Handled here, before the application's own Esc (Quit), which would stop the top window.
        if (key == Key.Esc)
        {
            _dialog.RequestStop();

            return true;
        }

        // Tab and Shift+Tab move within the dialog (see TabRing). They are taken here, as the other keys are, because the tab's content
        // may bind Tab itself (cfgedit moves between the editable parts of its document), and it would get the key before the
        // application's navigation does.
        if (key == Key.Tab || key == Key.Tab.WithShift)
        {
            _dialog.AdvanceFocus(key == Key.Tab ? NavigationDirection.Forward : NavigationDirection.Backward, TabBehavior.TabStop);

            return true;
        }

        // The application's navigation, refresh and suspend bindings must still work from a dialog.
        if (key == Key.F6 || key == Key.F6.WithShift || key == Key.F5 || key == Key.Z.WithCtrl)
        {
            return false;
        }

        // Every other key stops here, so the tab's content and the window above never see it.
        return true;
    }
}
