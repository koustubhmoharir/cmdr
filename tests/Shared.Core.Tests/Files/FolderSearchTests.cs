using Shared.Core;
using Shared.Core.Tests.Config;

namespace Shared.Core.Tests.Files;

/// <summary>A candidate source that gives the entries it is built with, in order, and lets a test act before each one is given.</summary>
internal sealed class ScriptedSource : IFileCandidateSource
{
    private readonly FolderEntry[] _entries;
    private readonly Action<int>? _beforeEach;

    public ScriptedSource(IEnumerable<FolderEntry> entries, Action<int>? beforeEach = null)
    {
        _entries = entries.ToArray();
        _beforeEach = beforeEach;
    }

    public IEnumerable<FolderEntry> Candidates(string folder, FuzzyQuery query, IReadOnlyList<string> excludedFolders, CancellationToken cancellation)
    {
        for (int i = 0; i < _entries.Length; i++)
        {
            _beforeEach?.Invoke(i);
            yield return _entries[i];
        }
    }
}

/// <summary>Searching below a folder by fuzzy match: the matching, the best matches, their order, the walk, links, unreadable folders, and cancellation.</summary>
public class FolderSearchTests
{
    [Fact]
    public void Match_IgnoresCase_ForAWordWithoutCapitals()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("a"));
        File.WriteAllText(dir.File(Path.Combine("a", "Report.TXT")), "x");
        File.WriteAllText(dir.File("notes.md"), "x");

        FolderEntry result = Assert.Single(Run(dir.Path, "report").Results).Entry;

        Assert.Equal("Report.TXT", result.Name);
    }

    [Fact]
    public void Match_IsCaseSensitive_ForAWordWithCapitals()
    {
        if (OperatingSystem.IsWindows())
        {
            // The Windows file system is case-insensitive, so report.md and Report.md are one file there.
            return;
        }

        using var dir = new TempDir();
        File.WriteAllText(dir.File("report.md"), "x");
        File.WriteAllText(dir.File("Report.md"), "x");

        FolderEntry result = Assert.Single(Run(dir.Path, "Report").Results).Entry;

        Assert.Equal("Report.md", result.Name);
    }

    [Fact]
    public void Match_IsFuzzy_WithinTheName()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("projects"));
        File.WriteAllText(dir.File(Path.Combine("projects", "notes.txt")), "x");
        File.WriteAllText(dir.File("unrelated.md"), "x");

        // "nts" and "txt" are not substrings of the name, but their letters appear in it in order.
        List<FolderSearchResult> results = Run(dir.Path, "nts txt").Results.ToList();

        FolderSearchResult result = Assert.Single(results);
        Assert.Equal("projects/notes.txt", result.RelativePath);
    }

    [Fact]
    public void Match_TheWordsAreAllRequired()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("docs"));
        File.WriteAllText(dir.File(Path.Combine("docs", "alpha-readme.md")), "x");
        File.WriteAllText(dir.File(Path.Combine("docs", "beta-readme.md")), "x");
        File.WriteAllText(dir.File(Path.Combine("docs", "alpha-other.md")), "x");

        // "alpha" and "read" must both match the same name. Extra spaces are ignored.
        List<FolderSearchResult> results = Run(dir.Path, "  alpha   read ").Results.ToList();

        FolderSearchResult result = Assert.Single(results);
        Assert.Equal(dir.File(Path.Combine("docs", "alpha-readme.md")), result.Entry.FullPath);
    }

    [Fact]
    public void Folders_AreCandidates_AndTheirOwnNameCanMatch()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("photos"));
        Directory.CreateDirectory(dir.File("music"));
        File.WriteAllText(dir.File("notes.txt"), "x");

        List<FolderSearchResult> results = Run(dir.Path, "photos").Results.ToList();

        FolderSearchResult result = Assert.Single(results);
        Assert.True(result.Entry.IsFolder);
        Assert.Equal("photos", result.RelativePath);
    }

    [Fact]
    public void NoTerms_GivesNoResults_AndTheRunFinishes()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "x");

        FolderSearchSnapshot blank = Run(dir.Path, "   ");
        FolderSearchSnapshot empty = Run(dir.Path, "");

        Assert.Empty(blank.Results);
        Assert.True(blank.Finished);
        Assert.Empty(empty.Results);
        Assert.True(empty.Finished);
    }

    [Fact]
    public void HiddenEntries_AreFound()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File(".secret-notes.txt"), "x");

        FolderEntry result = Assert.Single(Run(dir.Path, "secret").Results).Entry;

        Assert.Equal(".secret-notes.txt", result.Name);
    }

    [Fact]
    public void Results_CarryTheirPositions_AndTheirRelativePath()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "x");

        FolderSearchResult result = Assert.Single(Run(dir.Path, "tx").Results);

        // The best alignment of "tx" in "a.txt" is the t after the dot and the x after it.
        Assert.Equal("a.txt", result.RelativePath);
        Assert.Equal([2, 3], result.Positions);
        Assert.Equal(ScoreOf("tx", "a.txt"), result.Score);
    }

    [Fact]
    public void Results_AreOrderedByScore_ThenByFolder_ThenByName()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("a"));
        File.WriteAllText(dir.File("y1.txt"), "x");
        File.WriteAllText(dir.File("x1.txt"), "x");
        File.WriteAllText(dir.File(Path.Combine("a", "x1.txt")), "x");

        // "x1.txt" and "y1.txt" score alike and are in the same folder, the top, so the ordinal order decides between them. "a/x1.txt" scores alike too,
        // but it is in a folder, and a file in the top folder comes first. The walk gives the entries in another order, which does not matter.
        List<FolderSearchResult> results = Run(dir.Path, "1").Results.ToList();

        Assert.Equal(3, results.Count);
        Assert.Equal(results[0].Score, results[1].Score);
        Assert.Equal(results[1].Score, results[2].Score);
        Assert.Equal(["x1.txt", "y1.txt", "a/x1.txt"], results.Select(r => r.RelativePath));
    }

    [Fact]
    public void Ties_put_a_file_before_a_folder_of_the_same_score_whatever_their_folders()
    {
        using var dir = new TempDir();
        var entries = new[] { Folder(dir.Path, "a/x1.txt"), Entry(dir.Path, "z/x1.txt") };

        List<FolderSearchResult> results = Run(dir.Path, "1", new FolderSearchOptions { Source = new ScriptedSource(entries) }).Results.ToList();

        Assert.Equal(["z/x1.txt", "a/x1.txt"], results.Select(r => r.RelativePath));
        Assert.Equal(results[0].Score, results[1].Score);
        Assert.False(results[0].Entry.IsFolder);
        Assert.True(results[1].Entry.IsFolder);
    }

    [Fact]
    public void Ties_compare_folders_part_by_part_ignoring_case_so_a_folder_is_before_what_is_below_it_and_a_folder_is_never_split()
    {
        using var dir = new TempDir();
        var entries = new[]
        {
            Entry(dir.Path, "a.b/x1.txt"),
            Entry(dir.Path, "a/b/x1.txt"),
            Entry(dir.Path, "a/x1.txt"),
            Entry(dir.Path, "A/x1.txt"),
            Entry(dir.Path, "x1.txt"),
        };

        List<string> order = Run(dir.Path, "1", new FolderSearchOptions { Source = new ScriptedSource(entries) })
            .Results.Select(r => r.RelativePath).ToList();

        // "A" and "a" are the same part ignoring case, so the ordinal order decides between them, and "a/x1.txt" never falls between "a/b" and "a.b".
        Assert.Equal(["x1.txt", "A/x1.txt", "a/x1.txt", "a/b/x1.txt", "a.b/x1.txt"], order);
    }

    [Fact]
    public void Ties_with_the_same_folder_put_the_shorter_name_first_and_then_the_name_ordinally()
    {
        using var dir = new TempDir();
        var entries = new[] { Entry(dir.Path, "a/b1.txt"), Entry(dir.Path, "a/a1.txt"), Entry(dir.Path, "a/a1.md") };

        FolderSearchSnapshot snapshot = Run(dir.Path, "1", new FolderSearchOptions { Source = new ScriptedSource(entries) });

        // The three names match the same character of the query, so they score alike; the asserted equal scores are what the order is about.
        List<FolderSearchResult> results = snapshot.Results.ToList();
        Assert.All(results, result => Assert.Equal(results[0].Score, result.Score));
        Assert.Equal(["a/a1.md", "a/a1.txt", "a/b1.txt"], results.Select(r => r.RelativePath));
    }

    [Fact]
    public void Results_AreOrderedByScore_TheBestFirst()
    {
        using var dir = new TempDir();
        string[] names = ["zz-a-b-c.txt", "abc.txt", "x/abc.txt", "a-b-c-long-name.txt", "b-abc.md"];
        Directory.CreateDirectory(dir.File("x"));
        foreach (string name in names)
        {
            File.WriteAllText(dir.File(name.Replace('/', Path.DirectorySeparatorChar)), "x");
        }

        List<string> expected = names
            .Select(n => (Path: n, Score: ScoreOf("abc", n)))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Path.Length)
            .ThenBy(x => x.Path, StringComparer.Ordinal)
            .Select(x => x.Path)
            .ToList();

        List<string> actual = Run(dir.Path, "abc").Results.Select(r => r.RelativePath).ToList();

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void BestMatches_AreKept_AndTruncationIsReported()
    {
        using var dir = new TempDir();
        string root = dir.Path;
        var entries = new List<FolderEntry>();
        foreach (string name in new[] { "f.txt", "a-f.txt", "fx-f.txt", "f-a-b-c-d.txt", "ff.txt", "zzf.md" })
        {
            entries.Add(Entry(root, name));
        }

        var all = entries.Select(e => e.Name).ToList();
        List<string> best = all
            .Select(n => (Path: n, Score: ScoreOf("f", n)))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Path.Length)
            .ThenBy(x => x.Path, StringComparer.Ordinal)
            .Take(3)
            .Select(x => x.Path)
            .ToList();

        FolderSearchRun search = FolderSearch.Start(root, "f", new FolderSearchOptions { MaxResults = 3, Source = new ScriptedSource(entries) });
        search.Run();
        FolderSearchSnapshot snapshot = search.Snapshot();

        Assert.Equal(best, snapshot.Results.Select(r => r.RelativePath).ToList());
        Assert.Equal(6, snapshot.Matched);
        Assert.Equal(6, snapshot.Candidates);
        Assert.True(snapshot.Truncated);
        Assert.True(snapshot.Finished);
    }

    [Fact]
    public void A_search_that_matches_exactly_its_limit_is_not_truncated()
    {
        using var dir = new TempDir();
        var entries = new[] { Entry(dir.Path, "h1.txt"), Entry(dir.Path, "h2.txt") };

        FolderSearchSnapshot snapshot = Run(dir.Path, "h", new FolderSearchOptions { MaxResults = 2, Source = new ScriptedSource(entries) });

        Assert.Equal(2, snapshot.Results.Count);
        Assert.False(snapshot.Truncated);
    }

    [Fact]
    public void MaxResults_Zero_KeepsNoneButCountsTheMatches()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("hit1.txt"), "x");
        File.WriteAllText(dir.File("hit2.txt"), "x");

        FolderSearchSnapshot snapshot = Run(dir.Path, "hit", new FolderSearchOptions { MaxResults = 0 });

        Assert.Empty(snapshot.Results);
        Assert.Equal(2, snapshot.Matched);
        Assert.True(snapshot.Truncated);
    }

    [Fact]
    public void DefaultMaxResults_IsAThousand()
    {
        Assert.Equal(1000, FolderSearch.DefaultMaxResults);
    }

    [Fact]
    public void NegativeMaxResults_IsAnArgumentError()
    {
        using var dir = new TempDir();

        Assert.Throws<ArgumentOutOfRangeException>(() => FolderSearch.Start(dir.Path, "x", new FolderSearchOptions { MaxResults = -1 }));
    }

    [Fact]
    public void Filter_DecidesWhichMatchesAreKept_ButNotWhichFoldersAreWalked()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File(Path.Combine("x", "y")));
        File.WriteAllText(dir.File(Path.Combine("x", "x.txt")), "x");
        File.WriteAllText(dir.File(Path.Combine("x", "y", "xy.txt")), "x");

        // The folder "x" matches and "y" does not, and the filter rejects the folders. The files below them are still found.
        var options = new FolderSearchOptions { Filter = e => !e.IsFolder };
        List<string> names = Run(dir.Path, "x", options).Results.Select(r => r.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();

        Assert.Equal(["x.txt", "xy.txt"], names);
    }

    [Fact]
    public void Filter_IsNotAskedAboutCandidatesThatDoNotMatch()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("hit.txt"), "x");
        File.WriteAllText(dir.File("other.md"), "x");
        int calls = 0;

        Run(dir.Path, "hit", new FolderSearchOptions { Filter = _ => { calls++; return true; } });

        Assert.Equal(1, calls);
    }

    [Fact]
    public void ResultsCarrySizeAndModifiedTime()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("three.txt"), "123");
        File.SetLastWriteTime(dir.File("three.txt"), new DateTime(2022, 3, 4, 5, 6, 7, DateTimeKind.Local));

        FolderEntry result = Assert.Single(Run(dir.Path, "three").Results).Entry;

        Assert.Equal(3, result.Size);
        Assert.Equal(new DateTime(2022, 3, 4, 5, 6, 7, DateTimeKind.Local), result.Modified);
    }

    [Fact]
    public void Candidates_HaveNoDetails_AndOnlyKeptResultsAreRead()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("hit.txt"), "123");
        File.WriteAllText(dir.File("hit2.txt"), "12345");
        var seenByFilter = new List<FolderEntry>();

        FolderSearchSnapshot snapshot = Run(dir.Path, "hit", new FolderSearchOptions { Filter = e => { seenByFilter.Add(e); return true; } });

        // The walk gives the names and kinds only, so the filter sees no size or time. The kept results have their details read.
        Assert.All(seenByFilter, e => Assert.Null(e.Size));
        Assert.All(seenByFilter, e => Assert.Null(e.Modified));
        Assert.Equal(new long[] { 3, 5 }, snapshot.Results.Select(r => r.Entry.Size ?? -1).OrderBy(s => s));
    }

    [Fact]
    public void Details_AreReadOnlyForTheKeptResults_AndOnceEach()
    {
        using var dir = new TempDir();
        var entries = Enumerable.Range(0, 5000).Select(i => Entry(dir.Path, $"hit{i}.txt")).ToArray();
        int reads = 0;
        var options = new FolderSearchOptions
        {
            MaxResults = 10,
            Source = new ScriptedSource(entries),
            ReadDetails = e => { reads++; return e with { Size = 7 }; },
        };
        FolderSearchRun search = FolderSearch.Start(dir.Path, "hit", options);

        search.Run();
        Assert.Equal(0, reads);

        FolderSearchSnapshot first = search.Snapshot();
        Assert.Equal(10, first.Results.Count);
        Assert.Equal(10, reads);
        Assert.All(first.Results, r => Assert.Equal(7, r.Entry.Size));

        // A snapshot of the same results reads nothing: they are cached.
        search.Snapshot();
        Assert.Equal(10, reads);
    }

    [Fact]
    public void Details_ArePerSnapshot_OnlyForNewlyKeptResults_WhileTheRunGoesOn()
    {
        using var dir = new TempDir();
        var entries = Enumerable.Range(0, 5000).Select(i => Entry(dir.Path, $"hit{i}.txt")).ToArray();
        int reads = 0;
        int snapshots = 0;
        FolderSearchRun? search = null;
        var options = new FolderSearchOptions
        {
            MaxResults = 10,
            Source = new ScriptedSource(entries, i =>
            {
                if (i % 500 == 0)
                {
                    search!.Snapshot();
                    snapshots++;
                }
            }),
            ReadDetails = e => { reads++; return e; },
        };
        search = FolderSearch.Start(dir.Path, "hit", options);

        search.Run();
        search.Snapshot();
        snapshots++;

        // Each snapshot reads at most the ten kept results, and only those that were not read before.
        Assert.True(reads <= 10 * snapshots, $"{reads} reads for {snapshots} snapshots");
        Assert.True(reads < 5000);
    }

    [Fact]
    public void Start_ReadsNothing_UntilTheRunIsRun()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("first.txt"), "x");

        FolderSearchRun search = FolderSearch.Start(dir.Path, "txt");
        File.WriteAllText(dir.File("second.txt"), "x");

        Assert.Equal(0, search.Snapshot().Candidates);
        search.Run();
        Assert.Equal(["first.txt", "second.txt"], search.Snapshot().Results.Select(r => r.Entry.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void A_run_runs_once()
    {
        using var dir = new TempDir();
        FolderSearchRun search = FolderSearch.Start(dir.Path, "x");
        search.Run();

        Assert.Throws<InvalidOperationException>(() => search.Run());
    }

    [Fact]
    public void Snapshots_GrowDuringTheRun_AndEndFinished()
    {
        using var dir = new TempDir();
        var entries = Enumerable.Range(0, 5).Select(i => Entry(dir.Path, $"hit{i}.txt")).ToArray();
        FolderSearchRun? search = null;
        var matchedBefore = new List<long>();
        var source = new ScriptedSource(entries, _ => matchedBefore.Add(search!.Snapshot().Matched));
        search = FolderSearch.Start(dir.Path, "hit", new FolderSearchOptions { Source = source });

        Assert.False(search.Snapshot().Finished);
        search.Run();

        // Before each entry is given, the matches so far are one fewer than the entry's place: the snapshot grows as the walk goes on.
        Assert.Equal([0L, 1L, 2L, 3L, 4L], matchedBefore);
        FolderSearchSnapshot last = search.Snapshot();
        Assert.True(last.Finished);
        Assert.Equal(5, last.Matched);
        Assert.Equal(5, last.Results.Count);
    }

    [Fact]
    public void Snapshot_IsSortedAtEveryPoint_ByScore()
    {
        using var dir = new TempDir();
        var entries = new[] { Entry(dir.Path, "a-h.txt"), Entry(dir.Path, "hh.txt"), Entry(dir.Path, "x/h.txt") };
        var snapshots = new List<FolderSearchSnapshot>();
        FolderSearchRun? search = null;
        var source = new ScriptedSource(entries, _ => snapshots.Add(search!.Snapshot()));
        search = FolderSearch.Start(dir.Path, "h", new FolderSearchOptions { Source = source });

        search.Run();
        snapshots.Add(search.Snapshot());

        foreach (FolderSearchSnapshot snapshot in snapshots)
        {
            for (int i = 1; i < snapshot.Results.Count; i++)
            {
                Assert.True(snapshot.Results[i - 1].Score >= snapshot.Results[i].Score);
            }
        }
    }

    [Fact]
    public void Cancellation_StopsTheRun_AndTheResultsKeptSoFarAreNotFinal()
    {
        using var dir = new TempDir();
        var entries = Enumerable.Range(0, 5).Select(i => Entry(dir.Path, $"hit{i}.txt")).ToArray();
        using var cancellation = new CancellationTokenSource();
        var source = new ScriptedSource(entries, i =>
        {
            if (i == 2)
            {
                cancellation.Cancel();
            }
        });
        FolderSearchRun search = FolderSearch.Start(dir.Path, "hit", new FolderSearchOptions { Source = source });

        Assert.Throws<OperationCanceledException>(() => search.Run(cancellation.Token));

        FolderSearchSnapshot snapshot = search.Snapshot();
        Assert.Equal(2, snapshot.Candidates);
        Assert.Equal(2, snapshot.Results.Count);
        Assert.False(snapshot.Finished);
    }

    [Fact]
    public void Cancellation_BeforeTheRun_ThrowsAtTheFirstCandidate()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("hit.txt"), "x");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        FolderSearchRun search = FolderSearch.Start(dir.Path, "hit");

        Assert.Throws<OperationCanceledException>(() => search.Run(cancellation.Token));
        Assert.Equal(0, search.Snapshot().Candidates);
    }

    [Fact]
    public void ExcludedFolders_AreNotEntered_AndTheirContentsNeverAppear()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File(Path.Combine("skip", "deep")));
        Directory.CreateDirectory(dir.File("keep"));
        File.WriteAllText(dir.File(Path.Combine("skip", "hit.txt")), "x");
        File.WriteAllText(dir.File(Path.Combine("skip", "deep", "hit2.txt")), "x");
        File.WriteAllText(dir.File(Path.Combine("keep", "hit.txt")), "x");

        var options = new FolderSearchOptions { ExcludedFolders = [dir.File("skip")] };
        List<string> paths = Run(dir.Path, "hit", options).Results.Select(r => r.Entry.FullPath).ToList();

        Assert.Equal([dir.File(Path.Combine("keep", "hit.txt"))], paths);
    }

    [Fact]
    public void ExcludedFolder_ItselfIsStillAnEntryOfItsParent()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File(Path.Combine("skip", "inner")));
        File.WriteAllText(dir.File(Path.Combine("skip", "inner", "note.txt")), "x");

        var options = new FolderSearchOptions { ExcludedFolders = [dir.File("skip")] };

        // The folder is listed, as its parent lists it, but its contents are not searched: "note" is found nowhere.
        Assert.Equal("skip", Assert.Single(Run(dir.Path, "skip", options).Results).Entry.Name);
        Assert.Empty(Run(dir.Path, "note", options).Results);
    }

    [Fact]
    public void ExcludedFolders_AreDroppedFromASourceThatGivesThemAnyway()
    {
        using var dir = new TempDir();
        string skip = dir.File("skip");
        var entries = new[]
        {
            Entry(dir.Path, "hit.txt"),
            Entry(dir.Path, Path.Combine("skip", "hit-inside.txt")),
            Entry(dir.Path, Path.Combine("skip", "deep", "hit-deeper.txt")),
        };

        var options = new FolderSearchOptions { ExcludedFolders = [skip], Source = new ScriptedSource(entries) };
        List<string> names = Run(dir.Path, "hit", options).Results.Select(r => r.Entry.Name).ToList();

        Assert.Equal(["hit.txt"], names);
    }

    [Fact]
    public void SourceSuperset_IsFilteredByTheMatcher()
    {
        using var dir = new TempDir();
        var entries = new[]
        {
            Entry(dir.Path, "report.txt"),
            Entry(dir.Path, "unrelated.md"),
            Entry(dir.Path, "zzz.bin"),
            Entry(dir.Path, Path.Combine("reports", "q1.txt")),
        };

        var options = new FolderSearchOptions { Source = new ScriptedSource(entries) };
        List<string> paths = Run(dir.Path, "rep txt", options).Results.Select(r => r.RelativePath).ToList();

        // "reports/q1.txt" has the folder's name "reports", but its own name "q1.txt" does not match "rep", so it is not a result.
        Assert.Equal(["report.txt"], paths);
    }

    [Fact]
    public void WordsDoNotSpanFolderAndName()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("sk"));
        File.WriteAllText(dir.File(Path.Combine("sk", "report.txt")), "x");

        // "skrep" has its letters in the folder and in the name, which is not a match. The folder's own name does match "sk".
        Assert.Empty(Run(dir.Path, "skrep").Results);

        List<FolderSearchResult> folders = Run(dir.Path, "sk").Results.ToList();
        FolderSearchResult folder = Assert.Single(folders);
        Assert.Equal("sk", folder.RelativePath);
        Assert.True(folder.Entry.IsFolder);

        // "rep" matches the name "report.txt", and its positions point into the relative path "sk/report.txt".
        FolderSearchResult file = Assert.Single(Run(dir.Path, "rep").Results);
        Assert.Equal("sk/report.txt", file.RelativePath);
        Assert.Equal([3, 4, 5], file.Positions);
    }

    [Fact]
    public void Words_MustAllMatchTheSameName()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("alpha"));
        File.WriteAllText(dir.File("alpha_beta.txt"), "x");
        File.WriteAllText(dir.File(Path.Combine("alpha", "beta.txt")), "x");

        // "alpha" matches the folder and "beta" matches the file in it, but no single name has both.
        List<string> paths = Run(dir.Path, "alpha beta").Results.Select(r => r.RelativePath).ToList();

        Assert.Equal(["alpha_beta.txt"], paths);
    }

    [Fact]
    public void Links_AreNotFollowed_AndTheSearchEnds()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("a"));
        File.WriteAllText(dir.File(Path.Combine("a", "a1.txt")), "x");
        File.CreateSymbolicLink(dir.File(Path.Combine("a", "a-loop")), dir.Path);

        List<FolderSearchResult> results = Run(dir.Path, "a").Results.ToList();

        // "a", "a/a1.txt" and the link "a/a-loop", which is listed but not walked into.
        Assert.Equal(3, results.Count);
        Assert.Equal(results.Count, results.Select(r => r.Entry.FullPath).Distinct().Count());
        FolderEntry loop = results.Single(r => r.Entry.Name == "a-loop").Entry;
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

        FolderEntry result = Assert.Single(Run(dir.File("start"), "target").Results).Entry;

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
            List<string> names = Run(dir.Path, "target").Results.Select(r => r.Entry.Name).ToList();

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
            Assert.Empty(Run(locked, "target").Results);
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

        Assert.Empty(Run(dir.File("missing"), "x").Results);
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

        FolderEntry result = Assert.Single(Run(dir.Path, "deep").Results).Entry;

        Assert.Equal("deep-target.txt", result.Name);
    }

    /// <summary>Runs a search of the default walk to the end, and gives its final snapshot.</summary>
    private static FolderSearchSnapshot Run(string folder, string terms, FolderSearchOptions? options = null)
    {
        FolderSearchRun search = FolderSearch.Start(folder, terms, options);
        search.Run();
        return search.Snapshot();
    }

    private static FolderEntry Entry(string root, string relative) =>
        new(Path.GetFileName(relative), Path.Join(root, relative), false, false, 1, null);

    private static FolderEntry Folder(string root, string relative) =>
        new(Path.GetFileName(relative), Path.Join(root, relative), true, false, null, null);

    // The score of a relative path, as the search gives it: the name is matched on its own, with the name bonus for a match in it.
    private static int ScoreOf(string query, string relative)
    {
        string name = relative.Substring(relative.LastIndexOf('/') + 1);
        Assert.True(FuzzyMatch.TryMatch(query, name, 0, out FuzzyResult? result));
        return result!.Score;
    }
}
