using System.Text.RegularExpressions;
using Cleanup.Core.Config;
using static Cleanup.Core.Categories.CategoryHelpers;

namespace Cleanup.Core.Categories;

/// <summary>Specific installer downloads left in the Windows temporary folder.</summary>
public sealed class WindowsInstallerDownloadsCategory : CleanupCategory
{
    private static readonly Regex CodeName = new(@"^CodeSetup-stable-[0-9a-fA-F]{40}\.exe\z", RegexOptions.CultureInvariant);
    private static readonly string[] SetupFiles = ["BootstrapperInformation.json", "vs_installer.opc", "vs_setup_bootstrapper.exe"];
    public override string Id => "windowsInstallerDownloads";
    public override string Title => "Windows installer downloads";
    public override string Why => "These are Visual Studio and VS Code installer downloads in the temporary folder. Avoid cleaning during installation or updates.";
    public override string Cost => "The installer may need to download these files again.";
    public override bool Rebuildable => true;
    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Windows];
    public override TimeSpan DefaultIdle => TimeSpan.FromDays(7);
    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) => [environment.Platform.TempFolder];

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.Where(folder => CleanupPaths.Same(folder, environment.Platform.TempFolder) && PlainDirectory(folder))
            .SelectMany(folder => SetupCandidates(folder).Concat(CodeCandidates(folder)))
            .Where(path => ConditionHolds(path, environment));

    private static IEnumerable<string> SetupCandidates(string temp)
    {
        string vs = Path.Join(temp, "VS");
        string setup = Path.Join(vs, "Setup");
        if (!PlainDirectory(vs) || !PlainDirectory(setup)) return [];
        return CategoryHelpers.Folders(setup).SelectMany(folder => SetupFiles.Select(name => Path.Join(folder, name)));
    }

    private static IEnumerable<string> CodeCandidates(string temp)
    {
        string folder = Path.Join(temp, "vscode-stable-system-x64");
        return PlainDirectory(folder) ? CategoryHelpers.Entries(folder) : [];
    }

    internal override bool ConditionHolds(string path, CleanupEnvironment environment)
    {
        if (environment.Platform.Kind != PlatformKind.Windows || !PlainFile(path)) return false;
        string temp = environment.Platform.TempFolder;
        if (!PlainDirectory(temp)) return false;
        string? parent = Path.GetDirectoryName(path);
        if (parent is null || !PlainDirectory(parent)) return false;
        string code = Path.Join(temp, "vscode-stable-system-x64");
        if (CleanupPaths.Same(parent, code))
            return CodeName.IsMatch(Path.GetFileName(path)) && PlainFile(Path.Join(parent, "update-metadata.json"));
        string vs = Path.Join(temp, "VS");
        string setup = Path.Join(vs, "Setup");
        string? grandparent = Path.GetDirectoryName(parent);
        return grandparent is not null && CleanupPaths.Same(grandparent, setup) && PlainDirectory(vs) && PlainDirectory(setup) &&
            Guid.TryParseExact(Path.GetFileName(parent), "D", out _) && SetupFiles.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase) &&
            SetupFiles.All(name => PlainFile(Path.Join(parent, name)));
    }
}
