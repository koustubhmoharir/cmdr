using System.Xml;
using Terminal.Gui.Editor.Highlighting;
using Terminal.Gui.Editor.Highlighting.Xshd;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cfgedit.Tui;

/// <summary>Source-mode token roles that correspond to the structured editor's styles.</summary>
internal static class ConfigHighlighting
{
    private static readonly Lazy<IHighlightingDefinition> XmlGrammar = new(CreateXmlGrammar);

    /// <summary>Uses a private XML grammar while keeping the shared highlighting size limits.</summary>
    internal static IHighlightingDefinition? ForSource(string format, string text)
    {
        IHighlightingDefinition? definition = Shared.Tui.SyntaxHighlighting.ForLanguage(format, text);
        return definition is not null && format.Equals("xml", StringComparison.OrdinalIgnoreCase) ? XmlGrammar.Value : definition;
    }

    // The built-in XML definition treats punctuation as part of tags and values,
    // and splits attribute names at namespace prefixes.
    private static IHighlightingDefinition CreateXmlGrammar()
    {
        using Stream stream = typeof(ConfigHighlighting).Assembly.GetManifestResourceStream("Cfgedit.Tui.Xml.xshd")
            ?? throw new InvalidOperationException("Missing cfgedit XML grammar.");
        using XmlReader reader = XmlReader.Create(stream);
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }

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
                CodePunctuation = faint,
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
