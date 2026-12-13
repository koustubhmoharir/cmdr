using Shared.Core;
using Shared.Core.Tests.Config;

namespace Shared.Core.Tests.Files;

/// <summary>Listing one folder: the entries, their details, links, and the failures that are reported in <see cref="FolderContents.Error"/>.</summary>
public class FolderListingTests
{
    [Fact]
    public void ListsHiddenAndSystemEntries_AsWellAsVisibleOnes()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("visible.txt"), "v");
        File.WriteAllText(dir.File(".hidden"), "h");
        Directory.CreateDirectory(dir.File("folder"));

        FolderContents contents = FolderListing.Read(dir.Path);

        Assert.Null(contents.Error);
        Assert.Equal(
            new[] { ".hidden", "folder", "visible.txt" },
            contents.Entries.Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void FileHasSizeAndLocalModifiedTime_FolderHasNoSize()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("five.txt"), "12345");
        File.SetLastWriteTime(dir.File("five.txt"), new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Local));
        Directory.CreateDirectory(dir.File("sub"));

        FolderContents contents = FolderListing.Read(dir.Path);

        FolderEntry file = contents.Entries.Single(e => e.Name == "five.txt");
        Assert.False(file.IsFolder);
        Assert.Equal(5, file.Size);
        Assert.Equal(new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Local), file.Modified);
        Assert.Equal(dir.File("five.txt"), file.FullPath);

        FolderEntry folder = contents.Entries.Single(e => e.Name == "sub");
        Assert.True(folder.IsFolder);
        Assert.False(folder.IsReparsePoint);
        Assert.Null(folder.Size);
        Assert.NotNull(folder.Modified);
    }

    [Fact]
    public void FolderEntry_ExtensionIsTheNameExtension_AndEmptyForAFolder()
    {
        var file = new FolderEntry("archive.tar.gz", "/x/archive.tar.gz", false, false, 1, null);
        var folder = new FolderEntry("dir.name", "/x/dir.name", true, false, null, null);

        Assert.Equal(".gz", file.Extension);
        Assert.Equal("", folder.Extension);
    }

    [Fact]
    public void EmptyFolder_HasNoError_AndUnreadableFolder_HasOne()
    {
        if (!OperatingSystem.IsLinux() || UnixOwnership.IsRoot) return;

        using var dir = new TempDir();
        string empty = dir.File("empty");
        string locked = dir.File("locked");
        Directory.CreateDirectory(empty);
        Directory.CreateDirectory(locked);
        File.WriteAllText(Path.Combine(locked, "inside.txt"), "x");
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            FolderContents emptyContents = FolderListing.Read(empty);
            FolderContents lockedContents = FolderListing.Read(locked);

            Assert.Null(emptyContents.Error);
            Assert.Empty(emptyContents.Entries);
            Assert.NotNull(lockedContents.Error);
            Assert.Empty(lockedContents.Entries);
            Assert.False(FolderListing.CanRead(locked));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void FolderWithReadButNoExecute_ListsItsNames_WithNullDetails()
    {
        if (!OperatingSystem.IsLinux() || UnixOwnership.IsRoot) return;

        using var dir = new TempDir();
        string folder = dir.File("readable-only");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a.txt"), "abc");
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        try
        {
            FolderContents contents = FolderListing.Read(folder);

            Assert.Null(contents.Error);
            Assert.Equal(["a.txt", "sub"], contents.Entries.Select(e => e.Name).Order(StringComparer.Ordinal));
            Assert.All(contents.Entries, e => Assert.Null(e.Size));
            Assert.All(contents.Entries, e => Assert.Null(e.Modified));
            Assert.True(contents.Entries.Single(e => e.Name == "sub").IsFolder);
            Assert.True(FolderListing.CanRead(folder));
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void BrokenLink_IsListedAsAFileWithNoSize()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        File.CreateSymbolicLink(dir.File("broken"), "does-not-exist");

        FolderEntry entry = Assert.Single(FolderListing.Read(dir.Path).Entries);

        Assert.Equal("broken", entry.Name);
        Assert.False(entry.IsFolder);
        Assert.True(entry.IsReparsePoint);
        Assert.Null(entry.Size);
    }

    [Fact]
    public void LinkToFolder_IsListedAsAFolderAndAReparsePoint()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("real"));
        File.WriteAllText(dir.File(Path.Combine("real", "inside.txt")), "x");
        File.CreateSymbolicLink(dir.File("dirlink"), "real");

        FolderEntry entry = FolderListing.Read(dir.Path).Entries.Single(e => e.Name == "dirlink");

        Assert.True(entry.IsFolder);
        Assert.True(entry.IsReparsePoint);
        Assert.Null(entry.Size);
    }

    [Fact]
    public void LinkToFile_HasTheSizeOfTheFileItPointsTo()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        File.WriteAllText(dir.File("target.txt"), "12345");
        File.CreateSymbolicLink(dir.File("filelink"), "target.txt");

        FolderEntry entry = FolderListing.Read(dir.Path).Entries.Single(e => e.Name == "filelink");

        Assert.False(entry.IsFolder);
        Assert.True(entry.IsReparsePoint);
        Assert.Equal(5, entry.Size);
    }

    [Fact]
    public void MissingFolder_ReportsAnError_AndDoesNotThrow()
    {
        using var dir = new TempDir();

        FolderContents contents = FolderListing.Read(dir.File("missing"));

        Assert.NotNull(contents.Error);
        Assert.Contains("does not exist", contents.Error);
        Assert.Empty(contents.Entries);
    }

    [Fact]
    public void FileGivenAsFolder_ReportsAnError()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("file.txt"), "x");

        FolderContents contents = FolderListing.Read(dir.File("file.txt"));

        Assert.NotNull(contents.Error);
        Assert.Contains("is a file", contents.Error);
    }

    [Fact]
    public void InvalidPath_ReportsAnError_AndDoesNotThrow()
    {
        FolderContents contents = FolderListing.Read("bad\0name");

        Assert.NotNull(contents.Error);
        Assert.Empty(contents.Entries);
    }

    [Fact]
    public void Read_ThrowsOperationCanceled_WhenCancellationIsRequested()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "x");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => FolderListing.Read(dir.Path, cancellation.Token));
    }

    [Fact]
    public void CanRead_IsTrueForAReadableFolder_AndFalseForAFileMissingOrInvalid()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("file.txt"), "x");

        Assert.True(FolderListing.CanRead(dir.Path));
        Assert.False(FolderListing.CanRead(dir.File("file.txt")));
        Assert.False(FolderListing.CanRead(dir.File("missing")));
        Assert.False(FolderListing.CanRead("bad\0name"));
    }

    [Fact]
    public void CanRead_IsFalseForAnUnreadableFolder()
    {
        if (!OperatingSystem.IsLinux() || UnixOwnership.IsRoot) return;

        using var dir = new TempDir();
        string locked = dir.File("locked");
        Directory.CreateDirectory(locked);
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            Assert.False(FolderListing.CanRead(locked));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void NearestReadable_IsTheFolder_WhenItCanBeRead()
    {
        using var dir = new TempDir();

        Assert.Equal(dir.Path, FolderListing.NearestReadable(dir.Path, dir.File("elsewhere")));
    }

    [Fact]
    public void NearestReadable_IsTheNearestReadableAncestor_WhenTheFolderIsMissing()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("file.txt"), "x");

        Assert.Equal(dir.Path, FolderListing.NearestReadable(dir.File(Path.Combine("missing", "deeper")), dir.File("elsewhere-missing")));
        Assert.Equal(dir.Path, FolderListing.NearestReadable(dir.File(Path.Combine("file.txt", "child")), "bad\0name"));
    }

    [Fact]
    public void NearestReadable_SkipsAnUnreadableFolder_ToItsReadableAncestor()
    {
        if (!OperatingSystem.IsLinux() || UnixOwnership.IsRoot) return;

        using var dir = new TempDir();
        string locked = dir.File("locked");
        Directory.CreateDirectory(Path.Combine(locked, "child"));
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            Assert.Equal(dir.Path, FolderListing.NearestReadable(Path.Combine(locked, "child"), "bad\0name"));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void NearestReadable_UsesTheFallback_WhenThePathIsInvalid()
    {
        using var dir = new TempDir();

        Assert.Equal(dir.Path, FolderListing.NearestReadable("bad\0name", dir.Path));
        Assert.Null(FolderListing.NearestReadable("bad\0name", "bad\0fallback"));
        Assert.Null(FolderListing.NearestReadable("bad\0name", dir.File("missing")));
    }
}
