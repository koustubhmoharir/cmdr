using Shared.Tui.Files;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Tests.Files;

/// <summary>The coloured row of a suggested path (<see cref="PathCompletionRow"/>).</summary>
public sealed class PathCompletionRowTests
{
    private static readonly Attribute Normal = new(new Color(0xD0, 0xD0, 0xD0), new Color(0x00, 0x00, 0x00));

    private static Color Folder => PickerColors.FolderName(Normal.Background);

    private static Color File => PickerColors.Name(Normal.Background);

    private static Color Code => FileCategoryColors.Of(FileCategories.Of(".cs"), Normal.Background)!.Value;

    private static CompletionPiece[] Pieces(string path, int width = 80) => PathCompletionRow.Of(path, width, Normal, null).Pieces!.ToArray();

    [Fact]
    public void The_directory_is_plain_and_the_last_segment_takes_the_colour_of_its_kind()
    {
        Assert.Equal([new("src/", Normal.Foreground), new("beta.cs/", Folder)], Pieces("src/beta.cs/"));
        Assert.Equal([new("src/", Normal.Foreground), new("a", File), new(".cs", Code)], Pieces("src/a.cs"));
        Assert.Equal([new("src/", Normal.Foreground), new("README", File)], Pieces("src/README"));
        Assert.Equal([new(".gitignore", File)], Pieces(".gitignore"));
        Assert.Equal([new("/", Folder)], Pieces("/"));
    }

    [Fact]
    public void A_long_path_is_cut_in_the_middle_of_the_directory()
    {
        CompletionRow row = PathCompletionRow.Of("aaaaaaaaaa/bbbbbbbbbb/file.cs", 16, Normal, null);
        Assert.Equal("aaaaaaaaaa/bbbbbbbbbb/file.cs", row.Text);
        Assert.Equal([new("aaaa…bbb/", Normal.Foreground), new("file", File), new(".cs", Code)], row.Pieces!);
    }

    [Fact]
    public void Wide_characters_are_cut_by_columns()
    {
        Assert.Equal([new("界…/", Normal.Foreground), new("界名", File), new(".cs", Code)], Pieces("界界界界界界/界名.cs", 13));

        // A name that does not fit alone is cut at its end, and no directory is left.
        CompletionPiece[] cut = Pieces("dir/界界界界.cs", 5);
        Assert.Equal([new("界界…", File)], cut);
    }
}
