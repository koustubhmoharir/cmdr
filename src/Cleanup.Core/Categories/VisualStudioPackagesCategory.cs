using System.Text.RegularExpressions;
using Cleanup.Core.Config;
using static Cleanup.Core.Categories.CategoryHelpers;

namespace Cleanup.Core.Categories;

/// <summary>Downloaded Visual Studio setup packages in a recognized temporary package cache.</summary>
public sealed class VisualStudioPackagesCategory : CleanupCategory
{
    private static readonly Regex Parent = new(@"^[a-z0-9]{8}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Package = new(@"^(Microsoft\.|Win11SDK_).+\.[0-9a-fA-F]{20}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Diagnostics = new(@"^Microsoft\.DiagnosticsHub\..+\.[0-9a-fA-F]{20}\z", RegexOptions.CultureInvariant);
    private static readonly Regex VisualStudio = new(@"^Microsoft\.VisualStudio\..+\.[0-9a-fA-F]{20}\z", RegexOptions.CultureInvariant);
    private static readonly string[] Extensions = [".vsix", ".zip", ".msi"];

    public override string Id => "visualStudioPackages";
    public override string Title => "Visual Studio temporary packages";
    public override string Why => "These are downloaded setup packages in a Visual Studio temporary cache. Avoid cleaning during installation or updates.";
    public override string Cost => "Visual Studio setup may need to download the packages again.";
    public override bool Rebuildable => true;
    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Windows];
    public override TimeSpan DefaultIdle => TimeSpan.FromDays(7);
    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) => [environment.Platform.TempFolder];

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        environment.Platform.Kind != PlatformKind.Windows ? [] : folders.Where(folder => CleanupPaths.Same(folder, environment.Platform.TempFolder) && PlainDirectory(folder))
            .SelectMany(CategoryHelpers.Folders).Where(path => Parent.IsMatch(Path.GetFileName(path)))
            .SelectMany(parent => HasSignatures(parent) ? CategoryHelpers.Folders(parent).Where(IsPackage) : []);

    internal override bool ConditionHolds(string path, CleanupEnvironment environment)
    {
        string? parent = Path.GetDirectoryName(path);
        string? temp = parent is null ? null : Path.GetDirectoryName(parent);
        if (environment.Platform.Kind != PlatformKind.Windows || parent is null || temp is null ||
            !CleanupPaths.Same(temp, environment.Platform.TempFolder) || !PlainDirectory(temp) || !PlainDirectory(parent) ||
            !Parent.IsMatch(Path.GetFileName(parent)))
            return false;

        return HasSignatures(parent) && IsPackage(path);
    }

    private static bool HasSignatures(string parent)
    {
        int diagnostics = 0, studio = 0;
        foreach (string sibling in CategoryHelpers.Entries(parent))
        {
            string name = Path.GetFileName(sibling);
            if (diagnostics < 2 && Diagnostics.IsMatch(name) && PlainDirectory(sibling)) diagnostics++;
            if (studio < 2 && VisualStudio.IsMatch(name) && PlainDirectory(sibling)) studio++;
            if (diagnostics == 2 && studio == 2) return true;
        }

        return false;
    }

    private static bool IsPackage(string path)
    {
        string name = Path.GetFileName(path);
        if (!PlainDirectory(path) || !Package.IsMatch(name)) return false;
        string[] entries = CategoryHelpers.Entries(path).ToArray();
        if (name.StartsWith("Microsoft.", StringComparison.Ordinal))
            return entries.Length > 0 && entries.All(entry => PlainFile(entry) && Extensions.Contains(Path.GetExtension(entry), StringComparer.OrdinalIgnoreCase));
        return PlainFile(Path.Join(path, "WinSdkInstaller.exe")) && PlainFile(Path.Join(path, "winsdksetup.exe")) &&
            PlainDirectory(Path.Join(path, "Installers")) && entries.All(entry =>
                (PlainFile(entry) && new[] { "WinSdkInstaller.exe", "winsdksetup.exe" }.Contains(Path.GetFileName(entry), StringComparer.OrdinalIgnoreCase)) ||
                (PlainDirectory(entry) && new[] { "Installers", "Redistributable" }.Contains(Path.GetFileName(entry), StringComparer.OrdinalIgnoreCase)));
    }
}
