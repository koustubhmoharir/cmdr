using Cleanup.Core.Categories;

namespace Cleanup.Core.Config;

/// <summary>An excluded entry: a path (on this system) or a name that protects every entry of that name.</summary>
/// <param name="Path">The excluded path, or null for a name.</param>
/// <param name="Name">The name, which may hold <c>*</c> and <c>?</c>, or null for a path.</param>
public sealed record ExcludedEntry(ConfiguredPath? Path, string? Name);

/// <summary>What the configuration says about one category. A null member means the category's default.</summary>
public sealed record CategorySettings(
    bool? Enabled,
    bool? Selected,
    IReadOnlyList<ConfiguredPath>? Folders,
    TimeSpan? Idle,
    TimeSpan? LargeIdle,
    long? LargeSize)
{
    /// <summary>The settings of a category that the configuration does not mention.</summary>
    public static CategorySettings None { get; } = new(null, null, null, null, null, null);
}

/// <summary>
/// The validated, immutable configuration. <see cref="Default"/> is the configuration of a system without a file: every parameter has its
/// default, and the categories name only places that every user has.
/// </summary>
public sealed class CleanupSettings
{
    public CleanupSettings(
        IReadOnlyList<ConfiguredPath> allowed,
        IReadOnlyList<ExcludedEntry> excluded,
        IReadOnlyDictionary<string, CategorySettings> categories)
    {
        Allowed = allowed;
        Excluded = excluded;
        Categories = categories;
    }

    /// <summary>The configuration without a file.</summary>
    public static CleanupSettings Default { get; } =
        new([], [], new Dictionary<string, CategorySettings>());

    /// <summary>The folders whose contents may be deleted, besides the built-in ones.</summary>
    public IReadOnlyList<ConfiguredPath> Allowed { get; }

    /// <summary>The paths and names that are never deleted.</summary>
    public IReadOnlyList<ExcludedEntry> Excluded { get; }

    /// <summary>The settings of the categories that the configuration mentions, by category id.</summary>
    public IReadOnlyDictionary<string, CategorySettings> Categories { get; }

    /// <summary>The category's settings with the defaults filled in, and its folders found on this system.</summary>
    internal EffectiveCategory Resolve(CleanupCategory category, CleanupEnvironment environment)
    {
        CategorySettings given = Categories.TryGetValue(category.Id, out CategorySettings? found) ? found : CategorySettings.None;
        PlatformKind platform = environment.Platform.Kind;
        string home = environment.Platform.HomeFolder;

        IReadOnlyList<string> patterns = given.Folders is null
            ? category.DefaultFolders(environment)
            : given.Folders.Select(folder => folder.On(platform, home)).OfType<string>().ToList();

        return new EffectiveCategory(
            category,
            given.Enabled ?? category.DefaultEnabled,
            given.Selected ?? category.DefaultSelected,
            patterns,
            FolderPatterns.Existing(patterns),
            given.Idle ?? category.DefaultIdle,
            given.LargeIdle ?? category.DefaultLargeIdle,
            given.LargeSize ?? category.DefaultLargeSize);
    }
}

/// <summary>A category with its settings resolved: the folders it looks in, found on this system.</summary>
/// <param name="Patterns">The folders as configured or by default, with <c>*</c> where a folder name is a pattern.</param>
/// <param name="Folders">The existing folders that <paramref name="Patterns"/> match.</param>
internal sealed record EffectiveCategory(
    CleanupCategory Category,
    bool Enabled,
    bool Selected,
    IReadOnlyList<string> Patterns,
    IReadOnlyList<string> Folders,
    TimeSpan Idle,
    TimeSpan LargeIdle,
    long LargeSize);
