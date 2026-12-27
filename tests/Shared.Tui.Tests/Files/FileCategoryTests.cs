using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Drawing;

namespace Shared.Tui.Tests.Files;

/// <summary>The category of an extension, the extension of a name, and the colours the categories are drawn in.</summary>
public sealed class FileCategoryTests
{
    private static readonly Color DarkBackground = new(0x1E, 0x1E, 0x1E);
    private static readonly Color LightBackground = new(0xFF, 0xFF, 0xFF);

    [Theory]
    [InlineData(".cs", FileCategory.Code)]
    [InlineData(".CS", FileCategory.Code)]
    [InlineData(".Json", FileCategory.Data)]
    [InlineData(".zip", FileCategory.Archive)]
    [InlineData(".sh", FileCategory.Script)]
    [InlineData(".csproj", FileCategory.Project)]
    [InlineData(".md", FileCategory.Text)]
    [InlineData(".pdf", FileCategory.Document)]
    [InlineData(".png", FileCategory.Media)]
    [InlineData(".log", FileCategory.Generated)]
    [InlineData(".qqq", FileCategory.Other)]
    [InlineData("", FileCategory.Other)]
    public void An_extension_is_in_its_category_whatever_the_case_and_an_unknown_one_is_other(string extension, FileCategory expected) =>
        Assert.Equal(expected, FileCategories.Of(extension));

    [Theory]
    [InlineData("notes.txt", ".txt")]
    [InlineData("Program.CS", ".CS")]
    [InlineData("a.tar.gz", ".gz")]
    [InlineData(".gitignore", "")]
    [InlineData("Makefile", "")]
    public void The_extension_of_a_name_is_its_last_part_and_a_name_that_is_only_an_extension_has_none(string name, string expected) =>
        Assert.Equal(expected, FileCategories.ExtensionOf(name));

    [Fact]
    public void A_tar_gz_is_an_archive_by_its_gz()
    {
        Assert.Equal(FileCategory.Archive, FileCategories.Of(FileCategories.ExtensionOf("a.tar.gz")));
    }

    [Fact]
    public void Other_has_no_colour_and_every_other_category_has_one()
    {
        Assert.Null(FileCategoryColors.Of(FileCategory.Other, DarkBackground));
        foreach (FileCategory category in Enum.GetValues<FileCategory>().Where(category => category != FileCategory.Other))
        {
            Assert.NotNull(FileCategoryColors.Of(category, DarkBackground));
            Assert.NotNull(FileCategoryColors.Of(category, LightBackground));
        }
    }

    [Fact]
    public void Each_category_colour_contrasts_at_least_4_5_with_the_dark_background_and_with_white()
    {
        foreach (FileCategory category in Enum.GetValues<FileCategory>().Where(category => category != FileCategory.Other))
        {
            // On the dark background the colour is the bright one, and on the light background the dark one.
            double onDark = ColorContrast.ContrastRatio(FileCategoryColors.Of(category, DarkBackground)!.Value, DarkBackground);
            double onLight = ColorContrast.ContrastRatio(FileCategoryColors.Of(category, LightBackground)!.Value, LightBackground);
            Assert.True(onDark >= 4.5, $"{category} on the dark background contrasts {onDark:F2}");
            Assert.True(onLight >= 4.5, $"{category} on white contrasts {onLight:F2}");
        }
    }
}
