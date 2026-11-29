using Terminal.Gui.Views;

namespace Cfgedit.Tui;

/// <summary>
/// The filter line of a list dialog: a text field that reports each change of its text. The schema picker and the list dialog share it, so a
/// change of the typed text is seen the same way in both.
/// </summary>
internal sealed class FilterField : TextField
{
    /// <summary>Raised after the text changes, by typing, deleting or pasting.</summary>
    public event EventHandler? Changed;

    /// <inheritdoc/>
    protected override void OnTextChanged()
    {
        base.OnTextChanged();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
