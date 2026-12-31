using Shared.Core;
using Shared.Tui.Files;

namespace Termex.Tests;

/// <summary>The rules of the File types menu, without a view: the typed list, the counts, the rows that fit and the filters.</summary>
public sealed class FileTypeChoicesTests
{
    private static FolderEntry Entry(string name, bool folder = false) =>
        new(name, Path.Combine(Path.GetTempPath(), name), folder, false, null, null);

    [Theory]
    [InlineData("cs xaml", ".cs .xaml")]
    [InlineData(".cs", ".cs")]
    [InlineData("*.cs, *.xaml", ".cs .xaml")]
    [InlineData("*cs;XAML\t md", ".cs .xaml .md")]
    [InlineData("cs, .CS, *.cs", ".cs")]
    [InlineData("  ", "")]
    [InlineData(" , ; ", "")]
    public void A_typed_list_gives_lower_case_extensions_with_their_dots(string text, string expected) =>
        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries), FileTypeChoices.Parse(text));

    [Theory]
    [InlineData("a/b")]
    [InlineData(@"a\b")]
    [InlineData("tar.gz")]
    [InlineData("..cs")]
    [InlineData("*")]
    [InlineData("*.*")]
    [InlineData(".")]
    [InlineData("c?")]
    [InlineData("cs |")]
    public void A_part_that_cannot_be_an_extension_refuses_the_list(string text) => Assert.Null(FileTypeChoices.Parse(text));

    [Fact]
    public void Extensions_are_counted_over_the_files_the_most_common_first_and_then_by_name()
    {
        FolderEntry[] entries =
        [
            Entry("a.md"), Entry("b.CS"), Entry("c.cs"), Entry("d.adoc"), Entry("Makefile"), Entry(".gitignore"), Entry("docs.cs", folder: true),
        ];

        Assert.Equal([(".cs", 2), (".adoc", 1), (".md", 1)], FileTypeChoices.CountExtensions(entries));
    }

    [Fact]
    public void The_rows_are_as_many_as_fit_and_a_filter_that_is_not_among_them_comes_first()
    {
        (string, int)[] counted = [(".cs", 3), (".md", 2), (".txt", 1)];

        string[] Rows(string current, int room) =>
            [.. FileTypeChoices.ExtensionRows(counted, current.Split(' ', StringSplitOptions.RemoveEmptyEntries), room).Select(row => string.Join('+', row))];

        Assert.Equal([".cs", ".md"], Rows("", 2));
        Assert.Equal([".cs", ".md", ".txt"], Rows("", 10));
        Assert.Equal([".cs", ".md"], Rows(".md", 2));
        Assert.Equal([".txt", ".cs"], Rows(".txt", 2));
        Assert.Equal([".zip", ".cs"], Rows(".zip", 2));
        Assert.Equal([".cs+.md", ".cs"], Rows(".cs .md", 2));
        Assert.Equal([".zip"], Rows(".zip", 0));
        Assert.Empty(Rows("", 0));
    }

    [Fact]
    public void The_room_for_extensions_is_what_the_frame_and_the_other_rows_leave()
    {
        // The menu under the status of a screen of 24 rows, whose status is on the first row: 20 rows of the menu in 21.
        Assert.Equal(7, FileTypeChoices.ExtensionRoom(23));
        Assert.Equal(0, FileTypeChoices.ExtensionRoom(10));
    }

    [Fact]
    public void Every_category_but_other_is_a_group_that_shows_its_files_and_every_folder()
    {
        Assert.Equal(Enum.GetValues<FileCategory>().Where(category => category != FileCategory.Other), FileTypeChoices.Groups);
        Func<FolderEntry, bool> shows = FileTypeChoices.Group(FileCategory.Code).Shows;
        Assert.True(shows(Entry("a.CS")));
        Assert.True(shows(Entry("docs", folder: true)));
        Assert.False(shows(Entry("a.md")));
        Assert.False(shows(Entry("Makefile")));
    }

    [Fact]
    public void A_saved_name_restores_a_group_or_extensions_and_an_unknown_one_shows_everything()
    {
        foreach (FileCategory category in FileTypeChoices.Groups)
        {
            string name = FileTypeChoices.NameOf(category);
            Assert.Equal(name, FileTypeChoices.Restore(name)!.Name);
        }

        FileTypeFilter extensions = FileTypeChoices.Restore(".cs, .xaml")!;
        Assert.Equal(".cs, .xaml", extensions.Name);
        Assert.True(extensions.Shows(Entry("a.XAML")));
        Assert.False(extensions.Shows(Entry("a.md")));
        Assert.Null(FileTypeChoices.Restore(null));
        Assert.Null(FileTypeChoices.Restore("Markdown files"));
        Assert.Null(FileTypeChoices.Restore("All files"));
        Assert.Null(FileTypeChoices.Restore("."));
    }
}
