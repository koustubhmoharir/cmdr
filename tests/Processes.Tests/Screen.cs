using System.Globalization;
using Processes.Core;
using Processes.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Processes.Tests;

internal sealed class FakeClock : TimeProvider
{
    private TimeSpan _now;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _now.Ticks;
    public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero) + _now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    public void Advance(double seconds) => _now += TimeSpan.FromSeconds(seconds);
}

/// <summary>Makes snapshots, with a CPU time that grows so that the second read has shares.</summary>
internal static class Sample
{
    public const long Mega = 1024 * 1024;

    public static ProcessInfo Process(int pid, string name, int parent = 1, double cpu = 0, long memory = 10 * Mega,
        string[]? arguments = null, long? disk = 0, int[]? ports = null, string? program = null, string? user = "me") => new()
        {
            Key = new ProcessKey("", pid, pid),
            ParentPid = parent,
            Name = name,
            Arguments = arguments ?? [name],
            Program = program,
            User = user,
            Cpu = TimeSpan.FromSeconds(cpu),
            Memory = memory,
            Disk = disk,
            Ports = ports ?? [],
        };

    public static ProcessSnapshot Snapshot(double at, params ProcessInfo[] processes) =>
        new(TimeSpan.FromSeconds(at), processes, 4, 8L * 1024 * Mega, 32L * 1024 * Mega);
}

/// <summary>A view in a running window of a given size.</summary>
internal static class Screen
{
    public static void Run(int width, int height, Action<IApplication, ProcessesView, FakeClock> test, bool windows = false)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        var clock = new FakeClock();
        using var view = new ProcessesView(app, clock, windows) { Width = Dim.Fill(), Height = Dim.Fill() };
        using var window = new Window { Width = width, Height = height, BorderStyle = LineStyle.None };
        window.Add(view);
        Exception? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(30), () =>
        {
            try
            {
                view.SetFocus();
                test(app, view, clock);
            }
            catch (Exception ex) { failure = ex; }
            finally { app.RequestStop(window); }
            return false;
        });
        app.Run(window);
        if (failure is not null) throw new InvalidOperationException(failure.ToString(), failure);
    }

    public static string Row(IApplication app, int row)
    {
        app.LayoutAndDraw();
        return string.Concat(Enumerable.Range(0, app.Screen.Width).Select(column => app.Driver!.Contents![row, column].Grapheme));
    }

    public static Attribute At(IApplication app, int column, int row)
    {
        app.LayoutAndDraw();
        return app.Driver!.Contents![row, column].Attribute!.Value;
    }

    public static void Click(ProcessesView view, int x, int y, MouseFlags flags = MouseFlags.LeftButtonClicked) =>
        view.HandleMouse(new Mouse { Position = new(x, y), ScreenPosition = new(x, y), Flags = flags });

    public static void Type(ProcessesView view, IApplication app, string text)
    {
        foreach (char c in text) app.Keyboard.RaiseKeyDownEvent((Key)c);
    }

    /// <summary>Acts on the next menu that opens, which is run inside the caller.</summary>
    public static void OnMenu(IApplication app, Action<CommandPaletteDialog> act) =>
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not CommandPaletteDialog menu) return true;
            act(menu);
            return false;
        });
}
