using System.Text.RegularExpressions;
using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>
/// Test results, coverage reports, watch logs and leftover debugger binaries in the repositories. The folders hold no default: the configuration
/// names the projects. The walk stops six levels down and does not enter folders that hold dependencies or git data. Git ignoring the item is
/// checked by the guard.
/// </summary>
public sealed class TestOutputCategory : CleanupCategory
{
    private const int MaxDepth = 6;

    private static readonly Regex OutputFolder = new(@"^(TestResults|test-results|playwright-report|coverage)\z", RegexOptions.CultureInvariant);
    private static readonly Regex DebugBinary = new(@"^__debug_bin[0-9]+(\.exe)?\z", RegexOptions.CultureInvariant);
    private static readonly Regex Log = new(@"^.+\.log\z", RegexOptions.CultureInvariant);
    private static readonly string LazygitResults = Path.Join("lazygitk", "test", "_results");
    private static readonly HashSet<string> NotEntered = new(Shared.Core.PathComparison.Comparer) { ".git", "node_modules", "artifacts", "NativeDeps" };

    public override string Id => "testOutput";

    public override string Title => "Test output and logs";

    public override string Why => "Test results, coverage and logs that git ignores, and that have not changed for three days.";

    public override string Cost => "Old results are gone; the tests write them again when they run.";

    public override bool Rebuildable => true;

    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Linux, PlatformKind.Windows];

    public override bool DefaultSelected => true;

    public override TimeSpan DefaultIdle => TimeSpan.FromDays(3);

    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) => [];

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.SelectMany(folder => Walk(folder, depth: 1));

    internal override bool ConditionHolds(string path, CleanupEnvironment environment) =>
        Path.Exists(path) && IsItem(path, CategoryHelpers.IsFolder(path));

    /// <summary>The entries of a folder at one depth, and the items below them. An item is not entered.</summary>
    private static IEnumerable<string> Walk(string folder, int depth)
    {
        foreach (string entry in CategoryHelpers.Entries(folder))
        {
            bool isFolder = CategoryHelpers.IsFolder(entry);
            if (IsItem(entry, isFolder))
            {
                yield return entry;
                continue;
            }

            if (isFolder && depth < MaxDepth && !NotEntered.Contains(CategoryHelpers.NameOf(entry)))
            {
                foreach (string below in Walk(entry, depth + 1))
                {
                    yield return below;
                }
            }
        }
    }

    private static bool IsItem(string path, bool isFolder)
    {
        string name = CategoryHelpers.NameOf(path);
        if (isFolder)
        {
            return OutputFolder.IsMatch(name) || IsLazygitResult(path);
        }

        return DebugBinary.IsMatch(name)
            || (Log.IsMatch(name) && IsInTreesheet(path))
            || IsLazygitResult(path);
    }

    /// <summary>Whether a folder named <c>.treesheet</c> holds the path, at any depth.</summary>
    private static bool IsInTreesheet(string path) =>
        (Path.GetDirectoryName(path) ?? string.Empty).Split(Path.DirectorySeparatorChar).Contains(".treesheet");

    /// <summary>Anything directly in <c>lazygitk/test/_results</c>.</summary>
    private static bool IsLazygitResult(string path)
    {
        string? parent = Path.GetDirectoryName(path);
        return parent is not null
            && (parent.EndsWith(LazygitResults, StringComparison.Ordinal) && (parent.Length == LazygitResults.Length
                || parent[^(LazygitResults.Length + 1)] == Path.DirectorySeparatorChar));
    }
}
