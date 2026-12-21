using Services.Core;
using Services.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Services.Tests;

public class ServiceAppearanceTests
{
    [Fact]
    public void StartupColorsDistinguishValuesInBothThemes()
    {
        string[] windows = ["automatic", "manual", "disabled", "unknown"];
        string[] linux = ["enabled", "enabled-runtime", "disabled", "static", "indirect", "generated",
            "transient", "linked", "linked-runtime", "masked", "masked-runtime", "bad", "unknown"];
        foreach (var bg in new[] { Color.Black, Color.White })
        foreach (var values in new[] { windows, linux })
        {
            var colors = values.Select(value => ServicesView.StartupColor(value, bg)).ToArray();
            Assert.Equal(colors.Length, colors.Distinct().Count());
            Assert.All(colors, c => Assert.True(ColorContrast.ContrastRatio(c, bg) >= 4.5));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NumberedControlsAndServiceColumnsUseSeparateColors(bool windows)
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(120, 12);
        using var window = new Window { Width = 120, Height = 12, BorderStyle = LineStyle.None };
        var view = new ServicesView(app, windows) { Width = Dim.Fill(), Height = Dim.Fill() };
        window.Add(view);
        view.UpdateRows([
            new ServiceInfo("alpha", ServiceState.Running, "manual", "", 123, null, "") { Publisher = "Vendor Z" },
            new ServiceInfo("beta", ServiceState.Failed, "disabled", "", null, null, "") { Publisher = "Vendor A" },
            new("gamma", ServiceState.Stopped, "automatic", "", null, null, "")
        ]);
        Exception? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(60), () =>
        {
            try
            {
                app.LayoutAndDraw();
                string Row(int y) => string.Concat(Enumerable.Range(0, view.Viewport.Width).Select(x => app.Driver.Contents![y, x].Grapheme));
                Terminal.Gui.Drawing.Attribute Cell(int y, int x) => app.Driver.Contents![y, x].Attribute ?? default;
                string header = Row(0);
                Assert.Contains("1 Live (2) 2 Failed (1) 3 All (3)", header);
                int failed = header.IndexOf("2 Failed", StringComparison.Ordinal);
                Assert.Equal(BarColors.TargetKey, Cell(0, failed).Foreground);
                Assert.Equal(BarColors.TargetText, Cell(0, failed + 2).Foreground);
                var name = Cell(2, 2);
                Assert.Equal(PickerColors.Name(name.Background, app.Driver.DefaultAttribute), name.Foreground);
                var pid = Cell(2, Row(2).IndexOf("123", StringComparison.Ordinal));
                var startup = Cell(2, Row(2).IndexOf("manual", StringComparison.Ordinal));
                Assert.NotEqual(name.Foreground, pid.Foreground);
                Assert.NotEqual(startup.Foreground, pid.Foreground);
                Assert.Equal(ServicesView.StartupColor("manual", startup.Background), startup.Foreground);
                view.HandleMouse(new Mouse { Position = new(failed, 0), Flags = MouseFlags.LeftButtonClicked });
                Assert.Equal("beta", view.Selected?.Unit);
                view.HandleKey(Key.D3);
                if (windows)
                {
                    Assert.DoesNotContain("Scope", header);
                    int publisher = Row(1).IndexOf("Publisher", StringComparison.Ordinal);
                    Assert.Equal(publisher, Row(2).IndexOf("Vendor Z", StringComparison.Ordinal));
                    Assert.True(view.HandleMouse(new Mouse { Position = new(publisher, 1), Flags = MouseFlags.LeftButtonClicked }));
                    view.HandleKey(Key.Home);
                    Assert.Equal("beta", view.Selected?.Unit);
                    view.Sort(5);
                    view.HandleKey(Key.End);
                    Assert.Equal("gamma", view.Selected?.Unit);
                }
                else
                {
                    Assert.StartsWith("0 Scope - System", header);
                    app.AddTimeout(TimeSpan.FromMilliseconds(30), () =>
                    {
                        if (app.TopRunnableView is not CommandPaletteDialog) return false;
                        app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                        app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                        return false;
                    });
                    app.Keyboard.RaiseKeyDownEvent(Key.D0);
                    Assert.Equal(ServiceScope.User, view.Scope);
                }
            }
            catch (Exception ex) { failure = ex; }
            finally { app.RequestStop(window); }
            return false;
        });
        app.Run(window);
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }
}
