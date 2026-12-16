using Shared.Core;
using Shared.Core.Tests.Config;

namespace Shared.Core.Tests.Files;

/// <summary>An Everything API that answers each search with the given function, and records the searches it was asked.</summary>
internal sealed class FakeEverything : IEverythingApi
{
    /// <summary>FILE_ATTRIBUTE_DIRECTORY, as an item of a folder has it.</summary>
    public const uint FolderAttribute = 0x10;

    /// <summary>FILE_ATTRIBUTE_ARCHIVE, as an item of a file has it.</summary>
    public const uint FileAttribute = 0x20;

    /// <summary>FILE_ATTRIBUTE_REPARSE_POINT, which a link has as well as the attributes of its target.</summary>
    public const uint LinkAttribute = 0x400;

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

    public EverythingSearchResult Search(string search, int maxResults)
    {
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
            new EverythingItem(dir.File("docs"), FakeEverything.FolderAttribute),
            new EverythingItem(dir.File(Path.Combine("docs", "report.txt")), FakeEverything.FileAttribute),
            new EverythingItem(dir.File("notes.md"), FakeEverything.FileAttribute),
            new EverythingItem(Path.Combine(Path.GetTempPath(), "elsewhere", "x.txt"), FakeEverything.FileAttribute));

        List<FolderEntry> entries = Candidates(new EverythingSource(fake, FolderWalk.Default), dir.Path, FuzzyQuery.Parse("r"));

