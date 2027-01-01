using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor.Highlighting;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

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
    public void A_button_leaves_the_viewer_open_and_can_replace_what_is_shown_and_copied()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        string copied = "";
        int pressed = 0;
        using var dialog = new ValueDialog(app, "Value", "before", text => copied = text);
        dialog.AddAction("Show more", enabled: true, () => pressed++);
        Button button = dialog.SubViews.OfType<Button>().Single();

        button.InvokeCommand(Terminal.Gui.Input.Command.Accept);
        Assert.Equal(1, pressed);
        Assert.Throws<InvalidOperationException>(() => dialog.AddAction("Another", enabled: true, () => { }));

        dialog.Replace("after");
        dialog.RemoveAction();
        dialog.RemoveAction();
        dialog.NewKeyDownEvent(Terminal.Gui.Input.Key.C.WithCtrl);
        Assert.Equal("after", copied);
        Assert.Equal("after", dialog.SubViews.OfType<TextArea>().Single().Text);
        Assert.Empty(dialog.SubViews.OfType<Button>());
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

    [Fact]
    public void A_short_text_gives_a_dialog_as_large_as_its_text_and_draws_every_line()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        string longest = new string('x', 25) + " " + new string('y', 24);

        List<TerminalScreen> screens = RunHosted(app, () => new ValueDialog(app, "Short", $"first line\n{longest}", _ => { }), out ValueDialog? viewer);

        Assert.NotNull(viewer);
        // The longest line is 50 columns, with a border and a spare column; the lines are two, then a blank row, the hints and the borders.
        Assert.Equal(53, viewer.Frame.Width);
        Assert.Equal(6, viewer.Frame.Height);
        Assert.Contains(longest, screens[^1].Text(screens[^1].RowOf(longest)), StringComparison.Ordinal);
        Assert.Contains("first line", screens[^1].Text(screens[^1].RowOf("first line")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_text_of_the_width_of_the_screen_is_limited_to_the_screen_and_scrolls()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        string huge = string.Join("\n", Enumerable.Repeat(new string('z', 200), 500));

        RunHosted(app, () => new ValueDialog(app, "Huge", huge, _ => { }), out ValueDialog? viewer);

        Assert.NotNull(viewer);
        Assert.Equal(76, viewer.Frame.Width);
        Assert.Equal(22, viewer.Frame.Height);
    }

    [Fact]
    public void Replace_with_a_longer_text_grows_the_dialog_and_does_not_shrink_it()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        string longer = new string('w', 60);

        List<TerminalScreen> screens = RunHosted(app, () => new ValueDialog(app, "Grow", "short", _ => { }), out ValueDialog? viewer,
            dialog => dialog.Replace(longer));
        int grown = viewer!.Frame.Width;

        Assert.Equal(63, grown);
        Assert.Contains(longer, screens[^1].Text(screens[^1].RowOf(longer)), StringComparison.Ordinal);
        viewer.Replace("short");
        app.LayoutAndDraw();
        Assert.Equal(grown, viewer.Frame.Width);
    }

    [Fact]
    public void Spans_are_drawn_in_their_tone_with_the_background_kept()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        var text = new StyledTextBuilder().Add("Hello ").Add("World", TextTone.Warning).Add(" ").Add("Bold", TextTone.Label).Build();

        List<TerminalScreen> screens = RunHosted(app, () => new ValueDialog(app, "Tones", text, _ => { }), out _);

        Attribute plain = screens[^1].At("Hello");
        Attribute warning = screens[^1].At("World");
        Attribute label = screens[^1].At("Bold");
        Color background = warning.Background.A != 0 ? warning.Background : app.Driver!.DefaultAttribute?.Background ?? warning.Background;
        Assert.Equal(TextTone.Warning.On(background), warning.Foreground);
        Assert.NotEqual(plain.Foreground, warning.Foreground);
        Assert.Equal(plain.Background, warning.Background);
        Assert.True(label.Style.HasFlag(TextStyle.Bold));
        Assert.False(plain.Style.HasFlag(TextStyle.Bold));
    }

    [Fact]
    public void Copy_gives_the_plain_text_of_a_styled_text()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        string copied = "";
        var text = new StyledTextBuilder().Add("name ").Add("42 MB", TextTone.Size(42L * 1024 * 1024)).Build();
        using var dialog = new ValueDialog(app, "Value", text, value => copied = value);

        dialog.NewKeyDownEvent(Terminal.Gui.Input.Key.C.WithCtrl);

        Assert.Equal("name 42 MB", copied);
    }

    // Shows a viewer made by create in a tab of an 80 by 24 window, and returns the screens after the show and after each step. The viewer is
    // returned for its size; step, when given, runs after the show.
    private static List<TerminalScreen> RunHosted(IApplication app, Func<ValueDialog> create, out ValueDialog? viewer, Action<ValueDialog>? step = null)
    {
        var content = new View { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        var window = new Window { X = 0, Y = 0, Width = 80, Height = 24, BorderStyle = LineStyle.None };
        window.Add(content);
        DialogScope.Mark(content);
        ValueDialog? shown = null;

        List<TerminalScreen> screens = TerminalHarness.RunWindow(app, window, 80, 24,
            () => DialogScope.Show(app, content, shown = create(), _ => { }),
            () =>
            {
                if (step is not null && shown is not null)
                {
                    step(shown);
                }
            });
        viewer = shown;
        return screens;
    }
}
