using Processes.Core;
using Processes.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using static Processes.Tests.Sample;

namespace Processes.Tests;

public class ProcessesColumnsTests
{
    private static string Ids(ProcessesView view) => string.Join(",", view.Columns().Select(column => column.Id));

    private static void Press(IApplication app, params Key[] keys)
    {
        foreach (var key in keys) app.Keyboard.RaiseKeyDownEvent(key);
    }

    [Theory]
    [InlineData(false, 56, "Name,Cpu,Memory,Pid")]
    [InlineData(false, 80, "Name,Cpu,Memory,Disk,Pid")]
    [InlineData(false, 110, "Name,Cpu,Memory,Resident,Disk,User,Pid")]
    [InlineData(false, 160, "Name,Cpu,Memory,Resident,Swap,Disk,CpuTime,User,Pid,Command")]
    [InlineData(false, 240, "Name,Cpu,Memory,Resident,Swap,Disk,CpuTime,Threads,User,Started,Pid,Command")]
    [InlineData(true, 56, "Name,Cpu,Memory,Pid")]
    [InlineData(true, 80, "Name,Cpu,Memory,Commit,Pid")]
    [InlineData(true, 110, "Name,Cpu,Memory,Resident,Commit,Disk,Pid")]
    [InlineData(true, 160, "Name,Cpu,Memory,Resident,Commit,Disk,CpuTime,User,Pid,Command")]
    [InlineData(true, 240, "Name,Cpu,Memory,Resident,Commit,Disk,CpuTime,Threads,Handles,User,Started,Pid,Command")]
    public void TheColumnsOfEachSystemFitTheWidth(bool windows, int width, string expected) => Screen.Run(width, 12, (app, view, _) =>
    {
        view.Update(windows ? Systems.Windows(1) : Systems.Linux(1));
        Assert.Equal(expected, Ids(view));
        var columns = view.Columns();
        string heading = Screen.Row(app, 1);
        Assert.All(columns, column => Assert.True(column.X + column.Width <= width, column.Name));
        Assert.All(columns, column => Assert.Contains(column.Name, heading));
        for (int i = 1; i < columns.Count; i++) Assert.Equal(columns[i - 1].X + columns[i - 1].Width + 2, columns[i].X);
        if (columns[^1].Id == ProcessSort.Command)
        {
            Assert.True(columns[^1].Width >= 20);
            Assert.Equal(width, columns[^1].X + columns[^1].Width);
        }
    }, windows);

    [Fact]
    public void TheListOfWindows() => Screen.Run(160, 12, (app, view, _) =>
    {
        view.Update(Systems.Windows(1));
        Press(app, Key.CursorRight);
        Assert.Equal(
            [
                " CPU — · Memory 8.0 of 32 GB · Committed 22.8 of 43.5 GB · I/O —",
                "  Name                                              CPU % ↓    Private    Work set    Commit        I/O    CPU time  User            PID  Command line",
                "► ▾ code (2) :3000                                      0.0     610 MB      850 MB    1.2 GB          –        1:05  me…            1200  \"C:\\Apps\\Code\\code.ex…",
                "      code :3000                                        0.0     410 MB      600 MB    900 MB          –           –  me             1200  \"C:\\Apps\\Code\\code.ex…",
                "      code                                              0.0     200 MB      250 MB    300 MB          –        1:05  other          1300  code.exe --type=rende…",
                "    System                                              0.0          –        3 MB    256 KB          –     1:02:03  —                 4  —",
            ],
            Enumerable.Range(0, 6).Select(row => Screen.Row(app, row).Replace("View: Apps", "").TrimEnd()));
    }, windows: true);

    [Fact]
    public void TheListOfLinux() => Screen.Run(160, 12, (app, view, _) =>
    {
        view.Update(Systems.Linux(1));
        Assert.Equal(
            [
                " CPU — · Memory 8.0 of 32 GB · Swap 0 of 6 GB · Disk —",
                "  Name                                              CPU % ↓    Private    Resident      Swap       Disk    CPU time  User            PID  Command line",
                "►   node server.js :3000                                0.0     410 MB      600 MB         –          –        4:05  me             1200  node server.js",
                "    postgres                                            0.0     200 MB      250 MB     12 MB          —           –  postgres       1300  postgres",
            ],
            Enumerable.Range(0, 4).Select(row => Screen.Row(app, row).Replace("View: Apps", "").TrimEnd()));
    });

