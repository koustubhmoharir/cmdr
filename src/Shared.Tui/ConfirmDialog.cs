using System.Text;
using Terminal.Gui.App;
using Terminal.Gui.Configuration;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The message box of <see cref="Confirm"/> as a dialog that can be hosted in a <see cref="DialogScope"/> or run application-modally. It has the
/// settings of Terminal.Gui's message box (<c>MessageBox.Query</c>, or <c>MessageBox.ErrorQuery</c> when <paramref name="error"/> is set): the same
/// title, message, alignment, border, scheme, buttons in reverse order with the first choice focused, and the same accepting handler.
/// </summary>
/// <remarks>
/// <para>
/// Use <see cref="Confirm"/>'s callback overloads (<c>Ask</c>, <c>Choose</c>, <c>Error</c> with a <c>from</c> view) from a tab's
/// content or a scoped dialog, so the question stays in its tab. The synchronous methods run this dialog application-modally. The callback
/// overloads fall back to the same application-modal run when no scope is usable.
/// </para>
/// <para>
/// The message is always drawn with the normal attribute, and so is the title (see <see cref="DialogScope"/>): a hosted dialog is not running,
/// so Terminal.Gui would draw both with the focus attribute, which is the colour of the focused button.
/// </para>
/// </remarks>
internal sealed class ConfirmDialog : Dialog, IScopedDialog
{
    private readonly int _count;

    // Set while the message is drawn. The buttons are drawn through this dialog too, so their focus stays the focus attribute.
    private bool _drawingText;

    /// <summary>Creates the dialog. It is shown with <see cref="DialogScope.Show{TDialog}"/>, not run here.</summary>
    /// <param name="app">The application the dialog belongs to.</param>
    /// <param name="title">The title.</param>
    /// <param name="message">The message, word-wrapped and centred.</param>
    /// <param name="choices">The button labels in choice order. The first is the default and is focused.</param>
    /// <param name="error">True for the error scheme (<c>MessageBox.ErrorQuery</c>), false for the dialog scheme.</param>
    public ConfirmDialog(IApplication app, string title, string message, string[] choices, bool error)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(choices);
        _count = choices.Length;

        // Same settings as MessageBox.QueryFull, in the same order.
        App = app;
        Title = title;
        ButtonAlignment = MessageBox.DefaultButtonAlignment;
        BorderStyle = MessageBox.DefaultBorderStyle;
        SchemeName = SchemeManager.SchemesToSchemeName(error ? Schemes.Error : Schemes.Dialog);
        HotKeySpecifier = new Rune('\xFFFF');
        Text = message;
        TextAlignment = Alignment.Center;
        VerticalTextAlignment = Alignment.Center;
        TextFormatter.WordWrap = true;
        TextFormatter.MultiLine = false;

        // Reversed, so the first choice is the last button: AddButton makes the last button the default, and it is focused.
        Buttons = choices.Reverse().Select(text => new Button { Text = text }).ToArray();
        Buttons.FirstOrDefault(b => b.IsDefault)?.SetFocus();

        Accepting += (sender, args) =>
        {
            if (args.Handled || sender is not Dialog d)
            {
                return;
            }

            args.Handled = true;
            d.RequestStop();
        };
        TabRing.Attach(this);
    }

    /// <summary>
    /// The index into the choices of the button pressed, or <c>null</c> when the dialog was cancelled with Esc. Valid after the dialog
    /// has closed.
    /// </summary>
    public int? Choice => Confirm.ChoiceIndex(Result, _count);

    /// <inheritdoc/>
    protected override bool OnDrawingText()
    {
        _drawingText = true;

        return false;
    }

    /// <inheritdoc/>
    protected override void OnDrewText() => _drawingText = false;

    /// <inheritdoc/>
    protected override bool OnGettingAttributeForRole(in VisualRole role, ref Attribute currentAttribute)
    {
        if (!_drawingText || role is not VisualRole.Focus || Border.Thickness == Thickness.Empty)
        {
            return false;
        }

        currentAttribute = GetScheme().Normal;

        return true;
    }

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }
}
