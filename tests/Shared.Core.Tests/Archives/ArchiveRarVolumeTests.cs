using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

using Files = Shared.Core.Tests.Files.Files;

/// <summary>A split rar: the parts are found by name from whichever part is chosen, and a missing part is refused with its number.</summary>
public class ArchiveRarVolumeTests
{
    // Rar5.multi holds three files in six parts, named .part01.rar to .part06.rar.
    private static readonly string[] Parts = Enumerable.Range(1, 6).Select(number => $"Rar5.multi.part{number:D2}.rar").ToArray();

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    public void FromAnyPart_TheWholeArchiveIsRead(int part)
    {
        using var work = new Work();
        string folder = CopyParts(work, Parts);

        ArchiveContents contents = ArchiveContents.Read(Path.Combine(folder, Parts[part - 1]), default);

        Assert.Equal(ArchiveFormat.Rar, contents.Format);
        Assert.Equal(3, contents.FileCount);
        Assert.Equal(100926, contents.TotalSize);
        Assert.Empty(contents.Refused);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    public void FromAnyPart_TheSameBytesAreExtracted(int part)
    {
        using var work = new Work();
        string folder = CopyParts(work, Parts);
        Directory.CreateDirectory(work.At("out"));

        FileJobResult result = Extracts.Run(Path.Combine(folder, Parts[part - 1]), work.At("out"), ArchiveLayout.AsIs);

        Assert.Empty(result.Errors);
        Assert.Equal(SevenZipAndRarArchiveTests.Hashes(work.At("out")), ExtractedHashOfSingleRar(work));
        Extracts.AssertClean(work);
    }

    [Fact]
    public void ARarWhoseNameDiffersOnlyInCase_IsAnotherArchive()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var work = new Work();
        Directory.CreateDirectory(work.At("in"));
        File.Copy(Fixture.Of("Rar5.rar"), work.At("in/same.rar"));
        File.WriteAllText(work.At("in/SAME.rar"), "another file");

        Assert.Equal(3, ArchiveContents.Read(work.At("in/same.rar"), default).FileCount);
    }

    [Fact]
    public void APartThatCannotBeRead_IsNotCalledDamaged()
    {
        if (!OperatingSystem.IsLinux() || Environment.UserName == "root")
        {
            return;
        }

        using var work = new Work();
        string folder = CopyParts(work, Parts);
        File.SetUnixFileMode(Path.Combine(folder, Parts[2]), UnixFileMode.None);

        IOException error = Assert.ThrowsAny<IOException>(() => ArchiveContents.Read(Path.Combine(folder, Parts[0]), default));
        Assert.Contains(Parts[2], error.Message);
        Assert.DoesNotContain("damaged", error.Message);
    }

    [Fact]
    public void OldNaming_RarThenR00_IsReadFromAnyPart()
    {
        using var work = new Work();
        string folder = work.At("old");
        Directory.CreateDirectory(folder);
        File.Copy(Fixture.Of(Parts[0]), Path.Combine(folder, "multi.rar"));
        for (int part = 2; part <= 6; part++)
        {
            File.Copy(Fixture.Of(Parts[part - 1]), Path.Combine(folder, $"multi.r{part - 2:D2}"));
        }

        ArchiveContents contents = ArchiveContents.Read(Path.Combine(folder, "multi.r02"), default);

        Assert.Equal(3, contents.FileCount);
        Assert.Equal(100926, contents.TotalSize);
    }

    [Fact]
    public void AMissingMiddlePart_IsRefusedWithItsNumber()
    {
        using var work = new Work();
        string folder = work.At("gap");
        Directory.CreateDirectory(folder);
        foreach (string part in Parts.Where(part => part != Parts[2]))
        {
            File.Copy(Fixture.Of(part), Path.Combine(folder, part));
        }

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveContents.Read(Path.Combine(folder, Parts[4]), default));

        Assert.Equal("'Rar5.multi.part05.rar' is a split archive, and part 3 is missing.", error.Message);
    }

    [Fact]
    public void AMissingFirstPart_IsRefusedWithItsNumber()
    {
        using var work = new Work();
        string folder = work.At("nofirst");
        Directory.CreateDirectory(folder);
        foreach (string part in Parts.Skip(1))
        {
            File.Copy(Fixture.Of(part), Path.Combine(folder, part));
        }

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveContents.Read(Path.Combine(folder, Parts[2]), default));

        Assert.Equal("'Rar5.multi.part03.rar' is a split archive, and part 1 is missing.", error.Message);
    }

    [Fact]
    public void AFirstPartWhoseOthersAreNotFoundByName_IsRefused()
    {
        using var work = new Work();
        string folder = work.At("loose");
        Directory.CreateDirectory(folder);
        File.Copy(Fixture.Of(Parts[0]), Path.Combine(folder, "loose.rar"));

        ArchiveException error = Assert.Throws<ArchiveException>(() => ArchiveContents.Read(Path.Combine(folder, "loose.rar"), default));

        Assert.Contains("'loose.rar' is a split archive, and part 2 is missing", error.Message);
    }

    [Theory]
    [InlineData("Rar5.multi.part01.rar", "Rar5.multi")]
    [InlineData("Rar5.multi.part1.rar", "Rar5.multi")]
    [InlineData("Rar5.rar", "Rar5")]
    public void ANameWithAPartNumber_GivesTheNameOfTheArchive(string fileName, string expected) =>
        Assert.Equal(expected, ArchiveNames.Stem(fileName));

    // Copies the parts into a folder of their own, and returns it.
    private static string CopyParts(Work work, string[] parts)
    {
        string folder = work.At("parts");
        Directory.CreateDirectory(folder);
        foreach (string part in parts)
        {
            File.Copy(Fixture.Of(part), Path.Combine(folder, part));
        }

        return folder;
    }

    // The bytes of the same three files, from the single-file rar of the same content.
    private static string ExtractedHashOfSingleRar(Work work)
    {
        string folder = work.At("single");
        Directory.CreateDirectory(folder);
        Extracts.Run(Fixture.Of("Rar5.rar"), folder, ArchiveLayout.AsIs);
        return SevenZipAndRarArchiveTests.Hashes(folder);
    }
}
