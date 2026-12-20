using Cleanup.Core.Categories;
using Cleanup.Core.Config;

namespace Cleanup.Core.Tests;

public class WindowsDiagnosticLogsTests
{
    [Fact]
    public void Defaults_describe_diagnostic_logs()
    {
        CleanupEnvironment environment = EnvironmentFor(Path.GetFullPath("logs-test"));
        var category = new WindowsDiagnosticLogsCategory();
        Assert.Equal("windowsDiagnosticLogs", category.Id);
        Assert.Equal([PlatformKind.Windows], category.Platforms);
        Assert.True(category.DefaultEnabled);
        Assert.False(category.DefaultSelected);
        Assert.False(category.Rebuildable);
        Assert.Equal(TimeSpan.FromDays(7), category.DefaultIdle);
        Assert.Equal([Path.Join(environment.Platform.TempFolder, "Diagnostics", "EXCEL"),
            Path.Join(environment.Platform.TempFolder, "DiagOutputDir", "RdClientAutoTrace")], category.DefaultFolders(environment));
    }

    [Fact]
    public void Finds_only_observed_names_in_their_exact_folders()
    {
        string root = Directory.CreateTempSubdirectory("cleanup-diag-test-").FullName;
        try
        {
            CleanupEnvironment environment = EnvironmentFor(root);
            var category = new WindowsDiagnosticLogsCategory();
            IReadOnlyList<string> folders = category.DefaultFolders(environment);
            foreach (string folder in folders) Directory.CreateDirectory(folder);
            string excelName = "Primary1796943835830185300_EC3572B4-75FD-4CDB-A8A3-C438CD0B960D.log";
            string remoteName = "MSRDCEventProcessor-18584_0.etl";
            string traceName = "RdClientAutoTrace-WppAutoTrace-20261215-161442-883-24080.etl";
            string excel = Touch(folders[0], excelName);
            string remote = Touch(folders[1], remoteName);
            string trace = Touch(folders[1], traceName);
            foreach (string name in new[] { "other.log", "Primary179694383583018530_EC3572B4-75FD-4CDB-A8A3-C438CD0B960D.log", "Primary1796943835830185300_EC3572B4-75FD-4CDB-A8A3-C438CD0B960D.log.bak", remoteName })
                Touch(folders[0], name);
            foreach (string name in new[] { "other.etl", "MSRDCEventProcessor-18584.etl", "RdClientAutoTrace-WppAutoTrace-20261215-161442-88-24080.etl", excelName })
                Touch(folders[1], name);
            string other = Directory.CreateDirectory(Path.Join(root, "other")).FullName;
            string wrong = Touch(other, excelName);
            string nested = Directory.CreateDirectory(Path.Join(folders[0], "Additional")).FullName;
            Touch(nested, excelName);
            Assert.Equal(new[] { excel, remote, trace }.Order(), category.Candidates([.. folders, other, nested], environment).Order());
            Assert.False(category.ConditionHolds(wrong, environment));
            var nonWindows = new CleanupEnvironment(new UnsupportedCleanupPlatform(PlatformKind.Linux, Path.Join(root, "home"), environment.Platform.TempFolder), () => DateTime.UtcNow, null, root, null);
            Assert.False(category.ConditionHolds(excel, nonWindows));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string Touch(string folder, string name)
    {
        string path = Path.Join(folder, name);
        File.WriteAllText(path, "");
        return path;
    }

    private static CleanupEnvironment EnvironmentFor(string root) =>
        new(new UnsupportedCleanupPlatform(PlatformKind.Windows, Path.Join(root, "home"), Path.Join(root, "temp")),
            () => DateTime.UtcNow, null, root, null);
}
