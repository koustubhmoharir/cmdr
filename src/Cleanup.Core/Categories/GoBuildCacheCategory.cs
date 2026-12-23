using System.Text.RegularExpressions;
using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>The Go build cache: the entries <c>xx/&lt;hex&gt;-a</c> and <c>-d</c>. Big entries are old sooner, since they cost more to keep.</summary>
public sealed class GoBuildCacheCategory : CleanupCategory
{
    private static readonly Regex Bucket = new(@"^[0-9a-f]{2}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Entry = new(@"^[0-9a-f]+-[ad]\z", RegexOptions.CultureInvariant);

    public override string Id => "goBuildCache";

    public override string Title => "Go build cache";

    public override string Why => "Go keeps these entries only to reuse them, and builds again whatever it needs.";

    public override string Cost => "The next builds of unchanged code take longer.";

    public override bool Rebuildable => true;

    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Linux, PlatformKind.Windows];

    public override bool DefaultSelected => true;

    public override TimeSpan DefaultIdle => TimeSpan.FromDays(2);

    public override bool TakesLargeIdle => true;

    public override TimeSpan DefaultLargeIdle => TimeSpan.FromHours(4);

    public override long DefaultLargeSize => 20L * 1024 * 1024;

    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) =>
        [environment.GoCacheFolder ?? (environment.Platform.Kind == PlatformKind.Windows ? Path.Join(environment.LocalAppData, "go-build") : Path.Join(environment.Platform.HomeFolder, ".cache", "go-build"))];

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders
            .SelectMany(CategoryHelpers.Folders)
            .Where(bucket => Bucket.IsMatch(CategoryHelpers.NameOf(bucket)))
            .SelectMany(CategoryHelpers.Entries)
            .Where(entry => Entry.IsMatch(CategoryHelpers.NameOf(entry)));

    internal override bool ConditionHolds(string path, CleanupEnvironment environment) =>
        CategoryHelpers.IsFile(path)
        && Entry.IsMatch(CategoryHelpers.NameOf(path))
        && Bucket.IsMatch(CategoryHelpers.ParentNameOf(path));

    internal override TimeSpan IdleFor(string path, EffectiveCategory category, CleanupEnvironment environment)
    {
        long size = environment.Platform.Measure(path, null, CancellationToken.None).AllocatedBytes;
        return size > category.LargeSize ? category.LargeIdle : category.Idle;
    }
}
