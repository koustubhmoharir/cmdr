using Processes.Core;
using static Processes.Tests.Sample;

namespace Processes.Tests;

/// <summary>Reads with all that each system gives.</summary>
internal static class Systems
{
    private static readonly DateTimeOffset Today = new(2026, 12, 28, 8, 5, 0, TimeSpan.Zero);
    private const long Giga = 1024 * Mega;

    public static ProcessSnapshot Windows(double at, double busy = 0) => Snapshot(at,
        Process(4, "System", parent: 0, memory: 0, user: null) with
        {
            Arguments = null, Resident = 3 * Mega, Commit = Mega / 4, Handles = 5120, Threads = 210, Cpu = TimeSpan.FromSeconds(3723),
            StartTime = Today.AddDays(-400),
        },
        Process(1200, "code.exe", parent: 0, cpu: busy, memory: 410 * Mega, disk: 0, ports: [3000],
            program: @"C:\Apps\Code\code.exe", user: "me") with
        {
            CommandLine = "\"C:\\Apps\\Code\\code.exe\" --new-window  C:\\src", Resident = 600 * Mega, Commit = 900 * Mega,
            Handles = 812, Threads = 31, Read = 0, Written = 0, StartTime = Today,
        },
        Process(1300, "code.exe", parent: 1200, memory: 200 * Mega, program: @"C:\Apps\Code\code.exe", user: "other") with
        {
            CommandLine = "code.exe --type=renderer", Resident = 250 * Mega, Commit = 300 * Mega, Handles = 100, Threads = 9,
            Read = 0, Written = 0, Cpu = TimeSpan.FromSeconds(65), StartTime = Today.AddDays(-2),
        }) with
    {
        DiskIsAllIo = true,
        System = new SystemFigures
        {
            CommitUsed = 228 * Giga / 10, CommitLimit = 435 * Giga / 10, CommitPeak = 30 * Giga, Cache = 4 * Giga, KernelPaged = Giga,
            KernelNonpaged = Giga / 2, Handles = 6032, Threads = 250, PageFiles = [new(@"C:\pagefile.sys", 8 * Giga, Giga, 2 * Giga)],
        },
    };

    public static ProcessSnapshot Linux(double at, double busy = 0) => Snapshot(at,
        Process(1200, "node", parent: 0, cpu: busy, memory: 410 * Mega, arguments: ["node", "server.js"], ports: [3000],
            program: "/usr/bin/node", user: "me") with
        {
            Resident = 600 * Mega, Swap = 0, Threads = 11, Read = 0, Written = 0, StartTime = Today,
            Cpu = TimeSpan.FromSeconds(busy + 245),
        },
        Process(1300, "postgres", parent: 0, memory: 200 * Mega, disk: null, user: "postgres") with
        {
            Resident = 250 * Mega, Swap = 12 * Mega, Threads = 1, StartTime = Today.AddDays(-2),
        }) with
    {
        System = new SystemFigures
        {
            CommitUsed = 8 * Giga, CommitLimit = 10 * Giga, CommitEnforced = false, Cache = 4 * Giga, Buffers = Giga / 4,
            Reclaimable = Giga / 2, SwapUsed = 0, SwapTotal = 6 * Giga, Threads = 140, OutOfMemoryEnds = 0,
        },
    };
}
