using Shared.Core;
using Shared.Core.Tests.Config;

namespace Shared.Core.Tests.Files;

/// <summary>The choice of a search's candidate source, and that a search over the index ranks the matches as a search over the walk does.</summary>
public class CandidateSourcesTests
{
    [Fact]
    public void Choose_UsesTheIndexWhenThereIsAnApi_AndSaysSo()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("alpha.txt"), "x");
        IFileCandidateSource source = CandidateSources.Choose(IndexOf(dir.Path));

        Assert.IsType<EverythingSource>(source);
        FolderSearchRun run = FolderSearch.Start(dir.Path, "alp", new FolderSearchOptions { Source = source });
        run.Run();

        Assert.Equal("via Everything", run.SourceNote);
        Assert.Single(run.Snapshot().Results);
    }

    [Fact]
    public void Choose_WalksWithoutAnApi()
    {
        Assert.Same(FolderWalk.Default, CandidateSources.Choose(null));
    }

    [Fact]
    public void Search_WalksAFolderTheIndexDoesNotCover_AndSaysNothingAboutTheIndex()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("alpha.txt"), "x");
        var unindexed = new FakeEverything((_, _) => new EverythingSearchResult(0, []));
        FolderSearchRun run = FolderSearch.Start(dir.Path, "alp", new FolderSearchOptions { Source = CandidateSources.Choose(unindexed) });
        run.Run();

        Assert.Null(run.SourceNote);
        Assert.Equal("alpha.txt", Assert.Single(run.Snapshot().Results).Entry.Name);
    }

    [Fact]
    public void ForSearch_WalksOffWindows()
    {
        if (OperatingSystem.IsWindows()) return;

        Assert.Same(FolderWalk.Default, CandidateSources.ForSearch());
    }

    [Fact]
    public void ForSearch_WalksWhenTheIndexIsSwitchedOff()
    {
        bool before = CandidateSources.UseIndex;
        try
        {
            CandidateSources.UseIndex = false;

            Assert.Same(FolderWalk.Default, CandidateSources.ForSearch());
        }
        finally
        {
            CandidateSources.UseIndex = before;
        }
    }

    [Fact]
    public void Search_OverTheIndexScoresAndRanksLikeOverTheWalk()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("docs"));
        Directory.CreateDirectory(dir.File(Path.Combine("beta", "alpha")));
        File.WriteAllText(dir.File("alpha.txt"), "x");
        File.WriteAllText(dir.File(Path.Combine("docs", "alpha-notes.md")), "x");
        File.WriteAllText(dir.File(Path.Combine("docs", "xray.txt")), "x");
        File.WriteAllText(dir.File(Path.Combine("beta", "alpha", "readme.md")), "x");
        File.WriteAllText(dir.File("unrelated.bin"), "x");

        IFileCandidateSource index = CandidateSources.Choose(IndexOf(dir.Path));
        foreach (string terms in new[] { "alp", "xr", "readme", "notes md" })
        {
            IReadOnlyList<string> walked = RankedPaths(dir.Path, terms, FolderWalk.Default);
            IReadOnlyList<string> indexed = RankedPaths(dir.Path, terms, index);

            Assert.NotEmpty(walked);
            Assert.Equal(walked, indexed);
        }
    }

    // The index of every entry below the folder, as Everything would hold it.
    private static FakeEverything IndexOf(string folder)
    {
        EverythingItem[] items = Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
            .Select(path => new EverythingItem(path, Directory.Exists(path)))
            .ToArray();
        return FakeEverything.Index(items);
    }

    // The matches of a search, best first, by their relative paths and scores.
    private static IReadOnlyList<string> RankedPaths(string folder, string terms, IFileCandidateSource source)
    {
        FolderSearchRun run = FolderSearch.Start(folder, terms, new FolderSearchOptions { Source = source });
        run.Run();
        return run.Snapshot().Results.Select(result => $"{result.RelativePath}:{result.Score}").ToList();
    }
}
