using Shared.Core;
using Shared.Core.Tests.Config;

namespace Shared.Core.Tests.Files;

/// <summary>
/// Creating, renaming and deleting. Each test checks the result on disk, not just the return value, and a link's target is checked
/// after every operation that touches a link.
/// </summary>
public class FileOperationsTests
{
    [Fact]
    public void CreateItem_RejectsInvalidNamesAndBrokenLinksBeforeCreating()
    {
        using var dir = new TempDir();
        string invalid = Path.Join(dir.Path, "missing", "   ");
        Assert.Throws<FileOperationException>(() => FileOperations.CreateItem(invalid, false, true));
        Assert.False(Directory.Exists(dir.File("missing")));
        if (OperatingSystem.IsWindows()) return;
        string link = dir.File("broken");
        File.CreateSymbolicLink(link, dir.File("absent"));
        Assert.Throws<FileOperationException>(() => FileOperations.CreateItem(link, false, true));
        Assert.Throws<FileOperationException>(() => FileOperations.CreateItem(Path.Join(link, "child"), true, true));
        Assert.NotNull(new FileInfo(link).LinkTarget);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CreateItem_CreatesNestedItemOnlyWhenAllowed(bool folder)
    {
        using var dir = new TempDir();
        string path = Path.Join(dir.Path, "missing", "item");
        Assert.Throws<FileOperationException>(() => FileOperations.CreateItem(path, folder, false));
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
        Assert.Equal(path, FileOperations.CreateItem(path, folder, true));
        Assert.Equal(folder, Directory.Exists(path));
        Assert.Equal(!folder, File.Exists(path));
        Assert.Throws<FileOperationException>(() => FileOperations.CreateItem(path, folder, true));
    }

    [Fact]
    public void CreateItem_RejectsConflictingParentBeforeCreating()
    {
        using var dir = new TempDir();
        string parent = dir.File("file");
        File.WriteAllText(parent, "keep");
        Assert.Throws<FileOperationException>(() => FileOperations.CreateItem(Path.Join(parent, "child"), false, true));
        Assert.Equal("keep", File.ReadAllText(parent));
    }

    [Theory]
    [InlineData("", true, false)]
    [InlineData("", false, false)]
    [InlineData("   ", true, false)]
    [InlineData("   ", false, false)]
    [InlineData(".", true, false)]
    [InlineData(".", false, false)]
    [InlineData("..", true, false)]
    [InlineData("..", false, false)]
    [InlineData("a/b", true, false)]
    [InlineData("a/b", false, false)]
    [InlineData("a\0b", true, false)]
    [InlineData("a\0b", false, false)]
    [InlineData("ok name.txt", true, true)]
    [InlineData("ok name.txt", false, true)]
    [InlineData("report-2026.final", true, true)]
    [InlineData("report-2026.final", false, true)]
    [InlineData("trailing.", true, false)]
    [InlineData("trailing.", false, true)]
    [InlineData("trailing ", true, false)]
    [InlineData("trailing ", false, true)]
    [InlineData("CON", true, false)]
    [InlineData("CON", false, true)]
    [InlineData("con", true, false)]
    [InlineData("con.txt", true, false)]
    [InlineData("con.txt", false, true)]
    [InlineData("NUL .txt", true, false)]
    [InlineData("NUL .txt", false, true)]
    [InlineData("aux  .log", true, false)]
    [InlineData("PRN", true, false)]
    [InlineData("COM0", true, false)]
    [InlineData("COM1.txt", true, false)]
    [InlineData("LPT9", true, false)]
    [InlineData("COM¹", true, false)]
    [InlineData("LPT².bak", true, false)]
    [InlineData("COM³", true, false)]
    [InlineData("COM³", false, true)]
    [InlineData("CONSOLE", true, true)]
    [InlineData("COM10", true, true)]
    [InlineData("LPT10.txt", true, true)]
    [InlineData("nul1", true, true)]
    [InlineData("a<b", true, false)]
    [InlineData("a<b", false, true)]
    [InlineData("a>b", true, false)]
    [InlineData("a:b", true, false)]
    [InlineData("a\"b", true, false)]
    [InlineData("a|b", true, false)]
    [InlineData("a?b", true, false)]
    [InlineData("a*b", true, false)]
    [InlineData("a\\b", true, false)]
    [InlineData("a\\b", false, true)]
    [InlineData("tab\there", true, false)]
    [InlineData("tab\there", false, true)]
    [InlineData("bell\u0007", true, false)]
    public void CheckName_FollowsTheWindowsRulesOnlyWhenAskedTo(string name, bool windows, bool usable)
    {
        string? problem = FileOperations.CheckName(name, windows);

        Assert.Equal(usable, problem is null);
    }

    [Fact]
    public void CreateFolder_CreatesTheFolder_AndReturnsItsPath()
    {
        using var dir = new TempDir();

        string created = FileOperations.CreateFolder(dir.Path, "new folder");

        Assert.Equal(dir.File("new folder"), created);
        Assert.True(Directory.Exists(dir.File("new folder")));
    }

    [Fact]
    public void CreateFolder_DoesNotCreateMissingParents()
    {
        using var dir = new TempDir();

        FileOperationException ex = Assert.Throws<FileOperationException>(() => FileOperations.CreateFolder(dir.File("missing"), "child"));

        Assert.False(Directory.Exists(dir.File("missing")));
        Assert.Equal(dir.File("missing"), ex.Path);
        Assert.Contains("missing", ex.Message);
    }

    [Fact]
    public void CreateFolder_RefusesAParentThatIsAFile()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("file"), "keep");

