using System.Text.RegularExpressions;
using Cleanup.Core.Config;
using static Cleanup.Core.Categories.CategoryHelpers;

namespace Cleanup.Core.Categories;

/// <summary>Diagnostic logs left by Excel and Remote Desktop in temporary folders.</summary>
public sealed class WindowsDiagnosticLogsCategory : CleanupCategory
{
    private static readonly Regex ExcelName = new(@"^Primary[0-9]{19}_[0-9A-F]{8}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{12}\.log\z", RegexOptions.CultureInvariant);
    private static readonly Regex RemoteName = new(@"^(?:MSRDCEventProcessor-[0-9]+_[0-9]+|RdClientAutoTrace-WppAutoTrace-[0-9]{8}-[0-9]{6}-[0-9]{3}-[0-9]+)\.etl\z", RegexOptions.CultureInvariant);

    public override string Id => "windowsDiagnosticLogs";
    public override string Title => "Windows diagnostic logs";
    public override string Why => "Old Excel and Remote Desktop diagnostic logs can be removed when they are no longer needed for troubleshooting.";
    public override string Cost => "The diagnostic information in these logs will be lost.";
    public override bool Rebuildable => false;
    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Windows];
    public override TimeSpan DefaultIdle => TimeSpan.FromDays(7);
    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) =>
        [Path.Join(environment.Platform.TempFolder, "Diagnostics", "EXCEL"), Path.Join(environment.Platform.TempFolder, "DiagOutputDir", "RdClientAutoTrace")];

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.Where(folder => ValidFolder(folder, environment))
            .SelectMany(CategoryHelpers.Entries)
            .Where(path => ConditionHolds(path, environment));

    internal override bool ConditionHolds(string path, CleanupEnvironment environment)
    {
        string? parent = Path.GetDirectoryName(path);
        if (parent is null || !ValidFolder(parent, environment) || !PlainFile(path))
            return false;

        IReadOnlyList<string> folders = DefaultFolders(environment);
        return (CleanupPaths.Same(parent, folders[0]) && ExcelName.IsMatch(Path.GetFileName(path))) ||
            (CleanupPaths.Same(parent, folders[1]) && RemoteName.IsMatch(Path.GetFileName(path)));
    }

    private bool ValidFolder(string folder, CleanupEnvironment environment)
    {
        if (environment.Platform.Kind != PlatformKind.Windows)
            return false;
        IReadOnlyList<string> expected = DefaultFolders(environment);
        string? intermediate = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder));
        return (CleanupPaths.Same(folder, expected[0]) || CleanupPaths.Same(folder, expected[1])) && intermediate is not null &&
            PlainDirectory(environment.Platform.TempFolder) && PlainDirectory(intermediate) && PlainDirectory(folder);
    }
}
