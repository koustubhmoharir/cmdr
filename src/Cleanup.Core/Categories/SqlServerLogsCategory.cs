using Cleanup.Core.Config;
using Shared.Core;

namespace Cleanup.Core.Categories;

/// <summary>Account for SQL Server transaction logs without offering a log file for deletion.</summary>
public sealed class SqlServerLogsCategory : CleanupCategory
{
    private const string Extension = ".ldf";

    public override string Id => "sqlServerLogs";
    public override string Title => "SQL Server transaction logs";
    public override string Why =>
        "SQL Server manages this file. Never delete it. To shrink it, run dbx, open Transaction logs (Alt+T) and press F5.";
    public override string Cost => "Deleting a transaction log can damage its database.";
    public override bool Rebuildable => true;
    public override bool TakesIdle => false;
    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Windows, PlatformKind.Linux];

    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment)
    {
        ICleanupPlatform platform = environment.Platform;
        if (platform.Kind != PlatformKind.Windows)
        {
            return ["/var/opt/mssql/data"];
        }

        var folders = new List<string>();
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolderOption.DoNotVerify);
        if (Path.IsPathFullyQualified(programFiles))
        {
            folders.Add(Path.Join(programFiles, "Microsoft SQL Server", "*", "MSSQL", "DATA"));
        }

        // LocalDB makes its databases in the home folder.
        folders.Add(platform.HomeFolder);
        folders.Add(Path.Join(environment.LocalAppData, "Microsoft", "Microsoft SQL Server Local DB", "Instances", "*"));
        folders.AddRange(platform.SqlServerFolders);
        return folders;
    }

    internal override string ProtectionReason => Why;

    /// <summary>SQL Server's folders are closed to ordinary users, and an unlistable folder would look like an empty one.</summary>
    internal override string? FolderProblem(IReadOnlyList<string> patterns, CleanupEnvironment environment)
    {
        if (patterns.SelectMany(FolderPatterns.Unlistable).FirstOrDefault() is not { } folder)
        {
            return null;
        }

        string message = $"{folder} cannot be read.";
        if (environment.Platform.RunsElevated)
        {
            return message;
        }

        string rights = environment.Platform.Kind == PlatformKind.Windows ? "as administrator" : "as root";
        // The advice comes first, as a long path would push it off the line.
        return $"Run smgr {rights} to see the log sizes: {message}";
    }

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.SelectMany(CategoryHelpers.Entries).Where(IsLogName).Where(CategoryHelpers.PlainFile);

    internal override bool ConditionHolds(string path, CleanupEnvironment environment) =>
        IsLogName(path) && CategoryHelpers.PlainFile(path);

    /// <summary>Whether the name is that of a transaction log file, on any letter case.</summary>
    internal static bool IsLogName(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
}
