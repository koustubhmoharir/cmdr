using System.Globalization;
using Processes.Core;
using Processes.Tui;
using Shared.Tui;
using Shared.Tui.Files;
using static Processes.Tests.Sample;

namespace Processes.Tests;

public class ProcessDetailsTextTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 10, 19, 0, TimeSpan.Zero);

    private static ProcessRow Row(ProcessInfo info, string? title = null) => new(info, title ?? info.Name, 6.3, 0, false);

    [Fact]
    public void AllKnownValuesHaveALine()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var systemd = Row(Process(1, "systemd", parent: 0));
        var bash = Row(Process(5, "bash"));
        var npm = Row(Process(7, "npm", parent: 5));
        var row = Row(Process(9, "node", parent: 7, memory: 410 * Mega, arguments: ["node", "my server.js", ""], ports: [80, 3000],
            program: "/usr/bin/node") with { StartTime = Now - TimeSpan.FromMinutes(125), Threads = 11, Service = "web" });
        string text = ProcessDetailsText.Build(row, [systemd, bash, npm, row], new("/srv/app", ["/dev/null", "socket:[1]"]),
            [(0, 100 * Mega), (8, 420 * Mega), (4, 410 * Mega)], Now, TimeZoneInfo.Utc).Text;

        Assert.Equal(
            """
            Command         node "my server.js" ""
            Program         /usr/bin/node
            Folder          /srv/app
            User            me
            Service         web

            PID             9
            Parent PID      7
            Parents         systemd › bash › npm
            Started         28-Dec-2026 08:14 (2 h 5 min ago)
            Threads         11

            Private         410 MB

            CPU             6.3%
            CPU time        0:00

            Disk            –

            Ports           80, 3000

            CPU history     ▁█▅  highest 8.0%
            Memory history  ▃██  highest 420 MB

            Open files (2)
            /dev/null
            socket:[1]
            """.ReplaceLineEndings("\n"), text);
    }

    [Fact]
    public void AllThatWindowsGivesHasItsGroupAndName()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var row = Row(Process(1200, "code.exe", parent: 4, memory: 410 * Mega, program: @"C:\Apps\code.exe") with
        {
            CommandLine = "\"C:\\Apps\\code.exe\"  --new-window", Resident = 600 * Mega, PeakResident = 700 * Mega, Commit = 900 * Mega,
            PeakCommit = 1024 * Mega, Virtual = 2048 * Mega, PagedPool = Mega, NonpagedPool = 2 * Mega, PageFaults = 12, Handles = 812,
            Threads = 31, Priority = 8, Session = 1, Cpu = TimeSpan.FromSeconds(3723), UserTime = TimeSpan.FromSeconds(3600),
            KernelTime = TimeSpan.FromSeconds(123), Read = 3 * Mega, Written = Mega,
        });
        string text = ProcessDetailsText.Build(row, [row], new(null, null) { FilesUnsupported = true, Windows = ["main.cs", "Settings"] },
            [], Now, TimeZoneInfo.Utc, windows: true).Text;

        Assert.Equal(
            """
            Command         "C:\Apps\code.exe"  --new-window
            Program         C:\Apps\code.exe
            Folder          withheld
            Window          main.cs
                            Settings
            User            me
            Session         1

            PID             1200
            Parent PID      4
            Threads         31
            Handles         812
            Priority        8

            Private         410 MB
            Working set     600 MB (highest 700 MB)
            Commit          900 MB (highest 1.0 GB)
            Virtual         2.0 GB
            Paged pool      1.0 MB
            Nonpaged pool   2.0 MB
            Page faults     12

            CPU             6.3%
            CPU time        1:02:03
            User time       1:00:00
            Kernel time     2:03

            I/O             –
            Read            3.0 MB
            Written         1.0 MB

            Open files      not read on Windows
            """.ReplaceLineEndings("\n").Replace("1.0 MB", ProcessFormat.Size(Mega)).Replace("2.0 MB", ProcessFormat.Size(2 * Mega))
                .Replace("3.0 MB", ProcessFormat.Size(3 * Mega)), text);
    }

    [Fact]
    public void TheSystemDetailsOfWindowsAddUpTheCommit()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var snapshot = Systems.Windows(1);
        var rows = new ProcessTracker().Update(snapshot);
        string text = SystemDetailsText.Build(snapshot, rows, windows: true).Text;

        Assert.Contains("Committed            22.8 GB of 43.5 GB (52%)\n", text);
        Assert.Contains("Free to commit       20.7 GB\n", text);
        Assert.Contains("Highest since start  30.0 GB\n", text);
        Assert.Contains("Commit of processes  1.2 GB\n", text);
        Assert.Contains("Commit of the rest   21.6 GB", text);
        Assert.Contains("Most commit\n", text);
        Assert.Contains("code (PID 1200)\n", text);
        Assert.Contains("Page file            C:\\pagefile.sys\n  Size               8.0 GB\n  Used               1.0 GB\n  Highest use        2.0 GB", text);
        Assert.DoesNotContain("Swap", text);
        Assert.DoesNotContain("not enforced", text);
    }

    [Fact]
    public void TheCommitOfTheRestIsLeftOutWhenTheProcessesHaveMore()
    {
        var snapshot = Systems.Windows(1);
        snapshot = snapshot with { System = snapshot.System with { CommitUsed = Mega } };
        string text = SystemDetailsText.Build(snapshot, new ProcessTracker().Update(snapshot), windows: true).Text;
        Assert.Contains("Commit of processes", text);
        Assert.DoesNotContain("Commit of the rest", text);
    }

    [Fact]
    public void TheSystemDetailsOfLinuxHaveSwapAndWaiting()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var snapshot = Systems.Linux(1);
        var share = new PressureShares(3, 2, 1, TimeSpan.FromSeconds(65));
        snapshot = snapshot with { System = snapshot.System with { Pressure = new(share, share) } };
        string text = SystemDetailsText.Build(snapshot, new ProcessTracker().Update(snapshot), windows: false).Text;
        output.WriteLine(text);
        foreach (string part in new[]
        {
            "Committed", "8.0 GB of 10.0 GB (80%) (not enforced)", "Cache", "Buffers", "Reclaimable", "Swap used", "Swap total",
            "Waiting for memory", "some, last 10 s", "full, since start", "1:05", "Processes ended for want of memory  0",
        })
            Assert.Contains(part, text);
        foreach (string part in new[] { "Handles", "Commit of", "Kernel", "Page file", "Highest" })
            Assert.DoesNotContain(part, text);
        snapshot = snapshot with { System = snapshot.System with { CommitEnforced = null } };
        Assert.DoesNotContain("enforced", SystemDetailsText.Build(snapshot, [], windows: false).Text);
    }

    [Fact]
    public void LabelsSizesPathsAndWithheldValuesHaveTheirTones()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var row = Row(Process(9, "node", parent: 0, memory: 410 * Mega, program: "/usr/bin/node", user: null) with { Arguments = null });
        StyledText styled = ProcessDetailsText.Build(row, [row], new("/srv/app", null), [], Now, TimeZoneInfo.Utc);

        Assert.Same(TextTone.Label, styled.SpanAt(styled.Text.IndexOf("PID".PadRight(16), StringComparison.Ordinal))?.Tone);
        Assert.Same(TextTone.Dim, ToneOf(styled, "User", "withheld"));
        Assert.Same(TextTone.Directory, ToneOf(styled, "Program", "/usr/bin/node"));
        Assert.Same(TextTone.Name, ToneOf(styled, "Program", "/usr/bin/node", offset: "/usr/bin/".Length));
        var memory = ToneOf(styled, "Private", ProcessFormat.Size(410 * Mega));
        Assert.Equal(SizeColors.Of(410 * Mega), memory!.On(new Terminal.Gui.Drawing.Color(0x10, 0x10, 0x10)));
    }

    // The tone of the character at an offset into the value of a label's line, which the line must have.
    private static TextTone? ToneOf(StyledText styled, string label, string value, int offset = 0)
    {
        string start = label.PadRight(16);
        int line = styled.Text.IndexOf(start + value, StringComparison.Ordinal);
        Assert.True(line >= 0, $"No line of {label} with {value}.");
        return styled.SpanAt(line + start.Length + offset)?.Tone;
    }

    [Fact]
    public void WithheldValuesSaySoAndUnknownOnesAreLeftOut()
    {
        var row = Row(Process(9, "node", parent: 0, user: null) with { Arguments = null });
        string text = ProcessDetailsText.Build(row, [row], new(null, null), [], Now, TimeZoneInfo.Utc).Text;
        foreach (string label in new[] { "Command", "Program", "Folder", "User", "Open files" })
            Assert.Contains(text.Split('\n'), line => line.StartsWith(label, StringComparison.Ordinal) && line.EndsWith("withheld", StringComparison.Ordinal));
        foreach (string label in new[] { "Started", "Threads", "Service", "Ports", "Parents", "history" })
            Assert.DoesNotContain(label, text);
    }
}
