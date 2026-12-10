using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// A focusable one-row box that shows one of a list of labels, with a ▾ in its last column, and a drop-down of all the labels attached to it
/// (see <see cref="ChoicePicker.ForList"/>). Down or a click on the box opens the drop-down with the current label highlighted; Enter, Tab or a
/// click on a row picks one, and Esc closes the drop-down. Left, Right and Space do not change the label. The box takes the focus with Tab like
/// a field, and it is not a text field, so that a click reaches the drop-down. Picking a label sets <see cref="Index"/> and raises
/// <see cref="Changed"/>. UI thread only.
/// </summary>
public sealed class ChoiceBox : View
{
    private readonly IReadOnlyList<string> _labels;
    private int _index;

    /// <summary>
    /// Makes a box that shows the label at <paramref name="index"/>. The box has one row and takes the focus; it is not drawn until it is added
    /// to a view, and its drop-down is made by <see cref="Attach"/>.
    /// </summary>
    /// <param name="labels">The labels to pick from, in the order they are offered. Must not be empty.</param>
    /// <param name="index">The index of the label shown first, in <paramref name="labels"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="labels"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="labels"/> is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not an index of <paramref name="labels"/>.</exception>
    public ChoiceBox(IReadOnlyList<string> labels, int index)
    {
        ArgumentNullException.ThrowIfNull(labels);
        if (labels.Count == 0)
        {
            throw new ArgumentException("At least one label is needed.", nameof(labels));
        }

        if (index < 0 || index >= labels.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "The index is not one of the labels.");
        }

        _labels = labels.ToList();
        _index = index;
        Height = 1;
        CanFocus = true;
        TabStop = TabBehavior.TabStop;
    }

    /// <summary>The index of the label shown, in the labels the box was made with.</summary>
    public int Index => _index;

    /// <summary>The label shown.</summary>
    public string Label => _labels[_index];

    /// <summary>Raised after a pick or a call of <see cref="Choose"/>, even when the label picked is the one already shown.</summary>
    public event Action? Changed;

    /// <summary>The drop-down of the labels, or null until <see cref="Attach"/> is called.</summary>
    public ChoicePicker? Picker { get; private set; }

    /// <summary>
    /// Makes the drop-down of the labels in <paramref name="host"/>, drawn over the host's other subviews, and connects a pick to this box. Call
    /// it after the host's other subviews are added, so that the drop-down is drawn over them. It can be called once.
    /// </summary>
    /// <param name="host">The view the drop-down is added to. Its viewport is the room the drop-down has.</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">The box is already attached.</exception>
    public void Attach(View host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (Picker is not null)
        {
            throw new InvalidOperationException("The choice box is already attached to a view.");
        }

        Picker = ChoicePicker.ForList(host, this, _labels, () => _index);
        Picker.Accepted += Choose;
    }

    /// <summary>
    /// Shows the label at <paramref name="index"/> and raises <see cref="Changed"/>, even when it is the label already shown. Used by a pick, and
    /// by a caller that sets the label itself.
    /// </summary>
    /// <param name="index">The index of the label, in the labels the box was made with.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not an index of the labels.</exception>
    public void Choose(int index)
    {
        if (index < 0 || index >= _labels.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "The index is not one of the labels.");
        }

        _index = index;
        SetNeedsDraw();
        Changed?.Invoke();
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        SetAttribute(GetAttributeForRole(HasFocus ? VisualRole.Focus : VisualRole.Normal));
        Move(0, 0);

        // The ▾ takes the last column; the label is cut to the columns before it, without splitting a character.
        int room = Math.Max(0, Viewport.Width - 1);
        string label = TextWidth.Truncate(Label, room);
        AddStr(label + new string(' ', room - TextWidth.Columns(label)));
        if (Viewport.Width > 0)
        {
            AddStr("▾");
        }

        return true;
    }
}