        Assert.Throws<FileOperationException>(() => FileOperations.CreateFolder(dir.File("file"), "child"));

        Assert.Equal("keep", File.ReadAllText(dir.File("file")));
        Assert.False(Directory.Exists(dir.File("file")));
    }

    [Fact]
    public void CreateFolder_RefusesANameThatIsTakenByAFileOrAFolder()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("taken.txt"), "keep");
        Directory.CreateDirectory(dir.File("taken-dir"));
        File.WriteAllText(dir.File(Path.Combine("taken-dir", "inside.txt")), "inside");

        FileOperationException fileEx = Assert.Throws<FileOperationException>(() => FileOperations.CreateFolder(dir.Path, "taken.txt"));
        FileOperationException dirEx = Assert.Throws<FileOperationException>(() => FileOperations.CreateFolder(dir.Path, "taken-dir"));

        Assert.Contains("already exists", fileEx.Message);
        Assert.Contains("already exists", dirEx.Message);
        Assert.Equal("keep", File.ReadAllText(dir.File("taken.txt")));
        Assert.Equal("inside", File.ReadAllText(dir.File(Path.Combine("taken-dir", "inside.txt"))));
    }

    [Fact]
    public void CreateFolder_RefusesANameThatIsTakenByABrokenLink()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        File.CreateSymbolicLink(dir.File("broken"), "nowhere");

        Assert.Throws<FileOperationException>(() => FileOperations.CreateFolder(dir.Path, "broken"));

        Assert.Equal("nowhere", new FileInfo(dir.File("broken")).LinkTarget);
    }

    [Fact]
    public void CreateFolder_RejectsAnInvalidName_WithoutCreatingAnything()
    {
        using var dir = new TempDir();

        Assert.Throws<FileOperationException>(() => FileOperations.CreateFolder(dir.Path, "a/b"));
        Assert.Throws<FileOperationException>(() => FileOperations.CreateFolder(dir.Path, ".."));
        Assert.Empty(Directory.GetFileSystemEntries(dir.Path));
    }

    [Fact]
    public void CreateFolder_WrapsAFileSystemRefusal_WithTheCause()
    {
        if (!OperatingSystem.IsLinux() || UnixOwnership.IsRoot) return;

        using var dir = new TempDir();
        string readOnly = dir.File("read-only");
        Directory.CreateDirectory(readOnly);
        File.SetUnixFileMode(readOnly, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            FileOperationException ex = Assert.Throws<FileOperationException>(() => FileOperations.CreateFolder(readOnly, "child"));

            Assert.NotNull(ex.InnerException);
            Assert.False(Directory.Exists(dir.File(Path.Combine("read-only", "child"))));
        }
        finally
        {
            File.SetUnixFileMode(readOnly, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void Rename_RenamesAFile_AndKeepsItsContent()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("old.txt"), "content");

        string result = FileOperations.Rename(dir.File("old.txt"), "new.txt");

        Assert.Equal(dir.File("new.txt"), result);
        Assert.False(File.Exists(dir.File("old.txt")));
        Assert.Equal("content", File.ReadAllText(dir.File("new.txt")));
    }

    [Fact]
    public void Rename_ToTheSameName_IsANoOp()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("same.txt"), "content");

        string result = FileOperations.Rename(dir.File("same.txt"), "same.txt");

        Assert.Equal(dir.File("same.txt"), result);
        Assert.Equal("content", File.ReadAllText(dir.File("same.txt")));
    }

    [Fact]
    public void Rename_RenamesAFolder_WithItsContents()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("old"));
        File.WriteAllText(dir.File(Path.Combine("old", "inside.txt")), "inside");

        string result = FileOperations.Rename(dir.File("old"), "new");

        Assert.Equal(dir.File("new"), result);
        Assert.False(Directory.Exists(dir.File("old")));
        Assert.Equal("inside", File.ReadAllText(dir.File(Path.Combine("new", "inside.txt"))));
    }

    [Fact]
    public void Rename_RefusesToOverwriteAFile()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "A");
        File.WriteAllText(dir.File("b.txt"), "B");

        Assert.Throws<FileOperationException>(() => FileOperations.Rename(dir.File("a.txt"), "b.txt"));

        Assert.Equal("A", File.ReadAllText(dir.File("a.txt")));
        Assert.Equal("B", File.ReadAllText(dir.File("b.txt")));
    }

    [Fact]
    public void Rename_RefusesToReplaceAnEmptyFolder()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("source"));
        File.WriteAllText(dir.File(Path.Combine("source", "s.txt")), "S");
        Directory.CreateDirectory(dir.File("empty"));

        Assert.Throws<FileOperationException>(() => FileOperations.Rename(dir.File("source"), "empty"));

        Assert.Equal("S", File.ReadAllText(dir.File(Path.Combine("source", "s.txt"))));
        Assert.True(Directory.Exists(dir.File("empty")));
    }

    [Fact]
    public void Rename_RefusesToReplaceABrokenLink()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "A");
        File.CreateSymbolicLink(dir.File("broken"), "nowhere");

        Assert.Throws<FileOperationException>(() => FileOperations.Rename(dir.File("a.txt"), "broken"));

        Assert.Equal("A", File.ReadAllText(dir.File("a.txt")));
        Assert.Equal("nowhere", new FileInfo(dir.File("broken")).LinkTarget);
    }

    [Fact]
    public void Rename_OfAMissingItem_IsAnError()
    {
        using var dir = new TempDir();

        FileOperationException ex = Assert.Throws<FileOperationException>(() => FileOperations.Rename(dir.File("missing"), "x"));

        Assert.Equal(dir.File("missing"), ex.Path);
    }

    [Fact]
    public void Rename_OfARoot_IsAnError()
    {
        Assert.Throws<FileOperationException>(() => FileOperations.Rename(Path.GetPathRoot(Path.GetFullPath("."))!, "x"));
    }

    [Fact]
    public void Rename_WithAnInvalidName_IsAnErrorAndLeavesTheItem()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("keep.txt"), "K");

        Assert.Throws<FileOperationException>(() => FileOperations.Rename(dir.File("keep.txt"), "bad/name"));

        Assert.Equal("K", File.ReadAllText(dir.File("keep.txt")));
    }

    [Fact]
    public void Rename_IgnoresATrailingSeparator()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("folder"));
        File.WriteAllText(dir.File(Path.Combine("folder", "f.txt")), "F");

        string result = FileOperations.Rename(dir.File("folder") + Path.DirectorySeparatorChar, "renamed");

        Assert.Equal(dir.File("renamed"), result);
        Assert.Equal("F", File.ReadAllText(dir.File(Path.Combine("renamed", "f.txt"))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rename_DoesNotReplaceWhatAppearsAfterTheCheck(bool folder)
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        string source = dir.File("mine");
        if (folder) Directory.CreateDirectory(source);
        else File.WriteAllText(source, "mine");

        FileOperations.BeforeRename.Value = target =>
        {
            if (folder) Directory.CreateDirectory(target);
            else File.WriteAllText(target, "theirs");
        };
        FileOperationException error;
        try
        {
            error = Assert.Throws<FileOperationException>(() => FileOperations.Rename(source, "theirs"));
        }
        finally
        {
            FileOperations.BeforeRename.Value = null;
        }

        Assert.True(error.IsRenameCollision);
        Assert.True(Path.Exists(source));
        if (!folder) Assert.Equal("theirs", File.ReadAllText(dir.File("theirs")));
    }

    [Fact]
    public void Rename_ChangesOnlyTheCaseOfAName()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("notes.txt"), "N");

        string result = FileOperations.Rename(dir.File("notes.txt"), "Notes.txt");

        Assert.Equal(dir.File("Notes.txt"), result);
        string[] names = Directory.GetFileSystemEntries(dir.Path).Select(p => Path.GetFileName(p)).ToArray();
        Assert.Equal(["Notes.txt"], names);
        Assert.Equal("N", File.ReadAllText(dir.File("Notes.txt")));
    }

    [Fact]
    public void Rename_CaseOnly_IsRefused_WhenAnotherItemHasTheExactName()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "1");
        File.WriteAllText(dir.File("A.txt"), "2");

        Assert.Throws<FileOperationException>(() => FileOperations.Rename(dir.File("a.txt"), "A.txt"));

        Assert.Equal("1", File.ReadAllText(dir.File("a.txt")));
        Assert.Equal("2", File.ReadAllText(dir.File("A.txt")));
    }

    [Fact]
    public void Rename_OfALink_RenamesTheLink_AndLeavesItsTargetAlone()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        File.WriteAllText(dir.File("target.txt"), "T");
        File.CreateSymbolicLink(dir.File("link"), "target.txt");

        string result = FileOperations.Rename(dir.File("link"), "moved");

        Assert.Equal(dir.File("moved"), result);
        Assert.Null(new FileInfo(dir.File("link")).LinkTarget);
        Assert.Equal("target.txt", new FileInfo(dir.File("moved")).LinkTarget);
        Assert.Equal("T", File.ReadAllText(dir.File("target.txt")));
    }

    [Fact]
    public void Rename_OfALinkToAFolder_RenamesTheLink_AndKeepsTheFolderAndItsContents()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("real"));
        File.WriteAllText(dir.File(Path.Combine("real", "f.txt")), "F");
        File.CreateSymbolicLink(dir.File("dirlink"), "real");

        string result = FileOperations.Rename(dir.File("dirlink"), "dirmoved");

        Assert.Equal(dir.File("dirmoved"), result);
        Assert.Equal("real", new FileInfo(dir.File("dirmoved")).LinkTarget);
        Assert.Equal("F", File.ReadAllText(dir.File(Path.Combine("real", "f.txt"))));
    }

    [Fact]
    public void Rename_OfALinkToAFolder_WithATrailingSeparator_RenamesTheLinkOnly()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("real"));
        File.WriteAllText(dir.File(Path.Combine("real", "f.txt")), "F");
        File.CreateSymbolicLink(dir.File("dirlink"), "real");

        string result = FileOperations.Rename(dir.File("dirlink") + Path.DirectorySeparatorChar, "again");

        Assert.Equal(dir.File("again"), result);
        Assert.Equal("real", new FileInfo(dir.File("again")).LinkTarget);
        Assert.Equal("F", File.ReadAllText(dir.File(Path.Combine("real", "f.txt"))));
    }

    [Fact]
    public void Rename_OfABrokenLink_KeepsItsTarget()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        File.CreateSymbolicLink(dir.File("broken"), "nowhere");

        string result = FileOperations.Rename(dir.File("broken"), "still-broken");

        Assert.Equal(dir.File("still-broken"), result);
        Assert.Equal("nowhere", new FileInfo(dir.File("still-broken")).LinkTarget);
    }

    [Fact]
    public void Delete_RemovesAFile()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("gone.txt"), "x");

        FileOperations.Delete(dir.File("gone.txt"));

        Assert.False(File.Exists(dir.File("gone.txt")));
    }

    [Fact]
    public void Delete_RemovesAFolder_WithEverythingInIt()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File(Path.Combine("tree", "branch")));
        File.WriteAllText(dir.File(Path.Combine("tree", "branch", "leaf.txt")), "x");

        FileOperations.Delete(dir.File("tree"));

        Assert.False(Directory.Exists(dir.File("tree")));
        Assert.Empty(Directory.GetFileSystemEntries(dir.Path));
    }

    [Fact]
    public void Delete_OfAFolder_WithATrailingSeparator_RemovesIt()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("tree"));
        File.WriteAllText(dir.File(Path.Combine("tree", "leaf.txt")), "x");

        FileOperations.Delete(dir.File("tree") + Path.DirectorySeparatorChar);

        Assert.False(Directory.Exists(dir.File("tree")));
    }

    [Fact]
    public void Delete_OfALinkToAFile_RemovesTheLink_AndKeepsTheFile()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        File.WriteAllText(dir.File("target.txt"), "T");
        File.CreateSymbolicLink(dir.File("link"), "target.txt");

        FileOperations.Delete(dir.File("link"));

        Assert.Null(new FileInfo(dir.File("link")).LinkTarget);
        Assert.False(File.Exists(dir.File("link")));
        Assert.Equal("T", File.ReadAllText(dir.File("target.txt")));
    }

    [Fact]
    public void Delete_OfALinkToAFolder_RemovesTheLink_AndKeepsTheFolderAndItsContents()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("real"));
        File.WriteAllText(dir.File(Path.Combine("real", "f.txt")), "F");
        File.CreateSymbolicLink(dir.File("dirlink"), "real");

        FileOperations.Delete(dir.File("dirlink"));

        Assert.Null(new FileInfo(dir.File("dirlink")).LinkTarget);
        Assert.Equal("F", File.ReadAllText(dir.File(Path.Combine("real", "f.txt"))));
    }

    [Fact]
    public void Delete_OfALinkToAFolder_WithATrailingSeparator_KeepsTheTargetsContents()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("real"));
        File.WriteAllText(dir.File(Path.Combine("real", "f.txt")), "F");
        File.CreateSymbolicLink(dir.File("dirlink"), "real");

        FileOperations.Delete(dir.File("dirlink") + Path.DirectorySeparatorChar);

        Assert.Null(new FileInfo(dir.File("dirlink")).LinkTarget);
        Assert.Equal("F", File.ReadAllText(dir.File(Path.Combine("real", "f.txt"))));
    }

    [Fact]
    public void Delete_OfAFolder_WithALinkInsideToOutside_KeepsTheOutsideItems()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("outside"));
        File.WriteAllText(dir.File(Path.Combine("outside", "keep.txt")), "K");
        Directory.CreateDirectory(dir.File("victim"));
        File.CreateSymbolicLink(dir.File(Path.Combine("victim", "out-dir")), dir.File("outside"));
        File.CreateSymbolicLink(dir.File(Path.Combine("victim", "out-file")), dir.File(Path.Combine("outside", "keep.txt")));
        File.CreateSymbolicLink(dir.File(Path.Combine("victim", "broken")), "nowhere");

        FileOperations.Delete(dir.File("victim"));

        Assert.False(Directory.Exists(dir.File("victim")));
        Assert.Equal("K", File.ReadAllText(dir.File(Path.Combine("outside", "keep.txt"))));
    }

    [Fact]
    public void Delete_OfABrokenLink_RemovesIt()
    {
        if (OperatingSystem.IsWindows()) return;

        using var dir = new TempDir();
        File.CreateSymbolicLink(dir.File("broken"), "nowhere");

        FileOperations.Delete(dir.File("broken"));

        Assert.Null(new FileInfo(dir.File("broken")).LinkTarget);
    }

    [Fact]
    public void Delete_OfAMissingItem_IsAnError()
    {
        using var dir = new TempDir();

        FileOperationException ex = Assert.Throws<FileOperationException>(() => FileOperations.Delete(dir.File("missing")));

        Assert.Equal(dir.File("missing"), ex.Path);
    }

    [Fact]
    public void Delete_OfARoot_IsAnError()
    {
        Assert.Throws<FileOperationException>(() => FileOperations.Delete(Path.GetPathRoot(Path.GetFullPath("."))!));
    }

    [Fact]
    public void DeleteAndRename_RefuseAPathThatResolvesToAnotherName()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File(Path.Combine("parent", "child")));
        string path = dir.File(Path.Combine("parent", "child", ".."));

        Assert.Throws<FileOperationException>(() => FileOperations.Delete(path));
        Assert.Throws<FileOperationException>(() => FileOperations.Rename(path, "other"));

        Assert.True(Directory.Exists(dir.File(Path.Combine("parent", "child"))));
    }

    [Fact]
    public void Rename_ChangesOnlyTheCaseOfAFolderName()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("docs"));
        File.WriteAllText(dir.File(Path.Combine("docs", "f.txt")), "F");

        FileOperations.Rename(dir.File("docs"), "Docs");

        Assert.Equal(["Docs"], Directory.GetFileSystemEntries(dir.Path).Select(p => Path.GetFileName(p)).ToArray());
        Assert.Equal("F", File.ReadAllText(dir.File(Path.Combine("Docs", "f.txt"))));
    }

    [Fact]
    public void Delete_OfAFolder_WithAnUnreadableSubfolder_IsAnError()
    {
        if (!OperatingSystem.IsLinux() || UnixOwnership.IsRoot) return;

        using var dir = new TempDir();
        string victim = dir.File("victim");
        Directory.CreateDirectory(Path.Combine(victim, "locked"));
        File.WriteAllText(Path.Combine(victim, "locked", "inside.txt"), "x");
        File.SetUnixFileMode(Path.Combine(victim, "locked"), UnixFileMode.None);
        try
        {
            FileOperationException ex = Assert.Throws<FileOperationException>(() => FileOperations.Delete(victim));

            Assert.NotNull(ex.InnerException);
            Assert.Contains("locked", ex.Message); // the item that failed, not only the folder that was asked for
        }
        finally
        {
            File.SetUnixFileMode(Path.Combine(victim, "locked"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
