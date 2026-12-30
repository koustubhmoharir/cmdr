using Processes.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using static Processes.Tests.Sample;

namespace Processes.Tests;

public class ProcessesDrawingTests
{
    [Theory]
    [InlineData(50, "Name,Cpu,Memory", 20)]
    [InlineData(60, "Name,Cpu,Memory,Pid", 24)]
    [InlineData(80, "Name,Cpu,Memory,Disk,Pid", 32)]
    [InlineData(120, "Name,Cpu,Memory,Disk,User,Pid", 48)]
    [InlineData(160, "Name,Cpu,Memory,Disk,CpuTime,Threads,User,Pid,Command", 48)]
    public void ColumnsGoAsTheViewNarrows(int width, string expected, int name) => Screen.Run(width, 10, (app, view, _) =>
    {
        view.Update(Snapshot(1, Process(10, "alpha")));
        app.LayoutAndDraw();
        var columns = view.Columns().ToArray();
        Assert.Equal(expected, string.Join(",", columns.Select(column => column.Id)));
        Assert.Equal(name, columns[0].Width);
        Assert.All(columns, column => Assert.True(column.X + column.Width <= width, column.Name));
        string heading = Screen.Row(app, 1);
        Assert.All(columns, column => Assert.Contains(column.Name, heading));
        Assert.DoesNotContain(width < 70 ? "Disk " : "~", heading);
    });

    [Fact]
    public void HeadingsAndValuesLineUp() => Screen.Run(140, 10, (app, view, _) =>
    {
        view.Update(Snapshot(1, Process(4321, "alpha", memory: 410 * Mega, arguments: ["alpha", "--fast"], disk: null),
            Process(4322, "beta")));
        string heading = Screen.Row(app, 1), data = Screen.Row(app, 2);
        foreach (var column in view.Columns())
        {
            string head = heading.Substring(column.X, column.Width), value = data.Substring(column.X, column.Width);
            if (column.Right)
            {
                Assert.False(head.EndsWith(' '), column.Name);
                Assert.False(value.EndsWith(' '), column.Name);
            }
            else
            {
                Assert.False(head.StartsWith(' '), column.Name);
            }
        }

        Assert.Contains("410 MB", data);
        Assert.Contains("—", data);
        Assert.Contains("alpha --fast", data);
        Assert.Contains("CPU % ↓", heading);
        Assert.StartsWith(" CPU — · Memory 8.0 of 32 GB · Disk —", Screen.Row(app, 0));
        Assert.EndsWith("View: Apps ", Screen.Row(app, 0));
        Assert.Contains("2 processes · 2 apps", Screen.Row(app, 8));
        Assert.EndsWith("Updated 10:00:00", Screen.Row(app, 8));
    });

    [Fact]
    public void HintsFitEightyColumns() => Screen.Run(80, 10, (app, view, _) =>
    {
        view.Update(Snapshot(1, Process(10, "alpha")));
        string hints = Screen.Row(app, 9);
        foreach (string hint in new[] { "Enter Details", "Del End", "^F Find", "Alt+V View", "Alt+S Sort", "F10 Item", "^P Commands" })
            Assert.Contains(hint, hints);
    });

    [Fact]
    public void TopLineLosesPartsFromTheRight() => Screen.Run(40, 10, (app, view, _) =>
    {
        view.Update(Snapshot(1, Process(10, "alpha")));
        string top = Screen.Row(app, 0);
        Assert.Contains("Memory 8.0 of 32 GB", top);
        Assert.DoesNotContain("CPU —", top);
        Assert.DoesNotContain("Disk", top);
        Assert.Contains("View: Apps", top);
    });

    [Fact]
    public void ValuesHaveTheirColoursAndAnEndedRowIsFaint() => Screen.Run(120, 10, (app, view, _) =>
    {
        view.Update(Snapshot(1, Process(10, "busy"), Process(11, "idle"), Process(12, "gone", memory: 2048 * Mega)));
        view.Update(Snapshot(2, Process(10, "busy", cpu: 1, memory: 3 * Mega), Process(11, "idle", memory: 500)));
        var columns = view.Columns().ToDictionary(column => column.Id);
        int Line(string title) => 2 + view.Lines.ToList().FindIndex(line => line.Process.Title == title);
        int Right(ProcessSort column) => columns[column].X + columns[column].Width - 1;

        var amber = Screen.At(app, Right(ProcessSort.Cpu), Line("busy")).Foreground;
        Assert.NotEqual(amber, Screen.At(app, Right(ProcessSort.Cpu), Line("idle")).Foreground);
        Assert.Equal(SizeColors.Of(3 * Mega), Screen.At(app, Right(ProcessSort.Memory), Line("busy")).Foreground);
        Assert.Equal(SizeColors.Of(500), Screen.At(app, Right(ProcessSort.Memory), Line("idle")).Foreground);
        Assert.All(columns.Values, column =>
            Assert.True(Screen.At(app, column.X, Line("gone")).Style.HasFlag(TextStyle.Faint), column.Name));
        Assert.False(Screen.At(app, columns[ProcessSort.Name].X, Line("busy")).Style.HasFlag(TextStyle.Faint));
    });

    [Fact]
    public void TheCursorRowHasABandAndAnArrow() => Screen.Run(100, 10, (app, view, _) =>
    {
        view.Update(Snapshot(1, Process(10, "alpha"), Process(11, "beta")));
        Assert.StartsWith("►", Screen.Row(app, 2));
        var cursor = Screen.At(app, 50, 2);
        Assert.True(cursor.Style.HasFlag(TextStyle.Bold));
        Assert.NotEqual(cursor.Background, Screen.At(app, 50, 3).Background);
        app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
        Assert.StartsWith(" ", Screen.Row(app, 2));
        Assert.StartsWith("►", Screen.Row(app, 3));
    });

    [Fact]
    public void NameShowsCountAndAtMostThreePorts() => Screen.Run(160, 10, (app, view, _) =>
    {
        view.Update(Snapshot(1, Process(10, "server", ports: [80, 443, 3000, 4000]), Process(11, "worker", parent: 10)));
        Assert.Contains("▸ server (2) :80 :443 :3000…", Screen.Row(app, 2));
        app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
        Assert.Contains("▾ server (2)", Screen.Row(app, 2));
        Assert.Contains("    server :80", Screen.Row(app, 3));
    });

    [Fact]
    public void AListBeforeTheFirstReadSaysSo() => Screen.Run(80, 10, (app, view, _) =>
    {
        Assert.Contains("Reading processes…", Screen.Row(app, 2));
        view.Status("Process list stale · no access", true);
        Assert.Contains("Process list stale · no access", Screen.Row(app, 8));
        view.Update(Snapshot(1, Process(10, "alpha")));
        Assert.DoesNotContain("stale", Screen.Row(app, 8));
    });
}
