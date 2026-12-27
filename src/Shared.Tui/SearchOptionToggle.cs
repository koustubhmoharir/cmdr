using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// One option toggle of a search, such as <c>Aa</c>, <c>Word</c> or <c>.*</c>: its label, padded by a space on each side, drawn in the active
/// colour while it is on and in the normal colour while it is off. It never takes the focus and has no hover effect. A left press flips it.
/// The keys that flip it are the owner's (Alt+C, Alt+W and Alt+R in <see cref="SearchBar"/>).
/// </summary>
public sealed class SearchOptionToggle : View
{
    private readonly string _label;
    private bool _on;

    /// <param name="label">The padded label drawn in the toggle.</param>
    /// <param name="width">The width of the padded label, in columns.</param>
    public SearchOptionToggle(string label, int width)
    {
        _label = label;
        Width = width;
        Height = 1;
        CanFocus = false;
    }

    /// <summary>True while the option is on. A change redraws the toggle and raises <see cref="ValueChanged"/>.</summary>
    public bool On
    {
        get => _on;
        set
        {
            if (value == _on)
            {
                return;
            }

            _on = value;
            SetNeedsDraw();
            ValueChanged?.Invoke();
        }
    }

    /// <summary>Raised when <see cref="On"/> changes, by a click, by a key of the owner, or by code.</summary>
    public event Action? ValueChanged;

    /// <summary>Flips the option.</summary>
    public void Toggle() => On = !On;

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        Attribute normal = GetAttributeForRole(VisualRole.Normal);
        SetAttribute(On ? OnAttribute(normal) : normal);
        Move(0, 0);
        AddStr(_label);
        return true;
    }

    /// <summary>
    /// The look of an option that is on: black on bright cyan, keeping the style of <paramref name="normal"/> without Reverse. It is not a match, so
    /// it does not use <see cref="SearchColors.Active"/>, which is the active match's colour and may change.
    /// </summary>
    /// <param name="normal">The normal attribute of the toggle.</param>
    private static Attribute OnAttribute(Attribute normal) =>
        new(ColorName16.Black, ColorName16.BrightCyan, normal.Style & ~TextStyle.Reverse);

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonPressed))
        {
            return base.OnMouseEvent(mouse);
        }

        Toggle();
        return true;
    }
}