    [Fact]
    public void TheSortedColumnStays() => Screen.Run(56, 12, (app, view, _) =>
    {
        view.Update(Systems.Windows(1));
        foreach (var column in new[] { ProcessSort.CpuTime, ProcessSort.Command, ProcessSort.Written, ProcessSort.Started })
        {
            view.ColumnChoices = new Dictionary<ProcessSort, bool> { [ProcessSort.Written] = true };
            view.Sort(column);
            var columns = view.Columns();
            Assert.Contains(columns, other => other.Id == column);
            Assert.All(columns, other => Assert.True(other.X + other.Width <= 56, other.Name));
            Assert.Contains("Private", Screen.Row(app, 1));
        }

        // A column that is off is not brought back by sorting by it.
        view.Sort(ProcessSort.Read);
        Assert.DoesNotContain(view.Columns(), other => other.Id == ProcessSort.Read);
    }, windows: true);

    [Theory]
    [InlineData(ProcessSort.Name, false)]
    [InlineData(ProcessSort.User, false)]
    [InlineData(ProcessSort.Command, false)]
    [InlineData(ProcessSort.Pid, false)]
    [InlineData(ProcessSort.Commit, true)]
    [InlineData(ProcessSort.Started, true)]
    [InlineData(ProcessSort.Handles, true)]
    public void TheFirstDirectionOfASort(ProcessSort column, bool descending) => Screen.Run(100, 12, (_, view, _) =>
    {
        view.Update(Systems.Windows(1));
        view.Sort(column);
        Assert.Equal((column, descending), view.SortOrder);
    }, windows: true);

    [Fact]
    public void TheMenusHaveWhatTheSystemHas() => Screen.Run(80, 12, (app, view, _) =>
    {
        view.Update(Systems.Windows(1));
        Assert.Equal("Name,CPU %,Private,Working set,Commit,I/O,Read,Written,CPU time,Threads,Handles,User,Started,PID,Command line",
            string.Join(",", view.SortCommands().Select(command => command.Name[2..])));
        var columns = view.ColumnCommands().ToDictionary(command => command.Name[2..], command => (command.Name[0], command.KeyText));
        Assert.DoesNotContain("Name", columns.Keys);
        Assert.Equal(('●', ""), columns["Commit"]);
        Assert.Equal(('●', "no space"), columns["I/O"]);
        Assert.Equal((' ', ""), columns["Read"]);
        Assert.Contains(view.Commands(), command => command is { Name: "Columns…", Section: "List" });
        Assert.Contains(view.Commands(), command => command is { Name: "System details…", Section: "List" });
    }, windows: true);

    [Fact]
    public void LinuxHasNoCommitAndNoHandles() => Screen.Run(240, 12, (_, view, _) =>
    {
        view.Update(Systems.Linux(1));
        string menu = string.Join(",", view.SortCommands().Select(command => command.Name[2..]));
        Assert.Equal("Name,CPU %,Private,Resident,Swap,Disk,Read,Written,CPU time,Threads,User,Started,PID,Command line", menu);
    });

    [Fact]
    public void ARightClickOnTheHeadingTurnsAColumnOffAndOn() => Screen.Run(110, 12, (app, view, _) =>
    {
        view.Update(Systems.Windows(1));
        var chosen = new List<(ProcessSort, bool)>();
        view.ColumnChosen += (column, on) => chosen.Add((column, on));
        for (int i = 0; i < 2; i++)
        {
            Screen.OnMenu(app, _ =>
            {
                Screen.Type(view, app, "Commit");
                Press(app, Key.Enter);
            });
            Screen.Click(view, 60, 1, MouseFlags.RightButtonClicked);
            Assert.Equal(i == 1, view.Columns().Any(column => column.Id == ProcessSort.Commit));
        }

        Assert.Equal([(ProcessSort.Commit, false), (ProcessSort.Commit, true)], chosen);
    }, windows: true);

    [Fact]
    public void TheTopLineAsksForTheSystemDetails() => Screen.Run(110, 12, (app, view, _) =>
    {
        view.Update(Systems.Windows(1));
        int asked = 0;
        view.SystemDetailsRequested += () => asked++;
        Screen.Click(view, 3, 0);
        Assert.Equal(1, asked);
        Assert.Contains("Committed", view.SystemDetails());
    }, windows: true);

