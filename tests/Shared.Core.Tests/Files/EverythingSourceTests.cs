using Shared.Core;
using Shared.Core.Tests.Config;

namespace Shared.Core.Tests.Files;

/// <summary>An Everything API that answers each search with the given function, and records the searches it was asked.</summary>
internal sealed class FakeEverything : IEverythingApi
{
    private readonly Func<string, int, EverythingSearchResult> _answer;

    public FakeEverything(Func<string, int, EverythingSearchResult> answer)
    {
        _answer = answer;
    }

    public List<(string Search, int Max)> Calls { get; } = [];

    /// <summary>An index that holds the items, and answers every search with all of them that the search's maximum allows.</summary>
    public static FakeEverything Index(params EverythingItem[] items) => new((_, max) =>
        new EverythingSearchResult(items.Length, items.Take(max).ToArray()));

    /// <summary>An API that Everything does not answer, as when it is not running.</summary>
    public static FakeEverything NotRunning() => new((_, _) => throw new EverythingException(2));

    public EverythingSearchResult Search(string search, int maxResults, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        Calls.Add((search, maxResults));
        return _answer(search, maxResults);
    }
}

/// <summary>The search strings that a search of Everything is made from: the folder term, the word terms, and the quoting of the characters.</summary>
public class EverythingSearchTests
{
    [Fact]
    public void Folder_QuotesThePathWithATrailingBackslash()
    {
        Assert.Equal(@"""C:\proj\""", EverythingSearch.Folder(@"C:\proj"));
    }

    [Fact]
    public void Folder_KeepsARootAsItIs()
    {
        Assert.Equal(@"""C:\""", EverythingSearch.Folder(@"C:\"));
    }

    [Fact]
    public void Term_JoinsTheLettersOfAWordWithDoubleStars()
    {
        Assert.Equal(@"""**a**b**c**""", EverythingSearch.Term("abc"));
    }

    [Fact]
    public void Term_LeavesOutTheCharactersThatEverythingReadsAsWildcardsAndSyntax()
    {
        Assert.Equal(@"""**a**b**c**""", EverythingSearch.Term("a*b?c"));
        Assert.Equal(@"""**a**b**""", EverythingSearch.Term(@"a\b/"));
        Assert.Equal(@"""**a**b**""", EverythingSearch.Term("a|b:"));
    }

    [Fact]
    public void Term_KeepsACharacterThatIsLiteralInQuotes()
    {
        Assert.Equal(@"""**a**!**b**""", EverythingSearch.Term("a!b"));
    }

    [Fact]
    public void Term_IsNullForAWordWithNothingLeft()
    {
        Assert.Null(EverythingSearch.Term("*?"));
    }

    [Fact]
    public void Build_IsTheFolderThenOneTermForEachWordThatHasACharacter()
    {
        string search = EverythingSearch.Build(@"C:\proj", FuzzyQuery.Parse("ab *"));

        Assert.Equal(@"""C:\proj\"" ""**a**b**""", search);
    }
}

/// <summary>
/// Taking the candidates from Everything's index: what is given, what is left out, the folder and link flags from the attributes, the cap, the
/// index check, and the fallbacks. Most of the candidates here are paths that do not exist, which shows that none is looked up on disk.
/// </summary>
public class EverythingSourceTests
{
    [Fact]
    public void Candidates_AreTheIndexedEntriesBelowTheFolder()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("docs"));
        File.WriteAllText(dir.File(Path.Combine("docs", "report.txt")), "x");
        File.WriteAllText(dir.File("notes.md"), "x");
        var fake = FakeEverything.Index(
            new EverythingItem(dir.File("docs"), true),
            new EverythingItem(dir.File(Path.Combine("docs", "report.txt")), false),
            new EverythingItem(dir.File("notes.md"), false),
            new EverythingItem(Path.Combine(Path.GetTempPath(), "elsewhere", "x.txt"), false));

        List<FolderEntry> entries = Candidates(new EverythingSource(fake, FolderWalk.Default), dir.Path, FuzzyQuery.Parse("r"));

        Assert.Equal(new[] { "docs", "report.txt", "notes.md" }, entries.Select(e => e.Name));
        Assert.True(entries[0].IsFolder);
        Assert.False(entries[1].IsFolder);
        Assert.Equal(dir.File(Path.Combine("docs", "report.txt")), entries[1].FullPath);
        Assert.All(entries, e => Assert.Null(e.Size));
    }

    [Fact]
    public void Candidates_TakeTheFolderFlagFromTheIndex_AndDoNotLookAnythingUpOnDisk()
    {
        string missing = Path.Combine(Path.GetTempPath(), "everything-missing-" + Guid.NewGuid().ToString("N"));
        var fake = FakeEverything.Index(
            new EverythingItem(Path.Combine(missing, "folder"), true),
            new EverythingItem(Path.Combine(missing, "file.txt"), false),
            new EverythingItem(Path.Combine(missing, "linked-folder"), true));

        List<FolderEntry> entries = Candidates(new EverythingSource(fake, FolderWalk.Default), missing, FuzzyQuery.Parse("f"));

        Assert.Equal(new[] { "folder", "file.txt", "linked-folder" }, entries.Select(e => e.Name));
        Assert.Equal(new[] { true, false, true }, entries.Select(e => e.IsFolder));
        Assert.Equal(Path.Combine(missing, "linked-folder"), entries[2].FullPath);

        // The index does not say which candidates are links, so none is marked as one here. The details read for kept results do that.
        Assert.All(entries, e => Assert.False(e.IsReparsePoint));
        Assert.All(entries, e => Assert.Null(e.Size));
        Assert.False(Directory.Exists(missing), "the candidates must not create or look up the folder");
    }

    [Fact]
    public void Candidates_ASearchOverTheIndexSetsTheLinkFlagOnlyWhenTheDetailsAreRead()
    {
        using var dir = new TempDir();
        if (!TryCreateDirectoryLink(dir.File("target"), dir.File("link")))
        {
            return;
        }

        var fake = FakeEverything.Index(new EverythingItem(dir.File("link"), true));

        FolderEntry candidate = Assert.Single(Candidates(new EverythingSource(fake, FolderWalk.Default), dir.Path, FuzzyQuery.Parse("l")));
        Assert.False(candidate.IsReparsePoint);
        Assert.True(FolderListing.WithDetails(candidate).IsReparsePoint);
    }

    [Fact]
    public void Candidates_KeepAnIndexedEntryThatIsNoLongerOnDisk()
    {
        using var dir = new TempDir();
        var fake = FakeEverything.Index(new EverythingItem(dir.File("deleted.txt"), false));

        FolderEntry entry = Assert.Single(Candidates(new EverythingSource(fake, FolderWalk.Default), dir.Path, FuzzyQuery.Parse("d")));

        Assert.Equal("deleted.txt", entry.Name);
        Assert.Null(FolderListing.WithDetails(entry).Modified);
        Assert.Null(FolderListing.WithDetails(entry).Size);
    }

    [Fact]
    public void Candidates_LeaveOutWhatIsBelowAnExcludedFolderButKeepTheFolderItself()
    {
        using var dir = new TempDir();
        var fake = FakeEverything.Index(
            new EverythingItem(dir.File("skip"), true),
            new EverythingItem(dir.File(Path.Combine("skip", "hidden.txt")), false),
            new EverythingItem(dir.File("shown.txt"), false));

        List<FolderEntry> entries = Candidates(new EverythingSource(fake, FolderWalk.Default), dir.Path, FuzzyQuery.Parse("x"), [dir.File("skip")]);

        Assert.Equal(new[] { "skip", "shown.txt" }, entries.Select(e => e.Name));
    }

    [Fact]
    public void Candidates_AskForTheWordsUpToTheCap_AndOnlyOnceWhenTheAnswerIsNotEmpty()
    {
        using var dir = new TempDir();
        var fake = FakeEverything.Index(new EverythingItem(dir.File("a.txt"), false));
        FuzzyQuery query = FuzzyQuery.Parse("ax");

        Candidates(new EverythingSource(fake, FolderWalk.Default), dir.Path, query);

        Assert.Equal((EverythingSearch.Build(dir.Path, query), EverythingSource.MaxCandidates), Assert.Single(fake.Calls));
    }

    [Fact]
    public void Candidates_WhenCancelledBeforeTheSearch_ThrowWithoutAnyCall()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "x");
        var fake = FakeEverything.Index(new EverythingItem(dir.File("a.txt"), false));
        var source = new EverythingSource(fake, FolderWalk.Default);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() => source.Candidates(dir.Path, FuzzyQuery.Parse("a"), [], cancelled.Token).ToList());

        Assert.Empty(fake.Calls);
        Assert.Null(source.SourceNote);
    }

    [Fact]
    public void Candidates_LetACancelledSearchPropagate_AndDoNotWalk()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "x");
        var fake = new FakeEverything((_, _) => throw new OperationCanceledException());
        var source = new EverythingSource(fake, FolderWalk.Default);

        Assert.Throws<OperationCanceledException>(() => Candidates(source, dir.Path, FuzzyQuery.Parse("a")));
        Assert.Null(source.SourceNote);
    }

    [Fact]
    public void SourceNote_SaysViaEverything_WhenTheIndexGaveTheCandidates()
    {
        using var dir = new TempDir();
        var source = new EverythingSource(FakeEverything.Index(new EverythingItem(dir.File("a.txt"), false)), FolderWalk.Default);

        Assert.Null(source.SourceNote);
        Candidates(source, dir.Path, FuzzyQuery.Parse("a"));

        Assert.Equal("via Everything", source.SourceNote);
    }

    [Fact]
    public void SourceNote_SaysTheCapWhenTheIndexHadMoreCandidates()
    {
        using var dir = new TempDir();
        var one = new[] { new EverythingItem(dir.File("a.txt"), false) };
        var fake = new FakeEverything((_, max) => new EverythingSearchResult(
            EverythingSource.MaxCandidates + 1,
            max == 1 ? Array.Empty<EverythingItem>() : one));
        var source = new EverythingSource(fake, FolderWalk.Default);

        Candidates(source, dir.Path, FuzzyQuery.Parse("a"));

        Assert.Equal("via Everything, first 100,000 candidates", source.SourceNote);
    }

    [Fact]
    public void Fallback_WalksWhenEverythingIsNotRunning()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("sub"));
        File.WriteAllText(dir.File(Path.Combine("sub", "report.txt")), "x");
        File.WriteAllText(dir.File("report.md"), "x");
        var source = new EverythingSource(FakeEverything.NotRunning(), FolderWalk.Default);

        List<FolderEntry> entries = Candidates(source, dir.Path, FuzzyQuery.Parse("r"));

        Assert.Equal(Walked(dir.Path), entries.Select(e => e.FullPath));
        Assert.Null(source.SourceNote);
    }

    [Fact]
    public void Fallback_WalksWhenThereIsNoApi()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "x");
        var source = new EverythingSource(null, FolderWalk.Default);

        List<FolderEntry> entries = Candidates(source, dir.Path, FuzzyQuery.Parse("a"));

        Assert.Equal(Walked(dir.Path), entries.Select(e => e.FullPath));
        Assert.Null(source.SourceNote);
    }

    [Fact]
    public void Fallback_WalksAFolderThatTheIndexDoesNotCover()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "x");
        var fake = new FakeEverything((_, _) => new EverythingSearchResult(0, []));
        var source = new EverythingSource(fake, FolderWalk.Default);

        List<FolderEntry> entries = Candidates(source, dir.Path, FuzzyQuery.Parse("a"));

        Assert.Equal(Walked(dir.Path), entries.Select(e => e.FullPath));
        Assert.Null(source.SourceNote);

        // The empty answer to the search is checked by the folder search, which is then walked.
        Assert.Equal(2, fake.Calls.Count);
        Assert.Equal(EverythingSearch.Folder(dir.Path), fake.Calls[1].Search);
        Assert.Equal(1, fake.Calls[1].Max);
    }

    [Fact]
    public void Fallback_DoesNotTreatAnEmptyFolderAsNotIndexed()
    {
        using var dir = new TempDir();
        var fake = new FakeEverything((_, _) => new EverythingSearchResult(0, []));
        var source = new EverythingSource(fake, FolderWalk.Default);

        List<FolderEntry> entries = Candidates(source, dir.Path, FuzzyQuery.Parse("a"));

        Assert.Empty(entries);
        Assert.Equal("via Everything", source.SourceNote);
        Assert.Equal(2, fake.Calls.Count);
    }

    [Fact]
    public void Fallback_WalksWhenTheSearchFails()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "x");
        var fake = new FakeEverything((_, _) => throw new EverythingException(7));
        var source = new EverythingSource(fake, FolderWalk.Default);

        List<FolderEntry> entries = Candidates(source, dir.Path, FuzzyQuery.Parse("a"));

        Assert.Equal(Walked(dir.Path), entries.Select(e => e.FullPath));
        Assert.Null(source.SourceNote);
    }

    private static List<FolderEntry> Candidates(IFileCandidateSource source, string folder, FuzzyQuery query, IReadOnlyList<string>? excluded = null) =>
        source.Candidates(folder, query, excluded ?? [], CancellationToken.None).ToList();

    // Creates a directory link (a junction or a symbolic link) for a test, and says whether it could be created. A link needs Developer Mode or
    // administrator rights on Windows, and a test that cannot create one returns early, as the other link tests do.
    private static bool TryCreateDirectoryLink(string target, string link)
    {
        Directory.CreateDirectory(target);
        try
        {
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private static IEnumerable<string> Walked(string folder) =>
        FolderWalk.Default.Candidates(folder, FuzzyQuery.Parse("a"), [], CancellationToken.None).Select(e => e.FullPath);
}
