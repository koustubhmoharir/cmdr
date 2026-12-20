using Cleanup.Core.Config;
using Cleanup.Core.Deletion;
using Cleanup.Core.Safety;
using Cleanup.Core.Scan;
using Shared.Core;

namespace Cleanup.Core.Tests;

public class WindowsPlatformTests
{
    [Fact]
    public void Swap_is_measured_but_never_selectable_even_when_configured_selected()
    {
        if (!OperatingSystem.IsWindows()) return;
        string root = Directory.CreateTempSubdirectory("cleanup-swap-").FullName;
        try
        {
            string temp = Directory.CreateDirectory(Path.Join(root, "temp")).FullName;
            var platform = new WindowsCleanupPlatform(Path.Join(root, "home"), temp);
            if (platform.RunsElevated) return;
            var environment = new CleanupEnvironment(platform, () => DateTime.UtcNow.AddDays(30), null, root, null)
            {
                GitCeiling = root,
            };
            string folder = Directory.CreateDirectory(Path.Join(temp, Guid.NewGuid().ToString())).FullName;
            string disk = Path.Join(folder, "swap.vhdx");
            File.WriteAllBytes(disk, new byte[8192]);
            File.WriteAllText(Path.Join(folder, "other.vhdx"), "");
            File.WriteAllText(Path.Join(temp, "swap.vhdx"), "");
            var settings = CleanupConfigLoader.Read(Path.Join(root, "cleanup.json"),
                """{"categories":{"windowsSwap":{"selected":true}}}""");
            CleanupScanResult scan = CleanupScan.Run(settings, environment, new CleanupProgress(), CancellationToken.None);
            CategoryResult result = scan.Categories.Single(c => c.Id == "windowsSwap");
            Assert.Empty(result.Items);
            RefusedItem item = Assert.Single(result.Refused);
            Assert.Equal(disk, item.Path);
            Assert.True(item.Size > 0);
            Assert.Equal(RefusalKind.Protected, item.Refusal.Kind);
            Assert.Null(item.OverrideItem);

            string work = Directory.CreateDirectory(Path.Join(temp, "go-build456")).FullName;
            File.WriteAllText(Path.Join(work, "SWAP.VHDX"), "fixture");
            var hidden = CleanupConfigLoader.Read(Path.Join(root, "cleanup.json"),
                """{"categories":{"windowsSwap":{"enabled":false}}}""");
            var rescan = CleanupScan.Run(hidden, environment, new CleanupProgress(), CancellationToken.None);
            var blocked = Assert.Single(rescan.Categories.Single(c => c.Id == "goBuildTemp").Refused);
            Assert.Equal(RefusalKind.Protected, blocked.Refusal.Kind);
            Assert.Null(blocked.OverrideItem);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Git_protects_tracked_files_even_when_the_folder_case_differs()
    {
        if (!OperatingSystem.IsWindows()) return;
        string root = Directory.CreateTempSubdirectory("cleanup-git-").FullName;
        try
        {
            CleanupWorld.Git(root, "init", "-q");
            File.WriteAllText(Path.Join(root, ".gitignore"), "TestResults/");
            string folder = Directory.CreateDirectory(Path.Join(root, "TestResults")).FullName;
            File.WriteAllText(Path.Join(folder, "result.txt"), "tracked");
            Assert.True(new GitState().Check(folder).Clean);
            CleanupWorld.Git(root, "add", "-f", "TestResults/result.txt");
            GitVerdict verdict = new GitState().Check(Path.Join(root, "testresults"));
            Assert.False(verdict.Clean);
            Assert.Contains("tracked", verdict.Text);
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(Path.Join(root, ".git", "objects"), "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Scan_checks_descendants_and_deletes_only_the_selected_fixture()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.IsType<WindowsCleanupPlatform>(CleanupPlatforms.ForThisSystem());
        string root = Directory.CreateTempSubdirectory("cleanup-scan-").FullName;
        try
        {
            string home = Directory.CreateDirectory(Path.Join(root, "home")).FullName;
            string temp = Directory.CreateDirectory(Path.Join(root, "temp")).FullName;
            var platform = new WindowsCleanupPlatform(home, temp);
            var environment = new CleanupEnvironment(platform, () => DateTime.UtcNow.AddDays(30), null, root, null)
            {
                GitCeiling = root,
            };
            CleanupScanResult Scan(CleanupSettings settings) =>
                CleanupScan.Run(settings, environment, new CleanupProgress(), CancellationToken.None);

            string folder = Directory.CreateDirectory(Path.Join(temp, "go-build123")).FullName;
            string child = Path.Join(folder, "work.o");
            File.WriteAllText(child, "working");
            string cache = Directory.CreateDirectory(Path.Join(environment.LocalAppData, "NuGet", "v3-cache")).FullName;
            string download = Path.Join(cache, "package.dat");
            File.WriteAllText(download, "cache");
            if (platform.RunsElevated)
            {
                Assert.Empty(Scan(CleanupSettings.Default).Categories);
                return;
            }

            Assert.True(platform.BelongsToCurrentUser(folder));
            Assert.True(platform.IsProcessRunning(Environment.ProcessId));
            using (File.Open(child, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                CleanupScanResult busy = Scan(CleanupSettings.Default);
                RefusedItem refusal = Assert.Single(busy.Categories.SelectMany(c => c.Refused));
                Assert.Equal(folder, refusal.Path);
                Assert.Equal(RefusalKind.InUse, refusal.Refusal.Kind);
                Assert.NotNull(refusal.OverrideItem);
                var excluded = new CleanupSettings([], [new ExcludedEntry(null, "WORK.O")], CleanupSettings.Default.Categories);
                RefusedItem protectedItem = Assert.Single(Scan(excluded).Categories.SelectMany(c => c.Refused));
                Assert.Equal(RefusalKind.Protected, protectedItem.Refusal.Kind);
                Assert.Null(protectedItem.OverrideItem);
            }

            CleanupScanResult scan = Scan(CleanupSettings.Default);
            Assert.Null(scan.Message);
            Assert.Equal("working", File.ReadAllText(child));
            Assert.Contains(scan.Categories.SelectMany(c => c.Items), item => item.Path == download);
            ScanItem item = Assert.Single(scan.Categories.Single(c => c.Id == "goBuildTemp").Items);
            Assert.Equal(folder, item.Path);
            Assert.Single(CleanupDeletion.Run([item], scan, [child], new FileJobProgress(), CancellationToken.None).Left);
            Assert.Single(CleanupDeletion.Run([item], scan, [], new FileJobProgress(), CancellationToken.None).Deleted);
            Assert.False(Directory.Exists(folder));
            Assert.Equal("cache", File.ReadAllText(download));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
