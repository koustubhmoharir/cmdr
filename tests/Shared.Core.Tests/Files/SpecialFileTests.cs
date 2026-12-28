using Shared.Core;

namespace Shared.Core.Tests.Files;

/// <summary>A pipe is told apart before it is opened, and the readers that could open one refuse it.</summary>
public class SpecialFileTests
{
    [Fact]
    public void IsKnownNotRegular_SaysSoForAPipeAndALinkToOneOnly()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var work = new Work();
        using var pipe = new FifoGuard(work.At("pipe"));
        File.WriteAllText(work.At("file"), "x");
        File.CreateSymbolicLink(work.At("link"), work.At("pipe"));

        Assert.True(SpecialFile.IsKnownNotRegular(work.At("pipe")));
        Assert.True(SpecialFile.IsKnownNotRegular(work.At("link")));
        Assert.True(SpecialFile.IsKnownNotRegular("/dev/null"));
        Assert.False(SpecialFile.IsKnownNotRegular(work.At("file")));
        Assert.False(SpecialFile.IsKnownNotRegular(work.At("absent")));
    }

    [Fact]
    public void TextFile_RefusesAPipe()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var work = new Work();
        using var pipe = new FifoGuard(work.At("pipe.txt"));

        TextFileException error = Assert.Throws<TextFileException>(() => TextFile.Open(work.At("pipe.txt"), (bytes, path) => SourceText.Decode(bytes, path)));

        Assert.Equal("'pipe.txt' is not a regular file, so it cannot be opened.", error.Message);
        Assert.False(pipe.Fired);
    }

    [Fact]
    public void ArchiveDocument_RefusesAPipe()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var work = new Work();
        using var pipe = new FifoGuard(work.At("pipe.zip"));

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveDocument.Open(work.At("pipe.zip"), default, work.Root));

        Assert.Equal("'pipe.zip' is not a regular file, so it cannot be opened.", error.Message);
        Assert.False(pipe.Fired);
    }

    [Fact]
    public void JsonSchemaReference_FindsNothingInAPipe()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var work = new Work();
        using var pipe = new FifoGuard(work.At("pipe.json"));

        Assert.Null(JsonSchemaReference.Read(work.At("pipe.json")));

        Assert.False(pipe.Fired);
    }

    [Fact]
    public void VolumeSpace_AsksAboutTheNearestFolderItself()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var work = new Work();

        Assert.Equal(work.Root, VolumeSpace.Queried(work.At("absent/deeper")));
        Assert.NotNull(VolumeSpace.Free(work.Root));
    }
}
