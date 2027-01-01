using Cleanup.Core.Config;
using Shared.Core;

namespace Cleanup.Core.Categories;

/// <summary>Which time of an item the idle time is measured from.</summary>
public enum ClockMeasure
{
    /// <summary>The newest modification or change time of any entry in the item.</summary>
    AllTimes,

    /// <summary>The newest modification time of a file in the item. Folder times do not count, as git and tools touch them.</summary>
    FileWrites,

    /// <summary>The newest change time. A copy keeps the modification time of its source, so this is the time that counts for copied output.</summary>
    ChangeTimes,
}

/// <summary>
/// A kind of thing the cleanup can delete: its items, how they are found, and when one is safe. The categories are code; the configuration
/// only sets their parameters. One small class per category, which states its title and texts in plain words.
/// </summary>
public abstract class CleanupCategory
{
    /// <summary>The name in the configuration, which is also the id in the results.</summary>
    public abstract string Id { get; }

    /// <summary>The title shown in the tab.</summary>
    public abstract string Title { get; }

    /// <summary>Why it is safe to delete: the reason, in plain words.</summary>
    public abstract string Why { get; }

    /// <summary>What is lost or slower after deleting.</summary>
    public abstract string Cost { get; }

    /// <summary>Whether the items come back by themselves when they are needed again.</summary>
    public abstract bool Rebuildable { get; }

    /// <summary>The systems this category exists on. On any other system it is not scanned and not shown.</summary>
    public abstract IReadOnlyList<PlatformKind> Platforms { get; }

    /// <summary>Whether the category is on when the configuration does not say.</summary>
    public virtual bool DefaultEnabled => true;

    /// <summary>Whether the category's items are ticked when the tab opens.</summary>
    public virtual bool DefaultSelected => false;

    /// <summary>For items shown only to explain disk usage, the reason they can never be selected.</summary>
    internal virtual string? ProtectionReason => null;

    /// <summary>Whether the category takes the <c>idle</c> setting.</summary>
    public virtual bool TakesIdle => true;

    /// <summary>The idle time of an item: nothing in it changed for this long. Zero means only the time in the future is checked.</summary>
    public virtual TimeSpan DefaultIdle => TimeSpan.Zero;

    /// <summary>Whether the category takes the <c>largeIdle</c> and <c>largeSize</c> settings.</summary>
    public virtual bool TakesLargeIdle => false;

    /// <summary>The idle time of an item larger than <see cref="DefaultLargeSize"/>, when the category has one.</summary>
    public virtual TimeSpan DefaultLargeIdle => TimeSpan.Zero;

    /// <summary>The size in bytes from which <see cref="DefaultLargeIdle"/> applies.</summary>
    public virtual long DefaultLargeSize => 0;

    /// <summary>Which time of an item the idle time is measured from.</summary>
    public virtual ClockMeasure Clock => ClockMeasure.AllTimes;

    /// <summary>The folder patterns of the category when the configuration does not give any. They name only places every user has.</summary>
    public abstract IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment);

    /// <summary>
    /// Whether the category may look in this folder. A category whose items have no telling names of their own takes only folders with the
    /// expected name, so that a wrong <c>folders</c> setting cannot make it offer something else.
    /// </summary>
    internal virtual bool AcceptsFolder(string folder) => true;

    /// <summary>What <see cref="AcceptsFolder"/> expects, for the message about a folder that is not taken.</summary>
    internal virtual string ExpectedFolder => string.Empty;

    /// <summary>
    /// The message of the category about folders that keep it from seeing what is there, or null. The scan shows it with whatever the category
    /// found. Most categories treat a folder that cannot be listed as empty.
    /// </summary>
    /// <param name="patterns">The folders as configured or by default, whether they exist or not.</param>
    internal virtual string? FolderProblem(IReadOnlyList<string> patterns, CleanupEnvironment environment) => null;

    /// <summary>The paths that could be items in the existing folders. Nothing is checked here beyond finding them.</summary>
    internal abstract IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment);

    /// <summary>
    /// The category's own condition on an item: its name, its contents, the process it belongs to. It is checked once, when the item is found;
    /// the items are not checked again before they are deleted.
    /// </summary>
    internal abstract bool ConditionHolds(string path, CleanupEnvironment environment);

    /// <summary>The idle time that applies to an item. Most categories use the configured one.</summary>
    internal virtual TimeSpan IdleFor(string path, EffectiveCategory category, CleanupEnvironment environment) => category.Idle;
}
