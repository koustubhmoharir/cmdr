using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cfgedit.Tui;

/// <summary>Source-mode token roles that correspond to the structured editor's styles.</summary>
internal static class ConfigHighlighting
{
    public static Scheme SchemeFor(string format, Scheme inherited)
    {
        // A private copy keeps these roles local to cfgedit and preserves the inherited normal, focus and selection attributes.
        Attribute normal = inherited.Normal;
        Attribute faint = new(normal.Foreground, Color.None, TextStyle.Faint);
        Attribute stringValue = new(TreeColors.StringValue, Color.None);
        if (format.Equals("xml", StringComparison.OrdinalIgnoreCase))
        {
            return new Scheme(inherited)
            {
                CodeKeyword = new Attribute(TreeColors.ElementName, Color.None),
                CodeAttribute = new Attribute(TreeColors.AttributeName, Color.None),
                CodeString = stringValue,
                CodeComment = faint,
            };
        }

        return new Scheme(inherited)
        {
            CodeIdentifier = new Attribute(ColorName16.BrightBlue, Color.None),
            CodeString = stringValue,
            CodeNumber = new Attribute(TreeColors.NumberValue, Color.None),
            CodeConstant = new Attribute(ColorName16.Yellow, Color.None),
            CodeComment = faint,
            CodePunctuation = faint,
        };
    }
}
