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
    [Fact]
    public void Shows_kind_and_details_and_updates_selection_with_tab_acceptance()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 20);
        using var window = new Window { Width = Dim.Fill(), Height = Dim.Fill(), BorderStyle = LineStyle.None };
        var area = new TextArea { Width = Dim.Fill(), Height = Dim.Fill(), Document = new TextDocument("") };
        window.Add(area);
        using var completion = new CodeCompletion(area, window);
        string? accepted = null;
        var items = JsonSerializer.SerializeToElement(new object[] {
            new { label = "alpha", kind = 3, detail = "first signature", documentation = new { kind = "markdown", value = "first documentation" } },
            new { label = "beta", kind = 3, detail = "second signature", documentation = new { kind = "plaintext", value = "second documentation" } }
        });
        UiScenario.Run(app, window, Body);
        IEnumerable<bool> Body()
        {
            area.SetFocus(); yield return true;
            completion.Show(items, item => accepted = item.GetProperty("label").GetString());
            yield return true;
            string screen = string.Join("\n", Enumerable.Range(0, 20).Select(y => UiScenario.Row(app, y)));
            Assert.Contains("ƒ", screen);
            Assert.Contains("first signature", screen);
            Assert.Contains("first documentation", screen);
            Assert.True(completion.HandleKey(Key.CursorDown));
            yield return true;
            screen = string.Join("\n", Enumerable.Range(0, 20).Select(y => UiScenario.Row(app, y)));
            Assert.Contains("second signature", screen);
            Assert.Contains("second documentation", screen);
            Assert.True(completion.HandleKey(Key.Tab));
            Assert.Equal("beta", accepted);
        }
    }

    [Fact]
    public void Narrow_editor_shows_details_below_list()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(24, 14);
        using var window = new Window { Width = Dim.Fill(), Height = Dim.Fill(), BorderStyle = LineStyle.None };
        var area = new TextArea { Width = Dim.Fill(), Height = Dim.Fill(), Document = new TextDocument("") };
        window.Add(area);
        using var completion = new CodeCompletion(area, window);
        var items = JsonSerializer.SerializeToElement(new[] { new { label = "longCompletionLabel", detail = "detail text" } });
        UiScenario.Run(app, window, Body);
        IEnumerable<bool> Body()
        {
            area.SetFocus(); yield return true;
            completion.Show(items, _ => { }); yield return true;
            var rows = Enumerable.Range(0, 14).Select(y => UiScenario.Row(app, y)).ToArray();
            int label = Array.FindIndex(rows, row => row.Contains("longCompletionLabel"));
            int detail = Array.FindIndex(rows, row => row.Contains("detail text"));
            Assert.True(label >= 0);
            Assert.True(detail > label);
        }
    }

    [Fact]
    public void Detail_is_omitted_when_editor_has_no_room()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(24, 4);
        using var window = new Window { Width = Dim.Fill(), Height = Dim.Fill(), BorderStyle = LineStyle.None };
        var area = new TextArea { Width = Dim.Fill(), Height = Dim.Fill(), Document = new TextDocument("") };
        window.Add(area);
        using var completion = new CodeCompletion(area, window);
        var items = JsonSerializer.SerializeToElement(new[] { new { label = "longCompletionLabel", detail = "hidden detail" } });
        UiScenario.Run(app, window, Body);
        IEnumerable<bool> Body()
        {
            area.SetFocus(); yield return true;
            completion.Show(items, _ => { }); yield return true;
            string screen = string.Join("\n", Enumerable.Range(0, 4).Select(y => UiScenario.Row(app, y)));
            Assert.Contains("longCompletionLabel", screen);
            Assert.DoesNotContain("hidden detail", screen);
        }
    }

    [Fact]
    public void Wheel_changes_selection_and_click_accepts_a_visible_item()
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
            area.SetFocus(); yield return true;
            completion.Show(items, item => accepted = item.GetProperty("label").GetString()); yield return true;
            var rows = Enumerable.Range(0, 20).Select(y => UiScenario.Row(app, y)).ToArray();
            int row = Array.FindIndex(rows, text => text.Contains("item00"));
            int col = rows[row].IndexOf("item00", StringComparison.Ordinal);
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.WheeledDown, ScreenPosition = new System.Drawing.Point(col, row) });
            yield return true;
            rows = Enumerable.Range(0, 20).Select(y => UiScenario.Row(app, y)).ToArray();
            int selectedRow = Array.FindIndex(rows, text => text.Contains("▸") && text.Contains("item03"));
            Assert.True(selectedRow >= 0);
            int targetRow = Array.FindIndex(rows, text => text.Contains("item04"));
            int targetCol = rows[targetRow].IndexOf("item04", StringComparison.Ordinal);
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new System.Drawing.Point(targetCol, targetRow) });
            Assert.Equal("item04", accepted);
        }
    }
}
