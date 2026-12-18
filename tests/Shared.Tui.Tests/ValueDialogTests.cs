using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor.Highlighting;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

/// <summary>
/// The value viewer's text box: it takes the highlighting it is given, and none when it is given none (the viewer's behaviour before the
/// highlighting was an option). The definition is the editor's own Markdown grammar, which the Markdown editor uses. Shown in a tab, its
/// title is drawn with the normal attribute, as it is when it runs application-modally.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ValueDialogTests
{
    [Fact]
    public void A_viewer_hosted_in_a_tab_draws_its_title_with_the_normal_attribute()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        var content = new View { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        var window = new Window { X = 0, Y = 0, Width = 80, Height = 24, BorderStyle = LineStyle.None };
        window.Add(content);
        DialogScope.Mark(content);
        View? viewer = null;

        List<TerminalScreen> screens = TerminalHarness.RunWindow(app, window, 80, 24,
            () => DialogScope.Show(app, content, new ValueDialog(app, "Hosted viewer", "text", _ => { }), _ => { }),
            () => viewer = DialogScope.Of(content)!.TopDialog);

        Assert.NotNull(viewer);
        Assert.Equal(viewer.GetScheme().Normal, screens[^1].At("Hosted viewer"));
    }

    [Fact]
    public void The_text_area_has_the_highlighting_it_is_given()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        IHighlightingDefinition? definition = HighlightingManager.Instance.GetDefinitionByExtension(".md");
        Assert.NotNull(definition);

        using var dialog = new ValueDialog(app, "Value", "# Title", _ => { }, definition);

        Assert.Same(definition, dialog.SubViews.OfType<TextArea>().Single().HighlightingDefinition);
    }

    [Fact]
    public void The_text_area_has_no_highlighting_when_none_is_given()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);

        using var dialog = new ValueDialog(app, "Value", "# Title", _ => { });

        Assert.Null(dialog.SubViews.OfType<TextArea>().Single().HighlightingDefinition);
    }
}
