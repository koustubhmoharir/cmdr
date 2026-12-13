using Shared.Core;
using Shared.Core.Tests.Config;

namespace Shared.Core.Tests.Files;

/// <summary>Searching below a folder: matching, the walk order, links, unreadable folders, laziness, cancellation and limits.</summary>
public class FolderSearchTests
{
    [Fact]
    public void Match_IgnoresCase_AndNeedsATermInTheName()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("a"));
        File.WriteAllText(dir.File(Path.Combine("a", "Report.TXT")), "x");
        File.WriteAllText(dir.File("notes.md"), "x");

        FolderEntry result = Assert.Single(FolderSearch.Find(dir.Path, "REPORT"));

        Assert.Equal("Report.TXT", result.Name);
    }

    [Fact]
    public void Terms_AreAllRequiredInThePath_AndOneInTheName()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File(Path.Combine("alpha", "docs")));
        Directory.CreateDirectory(dir.File(Path.Combine("beta", "docs")));
        File.WriteAllText(dir.File(Path.Combine("alpha", "docs", "readme.md")), "x");
        File.WriteAllText(dir.File(Path.Combine("beta", "docs", "readme.md")), "x");
        File.WriteAllText(dir.File(Path.Combine("alpha", "docs", "other.md")), "x");

        // "alpha" is only in the path, "read" is in the name. Extra spaces are ignored.
        List<FolderEntry> results = FolderSearch.Find(dir.Path, "  alpha   read ").ToList();

        FolderEntry result = Assert.Single(results);
        Assert.Equal(dir.File(Path.Combine("alpha", "docs", "readme.md")), result.FullPath);
    }

    [Fact]
    public void NoTerms_GivesNoResults()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "x");

        Assert.Empty(FolderSearch.Find(dir.Path, "   "));
        Assert.Empty(FolderSearch.Find(dir.Path, ""));
    }

    [Fact]
    public void HiddenEntries_AreFound()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File(".secret-notes.txt"), "x");

        FolderEntry result = Assert.Single(FolderSearch.Find(dir.Path, "secret"));

        Assert.Equal(".secret-notes.txt", result.Name);
    }

    [Fact]
    public void Results_ComeBeforeTheirDescendants_AndDescendantsStayTogether()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File(Path.Combine("m1", "m1b")));
        Directory.CreateDirectory(dir.File(Path.Combine("m2")));
        File.WriteAllText(dir.File(Path.Combine("m1", "m1a.txt")), "x");
        File.WriteAllText(dir.File(Path.Combine("m1", "m1b", "m1bb.txt")), "x");
        File.WriteAllText(dir.File(Path.Combine("m2", "m2a.txt")), "x");

        List<FolderEntry> results = FolderSearch.Find(dir.Path, "m").ToList();

        Assert.Equal(6, results.Count);
        for (int i = 0; i < results.Count; i++)
        {
            if (!results[i].IsFolder)
            {
                continue;
            }

            string prefix = results[i].FullPath + Path.DirectorySeparatorChar;
            int descendants = results.Count(r => r.FullPath.StartsWith(prefix, StringComparison.Ordinal));
            Assert.True(i + descendants < results.Count, "a folder's descendants must follow it");
            for (int k = 1; k <= descendants; k++)
            {
                Assert.True(results[i + k].FullPath.StartsWith(prefix, StringComparison.Ordinal), "descendants must follow their folder directly");
            }
        }
    }

    [Fact]
    public void Filter_DecidesWhichMatchesAreReturned_ButNotWhichFoldersAreWalked()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File(Path.Combine("x", "y")));
        File.WriteAllText(dir.File(Path.Combine("x", "x.txt")), "x");
        File.WriteAllText(dir.File(Path.Combine("x", "y", "xy.txt")), "x");

        // The folder "x" matches and "y" does not. Both are rejected by the filter, yet the files below them are found.
        List<string> names = FolderSearch.Find(dir.Path, "x", filter: e => !e.IsFolder).Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();

        Assert.Equal(["x.txt", "xy.txt"], names);
    }

    [Fact]
    public void ResultsCarrySizeAndModifiedTime()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("three.txt"), "123");
        File.SetLastWriteTime(dir.File("three.txt"), new DateTime(2022, 3, 4, 5, 6, 7, DateTimeKind.Local));

        FolderEntry result = Assert.Single(FolderSearch.Find(dir.Path, "three"));

        Assert.Equal(3, result.Size);
        Assert.Equal(new DateTime(2022, 3, 4, 5, 6, 7, DateTimeKind.Local), result.Modified);
    }

    [Fact]
    public void MaxResults_StopsTheSearch()
    {
        using var dir = new TempDir();
        for (int i = 0; i < 5; i++)
        {
            File.WriteAllText(dir.File($"hit{i}.txt"), "x");
        }

        Assert.Equal(3, FolderSearch.Find(dir.Path, "hit", maxResults: 3).Count());
        Assert.Empty(FolderSearch.Find(dir.Path, "hit", maxResults: 0));
        Assert.Equal(5, FolderSearch.Find(dir.Path, "hit").Count());
    }

    [Fact]
    public void NegativeMaxResults_IsAnArgumentError()
    {
        using var dir = new TempDir();

        Assert.Throws<ArgumentOutOfRangeException>(() => FolderSearch.Find(dir.Path, "x", maxResults: -1));
    }

    [Fact]
    public void Search_IsLazy_ReadsOnlyWhenEnumerated()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("first.txt"), "x");

        IEnumerable<FolderEntry> results = FolderSearch.Find(dir.Path, "txt");
        File.WriteAllText(dir.File("second.txt"), "x");

        Assert.Equal(["first.txt", "second.txt"], results.Select(r => r.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Search_YieldsAResultBeforeScanningTheRest()
    {
        using var dir = new TempDir();
        for (int i = 0; i < 5; i++)
        {
            File.WriteAllText(dir.File($"hit{i}.txt"), "x");
        }

        int filterCalls = 0;
        using IEnumerator<FolderEntry> results = FolderSearch.Find(dir.Path, "hit", e => { filterCalls++; return true; }).GetEnumerator();

        Assert.True(results.MoveNext());
        Assert.Equal(1, filterCalls);
    }

    [Fact]
    public void Cancellation_StopsTheSearchPromptly()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("hit.txt"), "x");
        File.WriteAllText(dir.File("other.txt"), "x");
        using var cancellation = new CancellationTokenSource();

        // Nothing is read when Find is called, so a cancelled token throws only when enumerated.
        IEnumerable<FolderEntry> results = FolderSearch.Find(dir.Path, "nomatch", cancellation: cancellation.Token);
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => results.ToList());
    }

    [Fact]
    public void Cancellation_IsObservedBetweenResults()
    {
        using var dir = new TempDir();
        for (int i = 0; i < 3; i++)
        {
            File.WriteAllText(dir.File($"hit{i}.txt"), "x");
        }

        using var cancellation = new CancellationTokenSource();
        using IEnumerator<FolderEntry> results = FolderSearch.Find(dir.Path, "hit", cancellation: cancellation.Token).GetEnumerator();
        Assert.True(results.MoveNext());

        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => results.MoveNext());
    }

    [Fact]
    public void LinkCycle_IsNotFollowed_AndTheSearchEnds()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("a"));
        File.WriteAllText(dir.File(Path.Combine("a", "a1.txt")), "x");
        File.CreateSymbolicLink(dir.File(Path.Combine("a", "a-loop")), dir.Path);

        List<FolderEntry> results = FolderSearch.Find(dir.Path, "a").ToList();

        // "a", "a/a1.txt" and the link "a/a-loop", which is listed but not walked into.
        Assert.Equal(3, results.Count);
        Assert.Equal(results.Count, results.Select(r => r.FullPath).Distinct().Count());
        FolderEntry loop = results.Single(r => r.Name == "a-loop");
        Assert.True(loop.IsReparsePoint);
    }

    [Fact]
    public void StartingFolderMayBeALink()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("real"));
        File.WriteAllText(dir.File(Path.Combine("real", "target-file.txt")), "x");
        File.CreateSymbolicLink(dir.File("start"), "real");

        FolderEntry result = Assert.Single(FolderSearch.Find(dir.File("start"), "target"));

        Assert.Equal("target-file.txt", result.Name);
    }

    [Fact]
    public void UnreadableSubfolder_IsSkipped_WhileSiblingsAreStillFound()
    {
        if (!OperatingSystem.IsLinux() || UnixOwnership.IsRoot) return;

        using var dir = new TempDir();
        string locked = dir.File("locked");
        Directory.CreateDirectory(locked);
        File.WriteAllText(Path.Combine(locked, "hidden-target.txt"), "x");
        Directory.CreateDirectory(dir.File("ok"));
        File.WriteAllText(dir.File(Path.Combine("ok", "ok-target.txt")), "x");
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            List<string> names = FolderSearch.Find(dir.Path, "target").Select(r => r.Name).ToList();

            Assert.Equal(["ok-target.txt"], names);
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void UnreadableStartingFolder_GivesNoResults_AndDoesNotThrow()
    {
        if (!OperatingSystem.IsLinux() || UnixOwnership.IsRoot) return;

        using var dir = new TempDir();
        string locked = dir.File("locked");
        Directory.CreateDirectory(locked);
        File.WriteAllText(Path.Combine(locked, "target.txt"), "x");
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            Assert.Empty(FolderSearch.Find(locked, "target"));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void MissingStartingFolder_GivesNoResults_AndDoesNotThrow()
    {
        using var dir = new TempDir();

        Assert.Empty(FolderSearch.Find(dir.File("missing"), "x"));
    }

    [Fact]
    public void DeepTree_IsWalkedWithoutOverflowingTheStack()
    {
        using var dir = new TempDir();
        string deepest = dir.Path;
        for (int i = 0; i < 200; i++)
        {
            deepest = Path.Join(deepest, "d");
        }

        Directory.CreateDirectory(deepest);
        File.WriteAllText(Path.Join(deepest, "deep-target.txt"), "x");

        FolderEntry result = Assert.Single(FolderSearch.Find(dir.Path, "deep"));

        Assert.Equal("deep-target.txt", result.Name);
    }
}