        Assert.Equal(new[] { "docs", "report.txt", "notes.md" }, entries.Select(e => e.Name));
        Assert.True(entries[0].IsFolder);
        Assert.False(entries[1].IsFolder);
        Assert.Equal(dir.File(Path.Combine("docs", "report.txt")), entries[1].FullPath);
        Assert.All(entries, e => Assert.Null(e.Size));
    }

    [Fact]
    public void Candidates_TakeTheFolderAndLinkFlagsFromTheAttributes_AndDoNotLookAnythingUpOnDisk()
    {
        string missing = Path.Combine(Path.GetTempPath(), "everything-missing-" + Guid.NewGuid().ToString("N"));
        var fake = FakeEverything.Index(
            new EverythingItem(Path.Combine(missing, "folder"), FakeEverything.FolderAttribute),
            new EverythingItem(Path.Combine(missing, "file.txt"), FakeEverything.FileAttribute),
            new EverythingItem(Path.Combine(missing, "link.txt"), FakeEverything.LinkAttribute | FakeEverything.FileAttribute),
            new EverythingItem(Path.Combine(missing, "linked-folder"), FakeEverything.LinkAttribute | FakeEverything.FolderAttribute));

        List<FolderEntry> entries = Candidates(new EverythingSource(fake, FolderWalk.Default), missing, FuzzyQuery.Parse("f"));

        Assert.Equal(new[] { "folder", "file.txt", "link.txt", "linked-folder" }, entries.Select(e => e.Name));
        Assert.Equal(new[] { true, false, false, true }, entries.Select(e => e.IsFolder));
        Assert.Equal(new[] { false, false, true, true }, entries.Select(e => e.IsReparsePoint));
        Assert.Equal(Path.Combine(missing, "linked-folder"), entries[3].FullPath);
        Assert.All(entries, e => Assert.Null(e.Size));
        Assert.False(Directory.Exists(missing), "the candidates must not create or look up the folder");
    }

    [Fact]
    public void Candidates_TreatAnItemWithoutAttributesAsAFileThatIsNotALink()
    {
        string missing = Path.Combine(Path.GetTempPath(), "everything-noattributes-" + Guid.NewGuid().ToString("N"));
        var fake = FakeEverything.Index(new EverythingItem(Path.Combine(missing, "unknown"), Attributes: null));

        FolderEntry entry = Assert.Single(Candidates(new EverythingSource(fake, FolderWalk.Default), missing, FuzzyQuery.Parse("u")));

        Assert.Equal("unknown", entry.Name);
        Assert.False(entry.IsFolder);
        Assert.False(entry.IsReparsePoint);
    }

    [Fact]
    public void Candidates_KeepAnIndexedEntryThatIsNoLongerOnDisk()
    {
        using var dir = new TempDir();
        var fake = FakeEverything.Index(new EverythingItem(dir.File("deleted.txt"), FakeEverything.FileAttribute));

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
            new EverythingItem(dir.File("skip"), FakeEverything.FolderAttribute),
            new EverythingItem(dir.File(Path.Combine("skip", "hidden.txt")), FakeEverything.FileAttribute),
            new EverythingItem(dir.File("shown.txt"), FakeEverything.FileAttribute));

        List<FolderEntry> entries = Candidates(new EverythingSource(fake, FolderWalk.Default), dir.Path, FuzzyQuery.Parse("x"), [dir.File("skip")]);

        Assert.Equal(new[] { "skip", "shown.txt" }, entries.Select(e => e.Name));
    }

    [Fact]
    public void Candidates_AskForTheIndexFirstAndThenForTheWordsUpToTheCap()
    {
        using var dir = new TempDir();
        var fake = FakeEverything.Index(new EverythingItem(dir.File("a.txt"), FakeEverything.FileAttribute));
        FuzzyQuery query = FuzzyQuery.Parse("ax");

        Candidates(new EverythingSource(fake, FolderWalk.Default), dir.Path, query);

        Assert.Equal(2, fake.Calls.Count);
        Assert.Equal((EverythingSearch.Folder(dir.Path), 1), fake.Calls[0]);
        Assert.Equal((EverythingSearch.Build(dir.Path, query), EverythingSource.MaxCandidates), fake.Calls[1]);
    }

    [Fact]
    public void SourceNote_SaysViaEverything_WhenTheIndexGaveTheCandidates()
    {
        using var dir = new TempDir();
        var source = new EverythingSource(FakeEverything.Index(new EverythingItem(dir.File("a.txt"), FakeEverything.FileAttribute)), FolderWalk.Default);

        Assert.Null(source.SourceNote);
        Candidates(source, dir.Path, FuzzyQuery.Parse("a"));

        Assert.Equal("via Everything", source.SourceNote);
    }

    [Fact]
    public void SourceNote_SaysTheCapWhenTheIndexHadMoreCandidates()
    {
        using var dir = new TempDir();
        var one = new[] { new EverythingItem(dir.File("a.txt"), FakeEverything.FileAttribute) };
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
        Assert.Single(fake.Calls);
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
    public void Fallback_WalksWhenTheSearchFailsAfterTheIndexCheck()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "x");
        var fake = new FakeEverything((_, max) => max == 1
            ? new EverythingSearchResult(1, [new EverythingItem(dir.File("a.txt"), FakeEverything.FileAttribute)])
            : throw new EverythingException(7));
        var source = new EverythingSource(fake, FolderWalk.Default);

        List<FolderEntry> entries = Candidates(source, dir.Path, FuzzyQuery.Parse("a"));

        Assert.Equal(Walked(dir.Path), entries.Select(e => e.FullPath));
        Assert.Null(source.SourceNote);
    }

    [Fact]
    public void Candidates_StopWhenCancelled()
    {
        using var dir = new TempDir();
        var source = new EverythingSource(FakeEverything.Index(), FolderWalk.Default);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() => source.Candidates(dir.Path, FuzzyQuery.Parse("a"), [], cancelled.Token).ToList());
    }

    private static List<FolderEntry> Candidates(IFileCandidateSource source, string folder, FuzzyQuery query, IReadOnlyList<string>? excluded = null) =>
        source.Candidates(folder, query, excluded ?? [], CancellationToken.None).ToList();

    private static IEnumerable<string> Walked(string folder) =>
        FolderWalk.Default.Candidates(folder, FuzzyQuery.Parse("a"), [], CancellationToken.None).Select(e => e.FullPath);
}
