using System.Text.RegularExpressions;
using Cleanup.Core.Categories;
using Cleanup.Core.Config;
using Shared.Core;

namespace Cleanup.Core.Safety;

/// <summary>
/// The places the guard checks an item against, worked out from the configuration and the environment: the folders the cleanup may empty,
/// the excluded paths and names, the folders of the categories, and the places that are never deleted. All paths are physical, since the guard
/// compares them with the physical path of the item. A scan works them out once.
/// </summary>
internal sealed record CleanupLocations(
    IReadOnlyList<string> Allowed,
    IReadOnlyList<string> ExcludedPaths,
    IReadOnlyList<string> ExcludedNames,
    IReadOnlyList<string> CategoryFolders,
    string Home,
    string? ConfigPath,
    string CurrentFolder)
{
    /// <summary>The locations that hold for this configuration on this system.</summary>
    public static CleanupLocations For(CleanupSettings settings, CleanupEnvironment environment)
    {
        ICleanupPlatform platform = environment.Platform;
        string home = platform.HomeFolder;

        // The built-in ones are the temporary folder and the caches of the home folder: places every user has.
        var allowed = new List<string> { platform.TempFolder };
        if (platform.Kind == PlatformKind.Windows)
        {
            allowed.Add(Path.Join(environment.LocalAppData, "go-build"));
            allowed.Add(Path.Join(environment.LocalAppData, "npm-cache"));
            allowed.Add(Path.Join(environment.LocalAppData, "NuGet", "v3-cache"));
        }
        else
        {
            allowed.Add(Path.Join(home, ".cache"));
            allowed.Add(Path.Join(home, ".npm"));
            allowed.Add(Path.Join(home, ".local", "share", "NuGet"));
            allowed.Add(Path.Join(home, ".net"));
        }
        if (environment.GoCacheFolder is not null)
        {
            allowed.Add(environment.GoCacheFolder);
        }

        allowed.AddRange(settings.Allowed.Select(path => path.On(platform.Kind, home)).OfType<string>());

        var excludedPaths = new List<string>();
        var excludedNames = new List<string>();
        // Also protect a containing folder in another category, even when swap reporting is disabled.
        if (platform.Kind == PlatformKind.Windows) excludedNames.Add("swap.vhdx");
        foreach (ExcludedEntry entry in settings.Excluded)
        {
            if (entry.Path is not null)
            {
                string? full = entry.Path.On(platform.Kind, home);
                if (full is not null)
                {
                    excludedPaths.Add(full);
                }
            }
            else if (entry.Name is not null)
            {
                excludedNames.Add(entry.Name);
            }
        }

        List<string> categoryFolders = CleanupCategories.All
            .Where(category => category.Platforms.Contains(platform.Kind))
            .SelectMany(category => settings.Resolve(category, environment).Folders)
            .ToList();

        return new CleanupLocations(
            allowed.Select(Physical).OfType<string>().ToList(),
            WithPhysical(excludedPaths),
            excludedNames,
            WithPhysical(categoryFolders),
            Physical(home) ?? home,
            environment.ConfigPath is { } config ? Physical(config) ?? config : null,
            Physical(environment.CurrentFolder) ?? environment.CurrentFolder);
    }

    /// <summary>The physical path, or null when it cannot be resolved: an allowed folder then allows nothing.</summary>
    private static string? Physical(string path)
    {
        try
        {
            return PhysicalPath.Resolve(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Paths that protect: as given and as they resolve, so that one that cannot be resolved still protects.</summary>
    private static List<string> WithPhysical(IEnumerable<string> paths) =>
        paths.SelectMany(path => new[] { path, Physical(path) ?? path }).Distinct(PathComparison.Comparer).ToList();

    /// <summary>Whether the path, or a folder above it, has an excluded name.</summary>
    public bool IsBelowExcludedName(string path) =>
        path.Split(Path.DirectorySeparatorChar).Any(name => name.Length > 0 && NameIsExcluded(name));

    /// <summary>Whether a name matches one of the excluded name patterns, whose <c>*</c> and <c>?</c> stand for characters of the name.</summary>
    public bool NameIsExcluded(string name) =>
        // SQL Server's logs are never deleted by any category, whatever the letter case, also when their category is disabled.
        SqlServerLogsCategory.IsLogName(name) || ExcludedNames.Any(pattern => FolderPatterns.NameMatches(name, pattern));
}
