using Shared.Core;

namespace Shared.Core.Tests.Files;

/// <summary>Name conflicts: the questions asked, the answers that apply to the rest, free names, and overwriting links.</summary>
public class FileJobConflictTests
{
    [Theory]
    [InlineData("a.txt", "a (2).txt")]
    [InlineData("archive.tar.gz", "archive.tar (2).gz")]
    [InlineData(".gitignore", ".gitignore (2)")]
    [InlineData(".bashrc.bak", ".bashrc (2).bak")]
    [InlineData("README", "README (2)")]
    [InlineData("name with spaces.md", "name with spaces (2).md")]
    public void KeepBoth_TakesTheFirstFreeName_BesideTheFile(string name, string expected)
    {
        using var work = new Work();
        Files.Write(work.At("src/" + name), "new");
        Files.Write(work.At("dst/" + name), "old");
        Files.Write(work.At("dst/" + expected), "taken");
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.KeepBoth, false) };
        string third = expected.Replace("(2)", "(3)");

        FileJobResult result = Job.Copy([work.At("src/" + name)], work.At("dst"), host);

        Assert.Equal(1, result.Done);
        Assert.Equal("new", Files.Read(work.At("dst/" + third)));
        Assert.Equal("old", Files.Read(work.At("dst/" + name)));
        Assert.Equal("taken", Files.Read(work.At("dst/" + expected)));
    }

    [Fact]
    public void KeepBoth_OnAFolder_PutsTheSuffixAtTheEnd()
    {
        using var work = new Work();
        Files.Write(work.At("src/dir.v2/inner.txt"), "inner");
        Files.Write(work.At("dst/dir.v2"), "a file, so the folder conflicts");
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.KeepBoth, false) };

        FileJobResult result = Job.Copy([work.At("src/dir.v2")], work.At("dst"), host);

        Assert.Equal(1, result.Done);
        Assert.Equal("inner", Files.Read(work.At("dst/dir.v2 (2)/inner.txt")));
        Assert.Equal("a file, so the folder conflicts", Files.Read(work.At("dst/dir.v2")));
        Assert.Single(host.Conflicts);
        Assert.True(host.Conflicts[0].IsFolderInvolved);
        Assert.False(host.Conflicts[0].CanOverwrite);
    }

    [Fact]
    public void Overwrite_ReplacesAFile_AndTheTemporaryFileIsGone()
    {
        using var work = new Work();
        Files.Write(work.At("src/a.txt"), "new");
        Files.Write(work.At("dst/a.txt"), "old");
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Overwrite, false) };

        FileJobResult result = Job.Copy([work.At("src/a.txt")], work.At("dst"), host);

        Assert.Equal(1, result.Done);
        Assert.Equal("new", Files.Read(work.At("dst/a.txt")));
        Assert.Equal("new", Files.Read(work.At("src/a.txt")));
        Assert.True(host.Conflicts[0].CanOverwrite);
        Assert.False(Files.HasTempFiles(work.At("dst")));
    }

    [Fact]
    public void Overwrite_ThroughALink_ReplacesTheLink_AndNeverItsTarget()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("src/t.txt"), "new");
        Files.Write(work.At("dst/other.txt"), "keep");
        File.CreateSymbolicLink(work.At("dst/t.txt"), "other.txt");
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Overwrite, false) };

        FileJobResult result = Job.Copy([work.At("src/t.txt")], work.At("dst"), host);

        Assert.Equal(1, result.Done);
        Assert.False(Files.IsLink(work.At("dst/t.txt")));
        Assert.Equal("new", Files.Read(work.At("dst/t.txt")));
        Assert.Equal("keep", Files.Read(work.At("dst/other.txt")));
        Assert.True(host.Conflicts[0].CanOverwrite);
    }

    [Fact]
    public void Overwrite_OfAFileByALink_ReplacesTheFile_AndLeavesTheLinkTargetAlone()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("src/l.txt"), "source");
        Files.Write(work.At("dst/keep/x.txt"), "x");
        File.CreateSymbolicLink(work.At("dst/l.txt"), work.At("dst/keep"));
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Overwrite, false) };

        FileJobResult result = Job.Copy([work.At("src/l.txt")], work.At("dst"), host);

        Assert.Equal(1, result.Done);
        Assert.Equal("source", Files.Read(work.At("dst/l.txt")));
        Assert.Equal("x", Files.Read(work.At("dst/keep/x.txt")));
        Assert.True(host.Conflicts[0].CanOverwrite);
    }

    [Fact]
    public void FileAgainstFolder_CannotBeOverwritten_InEitherDirection()
    {
        using var work = new Work();
        Files.Write(work.At("src/file.txt"), "file");
        Files.Write(work.At("dst/file.txt/inside.txt"), "inside");
        Files.Write(work.At("src/folder/x.txt"), "x");
        Files.Write(work.At("dst/folder"), "a file named folder");
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Overwrite, false) };

        FileJobResult result = Job.Copy([work.At("src/file.txt"), work.At("src/folder")], work.At("dst"), host);

        Assert.Equal(0, result.Done);
        Assert.Equal(2, result.Errors.Count);
        Assert.All(host.Conflicts, c => Assert.False(c.CanOverwrite));
        Assert.Equal("inside", Files.Read(work.At("dst/file.txt/inside.txt")));
        Assert.Equal("a file named folder", Files.Read(work.At("dst/folder")));
    }

    [Fact]
    public void FolderAgainstFolder_MergesWithoutAskingAboutTheFolder_ButAsksAboutEachClash()
    {
        using var work = new Work();
        Files.Write(work.At("src/dir/same.txt"), "from source");
        Files.Write(work.At("src/dir/only.txt"), "only");
        Files.Write(work.At("dst/dir/same.txt"), "from target");
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Skip, false) };

        FileJobResult result = Job.Copy([work.At("src/dir")], work.At("dst"), host);

        // A skip inside a merge leaves the folder partly copied, so it counts as skipped rather than done.
        Assert.Equal(0, result.Done);
        Assert.Equal(1, result.Skipped);
        Assert.Single(host.Conflicts);
        Assert.Equal(work.At("src/dir/same.txt"), host.Conflicts[0].Source);
        Assert.Equal("from target", Files.Read(work.At("dst/dir/same.txt")));
        Assert.Equal("only", Files.Read(work.At("dst/dir/only.txt")));
    }

    [Fact]
    public void ALinkToAFolder_CountsAsAFile_SoAFileOverItIsAllowed_AndAFolderOverItIsNot()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("src/x.txt"), "x");
        Directory.CreateDirectory(work.At("src/folder"));
        Files.Write(work.At("real/keep.txt"), "keep");
        Directory.CreateDirectory(work.At("dst"));
        File.CreateSymbolicLink(work.At("dst/x.txt"), work.At("real"));
        File.CreateSymbolicLink(work.At("dst/folder"), work.At("real"));
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Overwrite, false) };

        FileJobResult result = Job.Copy([work.At("src/x.txt"), work.At("src/folder")], work.At("dst"), host);

        Assert.Equal(1, result.Done);
        Assert.True(host.Conflicts[0].CanOverwrite);
        Assert.False(host.Conflicts[1].CanOverwrite);
        Assert.Equal("keep", Files.Read(work.At("real/keep.txt")));
        Assert.False(Files.IsLink(work.At("dst/x.txt")));
        Assert.True(Files.IsLink(work.At("dst/folder")));
    }

    [Fact]
    public void ForAllSkip_AppliesToTheLaterConflicts_WithoutAsking()
    {
        using var work = new Work();
        foreach (string name in new[] { "a.txt", "b.txt", "c.txt" })
        {
            Files.Write(work.At("src/" + name), name);
            Files.Write(work.At("dst/" + name), "existing");
        }

        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Skip, ForAll: true) };

        FileJobResult result = Job.Copy([work.At("src/a.txt"), work.At("src/b.txt"), work.At("src/c.txt")], work.At("dst"), host);

        Assert.Equal(0, result.Done);
        Assert.Equal(3, result.Skipped);
        Assert.Single(host.Conflicts);
        Assert.Equal("existing", Files.Read(work.At("dst/c.txt")));
    }

    [Fact]
    public void ForAllOverwrite_StillAsksWhereTheTargetCannotBeOverwritten()
    {
        using var work = new Work();
        Files.Write(work.At("src/a.txt"), "a");
        Files.Write(work.At("dst/a.txt"), "old a");
        Files.Write(work.At("src/folder/inside.txt"), "inside");
        Files.Write(work.At("dst/folder"), "a file");
        Files.Write(work.At("src/b.txt"), "b");
        Files.Write(work.At("dst/b.txt"), "old b");
        var answers = new Queue<ConflictAnswer>(
        [
            new ConflictAnswer(ConflictChoice.Overwrite, ForAll: true),
            new ConflictAnswer(ConflictChoice.Skip, ForAll: false),
        ]);
        var host = new ScriptedHost { Answer = _ => answers.Dequeue() };

        FileJobResult result = Job.Copy([work.At("src/a.txt"), work.At("src/folder"), work.At("src/b.txt")], work.At("dst"), host);

        Assert.Equal(2, host.Conflicts.Count);
        Assert.True(host.Conflicts[0].CanOverwrite);
        Assert.False(host.Conflicts[1].CanOverwrite);
        Assert.Equal("a", Files.Read(work.At("dst/a.txt")));
        Assert.Equal("a file", Files.Read(work.At("dst/folder")));
        Assert.Equal("b", Files.Read(work.At("dst/b.txt")));
        Assert.Equal(2, result.Done);
        Assert.Equal(1, result.Skipped);
    }

    [Fact]
    public void Overwrite_AnsweredWhereItIsNotAllowed_LeavesTheItemAlone()
    {
        using var work = new Work();
        Files.Write(work.At("src/folder/x.txt"), "x");
        Files.Write(work.At("dst/folder"), "a file");
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Overwrite, false) };

        FileJobResult result = Job.Copy([work.At("src/folder")], work.At("dst"), host);

        Assert.Equal(0, result.Done);
        Assert.Single(result.Errors);
        Assert.Equal("a file", Files.Read(work.At("dst/folder")));
    }

    [Fact]
    public void ConflictDetails_CarrySizesAndTimes_ForFilesAndNotForLinks()
    {
        using var work = new Work();
        Files.Write(work.At("src/a.txt"), "12345");
        Files.Write(work.At("dst/a.txt"), "1");
        var when = new DateTime(2021, 5, 6, 7, 8, 9, DateTimeKind.Local);
        File.SetLastWriteTime(work.At("dst/a.txt"), when);
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Skip, false) };

        Job.Copy([work.At("src/a.txt")], work.At("dst"), host);

        FileConflict conflict = Assert.Single(host.Conflicts);
        Assert.Equal(work.At("src/a.txt"), conflict.Source);
        Assert.Equal(work.At("dst/a.txt"), conflict.Target);
        Assert.Equal(5L, conflict.SourceSize);
        Assert.Equal(1L, conflict.TargetSize);
        Assert.Equal(when, conflict.TargetModified);
        Assert.NotNull(conflict.SourceModified);
        Assert.False(conflict.IsFolderInvolved);
        Assert.True(conflict.CanOverwrite);
    }

    [Fact]
    public void SameFileThroughAnotherPath_CannotBeOverwritten()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Files.Write(work.At("real/a.txt"), "a");
        Directory.CreateDirectory(work.At("dst"));
        File.CreateSymbolicLink(work.At("dst/a.txt"), work.At("real/a.txt"));
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Overwrite, false) };

        FileJobResult result = Job.Copy([work.At("real/a.txt")], work.At("dst"), host);

        Assert.False(host.Conflicts[0].CanOverwrite);
        Assert.Single(result.Errors);
        Assert.Equal("a", Files.Read(work.At("real/a.txt")));
    }

    [Fact]
    public void CancelAnswer_StopsTheJob_AndTheDoneItemsStay()
    {
        using var work = new Work();
        Files.Write(work.At("src/a.txt"), "a");
        Files.Write(work.At("src/b.txt"), "b");
        Files.Write(work.At("dst/b.txt"), "old");
        Directory.CreateDirectory(work.At("dst"));
        var host = new ScriptedHost { Answer = _ => new ConflictAnswer(ConflictChoice.Cancel, false) };

        FileJobResult result = Job.Copy([work.At("src/a.txt"), work.At("src/b.txt")], work.At("dst"), host);

        Assert.True(result.Cancelled);
        Assert.Equal(1, result.Done);
        Assert.Equal("a", Files.Read(work.At("dst/a.txt")));
        Assert.Equal("old", Files.Read(work.At("dst/b.txt")));
        Assert.False(Files.HasTempFiles(work.At("dst")));
    }
}
