using Shared.Core.Tests.Config;

namespace Shared.Core.Tests.Text;

/// <summary>
/// <see cref="FileStat"/>: the stat of an existing file, of a missing file, and the failure for a folder. The expected values come from
/// the file system APIs, not from the code under test.
/// </summary>
public sealed class FileStatTests
{
    [Fact]
    public void Read_ExistingFile_ReportsLengthAndWriteTime()
    {
        using var dir = new TempDir();
        string path = dir.File("notes.txt");
        File.WriteAllBytes(path, "one\r\ntwo\r\n"u8.ToArray());

        FileStat stat = FileStat.Read(path);

        Assert.Equal(10, stat.Length);
        Assert.Equal(new FileInfo(path).LastWriteTimeUtc, stat.LastWriteUtc);
        Assert.NotEqual(FileStat.Missing, stat);
    }

    [Fact]
    public void Read_SameFileTwice_IsEqual()
    {
        using var dir = new TempDir();
        string path = dir.File("notes.txt");
        File.WriteAllText(path, "content");

        Assert.Equal(FileStat.Read(path), FileStat.Read(path));
    }

    [Fact]
    public void Read_ChangedLength_IsNotEqual()
    {
        using var dir = new TempDir();
        string path = dir.File("notes.txt");
        File.WriteAllText(path, "content");
        FileStat before = FileStat.Read(path);

        File.WriteAllText(path, "content and more");

        Assert.NotEqual(before, FileStat.Read(path));
    }

    [Fact]
    public void Read_MissingFile_IsMissing()
    {
        using var dir = new TempDir();

        FileStat stat = FileStat.Read(dir.File("absent.txt"));

        // The write time of a missing file is the file system's epoch, not default: only the length and identity are the missing state.
        Assert.Equal(-1, stat.Length);
        Assert.Null(stat.Identity);
        Assert.Equal(-1, FileStat.Missing.Length);
    }

    [Fact]
    public void Read_Folder_ThrowsTextFileExceptionWithThePath()
    {
        using var dir = new TempDir();
        string folder = dir.Path;

        TextFileException error = Assert.Throws<TextFileException>(() => FileStat.Read(folder));

        Assert.Equal(folder, error.Path);
        Assert.Contains("is a folder", error.Message);
    }
}
