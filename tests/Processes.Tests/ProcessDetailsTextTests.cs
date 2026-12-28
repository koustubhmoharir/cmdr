using System.Globalization;
using Processes.Core;
using Processes.Tui;
using static Processes.Tests.Sample;

namespace Processes.Tests;

public class ProcessDetailsTextTests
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
            [(0, 100 * Mega), (8, 420 * Mega), (4, 410 * Mega)], Now, TimeZoneInfo.Utc);

        Assert.Equal(
            """
            Command         node "my server.js" ""
            Program         /usr/bin/node
            Folder          /srv/app
            User            me
            PID             9
            Started         28-Dec-2026 08:14 (2 h 5 min ago)
            Threads         11
            Service         web
            Ports           80, 3000
            Parents         systemd › bash › npm
            CPU             6.3%
            Memory          410 MB
            CPU history     ▁█▅  highest 8.0%
            Memory history  ▃██  highest 420 MB

            Open files (2)
            /dev/null
            socket:[1]
            """.ReplaceLineEndings("\n"), text);
    }

    [Fact]
    public void WithheldValuesSaySoAndUnknownOnesAreLeftOut()
    {
        var row = Row(Process(9, "node", parent: 0, user: null) with { Arguments = null });
        string text = ProcessDetailsText.Build(row, [row], new(null, null), [], Now, TimeZoneInfo.Utc);
        foreach (string label in new[] { "Command", "Program", "Folder", "User", "Open files" })
            Assert.Contains(text.Split('\n'), line => line.StartsWith(label, StringComparison.Ordinal) && line.EndsWith("withheld", StringComparison.Ordinal));
        foreach (string label in new[] { "Started", "Threads", "Service", "Ports", "Parents", "history" })
            Assert.DoesNotContain(label, text);
    }
}
