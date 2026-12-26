using Cfgedit.Tui;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;

namespace Cfgedit.Tests;

public sealed partial class EditingWindowTests
{
    [Theory]
    [InlineData("a.json", "{\"name\": \"web\", \"port\": 8080}")]
    [InlineData("a.yaml", "name: \"web\"\nport: 8080\n")]
    [InlineData("a.toml", "name = \"web\"\nport = 8080\n")]
    public void Source_and_tree_use_the_same_colours_for_keys_strings_and_numbers(string name, string text)
    {
        Session session = Run(Open(name, text), 80, 24, null,
            (_, w) => Keys(w, Key.E.WithAlt),
            (_, w) => Keys(w, Key.E.WithAlt));

        TerminalScreen source = session.Screens[1];
        Assert.Equal(new Color(ColorName16.BrightBlue), source.At("name").Foreground);
        Assert.Equal(TreeColors.StringValue, source.At("web").Foreground);
        Assert.Equal(TreeColors.NumberValue, source.At("8080").Foreground);
        TerminalScreen tree = session.Screens[2];
        Assert.Equal(source.At("name").Foreground, tree.At("name").Foreground);
        Assert.Equal(source.At("web").Foreground, tree.At("web").Foreground);
        Assert.Equal(source.At("8080").Foreground, tree.At("8080").Foreground);
    }

    [Fact]
    public void Xml_source_uses_the_muted_tree_palette_after_switching_modes()
    {
        Session session = Run(Open("a.xml", "<server host=\"local\" />"), 80, 24, null,
            (_, w) => Keys(w, Key.E.WithAlt),
            (_, w) => Keys(w, Key.E.WithAlt));

        TerminalScreen source = session.Screens[1];
        Assert.Equal(TreeColors.ElementName, source.At("server").Foreground);
        Assert.Equal(TreeColors.AttributeName, source.At("host").Foreground);
        Assert.Equal(TreeColors.StringValue, source.At("local").Foreground);
        TerminalScreen tree = session.Screens[2];
        Assert.Equal(source.At("server").Foreground, tree.At("server").Foreground);
        Assert.Equal(source.At("host").Foreground, tree.At("host").Foreground);
        Assert.Equal(source.At("local").Foreground, tree.At("local").Foreground);
        foreach (string part in new[] { "<server", "=\"local", "\"local", "/>" })
        {
            Assert.Equal(tree.At(part).Foreground, source.At(part).Foreground);
            Assert.True(source.At(part).Style.HasFlag(TextStyle.Faint), part);
        }
    }

    [Theory]
    [InlineData("a.xml", "<ns:server xmlns:ns=\"urn:test\" ns:host=\"local\" />")]
    [InlineData("a.config", "<ns:server\n xmlns:ns='urn:test'\n ns:host='local' />")]
    public void Xml_namespaced_names_and_values_keep_their_colours_across_modes(string file, string text)
    {
        Session session = Run(Open(file, text), 100, 24, null,
            (_, w) => Keys(w, Key.E.WithAlt),
            (_, w) => Keys(w, Key.E.WithAlt));

        TerminalScreen source = session.Screens[1];
        TerminalScreen tree = session.Screens[2];
        foreach (string name in new[] { "ns:server", "xmlns:ns", "ns:host", "urn:test", "local" })
            Assert.True(tree.At(name).Foreground == source.At(name).Foreground, $"{name}: tree {tree.At(name).Foreground}, source {source.At(name).Foreground}");
    }

    [Fact]
    public void Palette_is_local_and_keeps_inherited_focus_and_shared_grammars()
    {
        var inherited = new Scheme();
        var focus = inherited.Focus;
        var scheme = ConfigHighlighting.SchemeFor("xml", inherited);
        Assert.Equal(focus, scheme.Focus);
        Assert.NotEqual(TreeColors.ElementName, inherited.CodeKeyword.Foreground);
        Assert.Equal(VisualRole.CodeKeyword, SyntaxHighlighting.ForLanguage("xml", "<a />")!.GetNamedColor("XmlTag")!.Role);
    }
}
