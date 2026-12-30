using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Files;

/// <summary>The field of a path row. It is drawn as plain text on the background around it, not as an input box.</summary>
public sealed class PathField : TextField
{
    /// <summary>Whether the field is drawn on the background of its view, as in a dialog, instead of the terminal's default one.</summary>
    public bool OnViewBackground { get; init; }

    // TextField paints both the path and its trailing spaces with Editable. Keep the selection's own background.
    /// <inheritdoc/>
    protected override bool OnGettingAttributeForRole(in VisualRole role, ref Attribute currentAttribute)
    {
        if (role == VisualRole.Editable)
        {
            currentAttribute = currentAttribute with { Background = OnViewBackground ? GetAttributeForRole(VisualRole.Normal).Background : Color.None };
        }

        return base.OnGettingAttributeForRole(role, ref currentAttribute);
    }
}