    [Theory]
    [InlineData(80, 0)]
    [InlineData(85, 1)]
    [InlineData(95, 2)]
    public void CommittedIsColouredNearTheLimit(int share, int level) => Screen.Run(120, 12, (app, view, _) =>
    {
        var snapshot = Systems.Windows(1);
        view.Update(snapshot with { System = snapshot.System with { CommitUsed = share * Mega, CommitLimit = 100 * Mega } });
        string top = Screen.Row(app, 0);
        var plain = Screen.At(app, top.IndexOf("Memory", StringComparison.Ordinal), 0).Foreground;
        var color = Screen.At(app, top.IndexOf("Committed", StringComparison.Ordinal), 0).Foreground;
        Assert.Equal(level == 0, color == plain);
        if (level == 2) Assert.True(color.R > color.G + 40 && color.G < 0xb0, color.ToString());
        if (level == 1) Assert.True(color.G > color.B, color.ToString());
    }, windows: true);

    [Fact]
    public void WaitingForMemoryIsSaidAndStaysLongest() => Screen.Run(120, 12, (app, view, _) =>
    {
        var snapshot = Systems.Linux(1);
        ProcessSnapshot With(double last) => snapshot with
        {
            System = snapshot.System with { Pressure = new(new(last, 0, 0, default), new(0, 0, 0, default)) },
        };
        view.Update(With(0.9));
        Assert.DoesNotContain("Waiting", Screen.Row(app, 0));
        view.Update(With(3));
        string top = Screen.Row(app, 0);
        Assert.Contains("Disk – · Waiting for memory 3%", top);
        Assert.NotEqual(Screen.At(app, 1, 0).Foreground, Screen.At(app, top.IndexOf("Waiting", StringComparison.Ordinal), 0).Foreground);
    });

    [Fact]
    public void WaitingForMemoryStaysWhenAllElseGoes() => Screen.Run(40, 12, (app, view, _) =>
    {
        var snapshot = Systems.Linux(1);
        var pressure = new MemoryPressure(new(3, 0, 0, default), new(0, 0, 0, default));
        view.Update(snapshot with { System = snapshot.System with { Pressure = pressure } });
        string top = Screen.Row(app, 0);
        Assert.Contains("Waiting for memory 3%", top);
        Assert.DoesNotContain("Memory 8.0", top);
    });

    [Fact]
    public void FindSearchesTheExactCommandLine() => Screen.Run(160, 12, (app, view, _) =>
    {
        view.Update(Systems.Windows(1));
        // Two blanks, and quotes, which the arguments do not have.
        Screen.Type(view, app, "--new-window");
        Assert.Equal(1200, Assert.Single(view.Lines).Process.Key.Pid);
        Assert.True(ProcessList.Matches(view.Lines[0].Process, "code.exe\""));
    }, windows: true);

    [Fact]
    public void AProgramFolderOfWindowsIsTakenFromItsPath() => Screen.Run(100, 12, (_, view, _) =>
    {
        view.Update(Snapshot(1, Process(10, "a.exe", program: @"C:\Tools\a.exe")));
        string? folder = null;
        view.FolderRequested += path => folder = path;
        view.ItemCommands().Single(command => command.Name == "Open program folder").Execute!();
        Assert.Equal(@"C:\Tools", folder);
        view.Update(Snapshot(2, Process(10, "a.exe", program: @"C:\a.exe")));
        view.ItemCommands().Single(command => command.Name == "Open program folder").Execute!();
        Assert.Equal(@"C:\", folder);
    }, windows: true);

    [Fact]
    public void AStartTimeSaysAsMuchAsIsNeeded()
    {
        var now = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        string At(DateTimeOffset time) => ProcessFormat.Started(time, now, TimeZoneInfo.Utc);
        Assert.Equal("08:05", At(now.AddMinutes(-115)));
        Assert.Equal("26-Dec", At(now.AddDays(-2)));
        Assert.Equal("23-Nov-2025", At(new(2025, 11, 23, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal("4:05", ProcessFormat.Time(TimeSpan.FromSeconds(245)));
        Assert.Equal("1:02:03", ProcessFormat.Time(TimeSpan.FromSeconds(3723)));
    }
}
