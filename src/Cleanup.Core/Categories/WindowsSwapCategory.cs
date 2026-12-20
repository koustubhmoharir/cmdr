using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>Account for virtual machine swap without offering a virtual disk for deletion.</summary>
public sealed class WindowsSwapCategory : CleanupCategory
{
    public override string Id => "windowsSwap";
    public override string Title => "Virtual machine swap disks";
    public override string Why => "A virtual machine manages this swap disk. Cleanup cannot remove it.";
    public override string Cost => "Removing a live virtual disk can disrupt its virtual machine.";
    public override bool Rebuildable => true;
    public override bool TakesIdle => false;
    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Windows];
    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) => [environment.Platform.TempFolder];

    internal override string ProtectionReason => Why;

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.Where(folder => CleanupPaths.Same(folder, environment.Platform.TempFolder))
            .SelectMany(CategoryHelpers.Folders)
            .Where(folder => Guid.TryParseExact(Path.GetFileName(folder), "D", out _))
            .Select(folder => Path.Join(folder, "swap.vhdx"))
            .Where(CategoryHelpers.PlainFile);

    internal override bool ConditionHolds(string path, CleanupEnvironment environment) =>
        Path.GetDirectoryName(path) is { } folder &&
        Path.GetDirectoryName(folder) is { } parent && CleanupPaths.Same(parent, environment.Platform.TempFolder) &&
        Guid.TryParseExact(Path.GetFileName(folder), "D", out _) && CategoryHelpers.IsFolder(folder) &&
        Path.GetFileName(path).Equals("swap.vhdx", StringComparison.OrdinalIgnoreCase) && CategoryHelpers.PlainFile(path);
}
