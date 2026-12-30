using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Processes.Core.Tests;

/// <summary>Checks against the real Windows. On other systems each test returns at once.</summary>
public sealed class WindowsProcessesTests
{
    private static ProcessInfo Own(ProcessSnapshot snapshot) => snapshot.Processes.Single(p => p.Key.Pid == Environment.ProcessId);

    [Fact]
    public void The_own_process_is_read_as_dotnet_sees_it()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var source = new WindowsProcesses();
        source.Read(false, default);
        using var self = Process.GetCurrentProcess();

        var snapshot = source.Read(false, default);
        var info = Own(snapshot);
        self.Refresh();

        Assert.Equal(Environment.GetCommandLineArgs()[^1], info.Arguments![^1]);
        Assert.Contains(info.Arguments![^1], info.CommandLine!);
        Assert.Contains(Environment.UserName, info.User, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Environment.ProcessPath, info.Program, ignoreCase: true);
        Assert.Equal(self.SessionId, info.Session);
        Assert.InRange((info.StartTime!.Value.UtcDateTime - self.StartTime.ToUniversalTime()).TotalSeconds, -1, 1);
        Assert.InRange(info.Memory, 1 << 20, info.Resident!.Value);
        Assert.InRange(info.Resident!.Value, self.WorkingSet64 / 2, self.WorkingSet64 * 2);
        Assert.InRange(info.Commit!.Value, self.PrivateMemorySize64 / 2, self.PrivateMemorySize64 * 2);
        Assert.InRange(info.PeakResident!.Value, info.Resident!.Value, long.MaxValue);
        Assert.InRange(info.Handles!.Value, self.HandleCount / 2, self.HandleCount * 2);
        Assert.InRange(info.Threads, 1, 10000);
        Assert.InRange(info.Cpu, TimeSpan.Zero, self.TotalProcessorTime + TimeSpan.FromSeconds(5));

        Assert.Equal(Environment.CurrentDirectory.TrimEnd('\\'), source.ReadDetails(info.Key, default)!.Folder!.TrimEnd('\\'), ignoreCase: true);
    }

    [Fact]
    public void A_started_child_is_found_with_its_folder_and_is_gone_after_it_is_killed()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var source = new WindowsProcesses();
        string folder = Environment.SystemDirectory;
        using var child = Process.Start(new ProcessStartInfo(Path.Combine(folder, "ping.exe"), ["-n", "30", "127.0.0.1"])
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        })!;
        ProcessKey key;
        try
        {
            // The loader needs a moment to set up what the folder is read from.
            child.StandardOutput.ReadLine();
            var info = source.Read(false, default).Processes.Single(p => p.Key.Pid == child.Id);
            key = info.Key;
            Assert.Equal(Environment.ProcessId, info.ParentPid);
            Assert.Equal(["-n", "30", "127.0.0.1"], info.Arguments!.Skip(1));
            var details = source.ReadDetails(key, default)!;
            Assert.Equal(folder, details.Folder, ignoreCase: true);
            Assert.True(details.FilesUnsupported);
        }
        finally
        {
            child.Kill();
            child.WaitForExit();
        }

        Assert.DoesNotContain(source.Read(false, default).Processes, p => p.Key == key);
        Assert.Null(source.ReadDetails(key, default));
    }

    [Fact]
    public void A_port_that_this_process_listens_on_is_among_its_ports()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var four = new TcpListener(IPAddress.Loopback, 0);
        var six = new TcpListener(IPAddress.IPv6Loopback, 0);
        four.Start();
        six.Start();
        try
        {
            var ports = Own(new WindowsProcesses().Read(false, default)).Ports;

            Assert.Contains(((IPEndPoint)four.LocalEndpoint).Port, ports);
            Assert.Contains(((IPEndPoint)six.LocalEndpoint).Port, ports);
        }
        finally
        {
            four.Stop();
            six.Stop();
        }
    }

    [Fact]
    public void The_figures_of_the_system_are_within_reason()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var snapshot = new WindowsProcesses().Read(false, default);
        var system = snapshot.System;

        Assert.True(snapshot.DiskIsAllIo);
        Assert.InRange(snapshot.Processors, Environment.ProcessorCount, 4096);
        Assert.InRange(snapshot.MemoryTotal, 1L << 30, 1L << 46);
        Assert.InRange(snapshot.MemoryUsed, 1L << 28, snapshot.MemoryTotal);
        Assert.InRange(system.CommitUsed!.Value, 1L << 28, system.CommitLimit!.Value);
        Assert.InRange(system.CommitPeak!.Value, system.CommitUsed.Value, 1L << 46);
        Assert.InRange(system.Cache!.Value, 1, snapshot.MemoryTotal);
        Assert.InRange(system.KernelPaged!.Value, 1, snapshot.MemoryTotal);
        Assert.InRange(system.KernelNonpaged!.Value, 1, snapshot.MemoryTotal);
        Assert.InRange(system.Handles!.Value, 1000, int.MaxValue);
        Assert.InRange(system.Threads!.Value, 100, int.MaxValue);
        Assert.All(system.PageFiles!, file =>
        {
            Assert.Equal(':', file.Path[1]);
            Assert.InRange(file.Used, 0, file.Size);
            Assert.InRange(file.Peak, file.Used, file.Size);
        });
        Assert.Contains(snapshot.Processes, p => p.Key.Pid == 4 && p.Name == "System");
        Assert.Contains(snapshot.Processes, p => p.Service is not null);
    }

    [Fact]
    public void Many_reads_leak_no_handles()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var self = Process.GetCurrentProcess();
        var source = new WindowsProcesses();
        var key = Own(source.Read(true, default)).Key;
        source.ReadDetails(key, default);
        self.Refresh();
        int before = self.HandleCount;

        for (int i = 0; i < 200; i++)
        {
            // A new source opens every process again.
            (i % 20 == 0 ? new WindowsProcesses() : source).Read(i % 4 == 0, default);
            source.ReadDetails(key, default);
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        self.Refresh();
        // The runtime opens and closes some of its own, far fewer than one leak in each read would add.
        Assert.InRange(self.HandleCount - before, int.MinValue, 100);
    }
}
