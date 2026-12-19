using Terminal.Gui.Drawing;
using System.Text.Json;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex.Tests;

public class CompletionPopupTests
{
    [Fact]
    public void Popup_draws_border_and_scroll_indicators_and_accepts_page_selection()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(60, 20);
        using var window = new Window { Width = Dim.Fill(), Height = Dim.Fill(), BorderStyle = LineStyle.None };
        var area = new TextArea { Width = Dim.Fill(), Height = Dim.Fill(), Document = new TextDocument("") };
        window.Add(area);
        using var completion = new CodeCompletion(area, window);
        string? accepted = null;
        var items = JsonSerializer.SerializeToElement(Enumerable.Range(0, 12).Select(i => new { label = $"item{i:00}" }));
        UiScenario.Run(app, window, Body);
        IEnumerable<bool> Body()
        {
            area.SetFocus();
            yield return true;
            completion.Show(items, item => accepted = item.GetProperty("label").GetString());
            yield return true;
            string screen = string.Join("\n", Enumerable.Range(0, 20).Select(y => UiScenario.Row(app, y)));
            Assert.Contains("┌", screen);
            Assert.Contains("┘", screen);
            Assert.Contains("▼", screen);
            Assert.True(area.HasFocus);
            Assert.True(completion.HandleKey(Key.PageDown));
            yield return true;
            screen = string.Join("\n", Enumerable.Range(0, 20).Select(y => UiScenario.Row(app, y)));
            Assert.Contains("▲", screen);
            Assert.True(completion.HandleKey(Key.Enter));
            Assert.Equal("item08", accepted);
        }
    }
}
