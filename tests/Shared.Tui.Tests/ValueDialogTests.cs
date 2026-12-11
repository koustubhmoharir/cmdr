using Terminal.Gui.App;
using Terminal.Gui.Editor.Highlighting;

namespace Shared.Tui.Tests;

/// <summary>
/// The value viewer's text box: it takes the highlighting it is given, and none when it is given none (the viewer's behaviour before the
/// highlighting was an option). The definition is the editor's own Markdown grammar, which the Markdown editor uses.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ValueDialogTests
{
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
