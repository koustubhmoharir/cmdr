using System.Runtime.InteropServices;
using Cleanup.Core;
using Shared.Core;

namespace Cleanup.Core.Tests;

public class WindowsTreeUsageTests
{
    [SkippableFact]
    public void Measures_files_identity_times_and_callback()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var fixture = new Fixture();
        string file = Path.Combine(fixture.Root, "file");
        File.WriteAllBytes(file, new byte[8192]);
        var seen = new List<string>();
        TreeUsageReport report = WindowsTreeUsage.Measure(fixture.Root, p => { seen.Add(p); return true; }, CancellationToken.None);
        Assert.Equal(TreeKind.Folder, report.Kind);
        Assert.Equal(2, report.EntryCount);
        Assert.True(report.AllocatedBytes > 0);
        Assert.NotNull(report.NewestWriteUtc);
        Assert.NotNull(report.NewestFileWriteUtc);
        Assert.NotNull(report.NewestChangeUtc);
        Assert.Equal(WindowsTreeUsage.DeviceOf(file), report.Device);
        Assert.Equal(FileIdentity.TryGet(file), WindowsTreeUsage.Measure(file, null, CancellationToken.None).Identity);
        Assert.Equal(fixture.Root, seen[0]);
        Assert.False(report.Unreadable);
    }

    [SkippableFact]
    public void Counts_all_hard_links_once_and_excludes_external_link_allocation()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var fixture = new Fixture();
        string folder = Path.Combine(fixture.Root, "inside");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "file");
        string link = Path.Combine(fixture.Root, "link");
        File.WriteAllBytes(file, new byte[8192]);
        long allocation = WindowsTreeUsage.Measure(file, null, CancellationToken.None).AllocatedBytes;
        Assert.True(CreateHardLink(link, file, IntPtr.Zero));
        long fileAllocation = WindowsTreeUsage.Measure(file, null, CancellationToken.None).AllocatedBytes;
        Assert.Equal(0, fileAllocation);
        TreeUsageReport inside = WindowsTreeUsage.Measure(folder, null, CancellationToken.None);
        TreeUsageReport whole = WindowsTreeUsage.Measure(fixture.Root, null, CancellationToken.None);
        Assert.Equal(2, inside.EntryCount);
        Assert.Equal(allocation + inside.AllocatedBytes, whole.AllocatedBytes);
        Assert.Equal(4, whole.EntryCount);
    }

    [SkippableFact]
    public void Refuses_reparse_point_without_visiting_target()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var fixture = new Fixture();
        string target = Path.Combine(fixture.Root, "target");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "child"), "data");
        string link = Path.Combine(fixture.Root, "junction");
        // A junction needs no symbolic-link privilege. Both paths are inside the fixture.
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            WorkingDirectory = fixture.Root,
            Arguments = "/d /c mklink /J junction target",
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var process = System.Diagnostics.Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        TreeUsageReport report = WindowsTreeUsage.Measure(link, null, CancellationToken.None);
        Directory.Delete(link);
        Assert.Equal(TreeKind.Link, report.Kind);
        Assert.True(report.Unreadable);
        Assert.Equal(1, report.EntryCount);
    }

    [SkippableFact]
    public void Stops_and_cancels_and_reports_missing()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var fixture = new Fixture();
        File.WriteAllText(Path.Combine(fixture.Root, "file"), "x");
        TreeUsageReport stopped = WindowsTreeUsage.Measure(fixture.Root, _ => false, CancellationToken.None);
        Assert.True(stopped.Stopped);
        Assert.Equal(1, stopped.EntryCount);
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => WindowsTreeUsage.Measure(fixture.Root, null, source.Token));
        string missing = Path.Combine(fixture.Root, "missing");
        Assert.Equal(TreeKind.Missing, WindowsTreeUsage.Measure(missing, null, CancellationToken.None).Kind);
        Assert.Null(WindowsTreeUsage.DeviceOf(missing));
        Assert.Equal(InUseAnswer.Unknown, WindowsTreeUsage.CheckUse(missing));
    }

    [SkippableFact]
    public void Exclusive_delete_probe_reports_sharing_violation()
    {
        Skip.IfNot(OperatingSystem.IsWindows());
        using var fixture = new Fixture();
        string file = Path.Combine(fixture.Root, "file");
        File.WriteAllText(file, "x");
        Assert.Equal(InUseAnswer.No, WindowsTreeUsage.CheckUse(file));
        using var open = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Assert.Equal(InUseAnswer.Yes, WindowsTreeUsage.CheckUse(file));
    }

    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "cmdr-windows-tree-test-" + Guid.NewGuid().ToString("N"));
        public Fixture() => Directory.CreateDirectory(Root);
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newName, string existingName, IntPtr security);
}
