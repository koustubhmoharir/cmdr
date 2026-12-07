using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Core.Tests.Csv;

namespace Csvedit.Core.Tests.Document;

public class ByteSourcesTests
{
    private static string NewPath() => Path.Combine(Path.GetTempPath(), "csvedit-" + Guid.NewGuid().ToString("N") + ".csv");

    [Fact]
    public void FileSourceLetsAnotherWriterWriteWhileAReaderIsOpen()
    {
        using var temp = new TempCsv("a,b\n1,2\n"u8.ToArray());
        using var source = new FileSource(temp.Path);
        using Stream reader = source.OpenRead();

        using (var writer = new FileStream(temp.Path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            writer.Seek(0, SeekOrigin.End);
            writer.Write("3,4\n"u8);
        }

        Assert.Equal(12, source.Length);
        Assert.True(reader.CanRead);
        Assert.True(reader.CanSeek);
        Assert.False(reader.CanWrite);
    }

    [Fact]
    public void FileSourceOpensIndependentReadStreams()
    {
        using var temp = new TempCsv("abcdef"u8.ToArray());
        using var source = new FileSource(temp.Path);
        using Stream first = source.OpenRead();
        using Stream second = source.OpenRead();

        first.Seek(4, SeekOrigin.Begin);

        Assert.Equal(0, second.Position);
        Assert.Equal(4, first.Position);
        Assert.Equal('a', (char)second.ReadByte());
        Assert.Equal('e', (char)first.ReadByte());
    }

    [Fact]
    public void TempFileSourceDeletesTheFileOnDispose()
    {
        string path = NewPath();
        File.WriteAllBytes(path, "x,y\n"u8.ToArray());
        var source = new TempFileSource(path);
        Assert.Equal(4, source.Length);
        Assert.True(File.Exists(path));

        source.Dispose();

        Assert.False(File.Exists(path));
        Assert.Throws<ObjectDisposedException>(() => source.OpenRead());
    }

    [Fact]
    public void TempFileSourceDisposeTwiceDoesNothingMore()
    {
        string path = NewPath();
        File.WriteAllBytes(path, "x\n"u8.ToArray());
        var source = new TempFileSource(path);

        source.Dispose();
        source.Dispose();

        Assert.False(File.Exists(path));
    }

    [Fact]
    public void MemorySourceStreamIsReadOnlyAndSeekable()
    {
        byte[] bytes = "a,b\n1,2\n"u8.ToArray();
        using var source = new MemorySource(bytes);
        using Stream stream = source.OpenRead();

        Assert.Equal(8, source.Length);
        Assert.False(stream.CanWrite);
        Assert.True(stream.CanSeek);
        Assert.Throws<NotSupportedException>(() => stream.WriteByte((byte)'z'));
        Assert.Throws<NotSupportedException>(() => stream.SetLength(0));

        stream.Seek(4, SeekOrigin.Begin);
        Assert.Equal('1', (char)stream.ReadByte());
    }

    [Fact]
    public void MemorySourceStreamsAreIndependent()
    {
        using var source = new MemorySource("abc"u8.ToArray());
        using Stream first = source.OpenRead();
        using Stream second = source.OpenRead();

        Assert.Equal('a', (char)first.ReadByte());
        Assert.Equal('a', (char)second.ReadByte());
        Assert.Equal('b', (char)first.ReadByte());
    }
}
