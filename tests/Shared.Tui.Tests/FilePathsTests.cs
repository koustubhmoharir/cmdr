using Shared.Tui;

namespace Shared.Tui.Tests;

/// <summary>The paths of the file path menu (<see cref="FilePaths.Describe"/>): the repository's relative path, the current directory's, the absolute path and the name.</summary>
public sealed class FilePathsTests
{
    // The folders of the tests are built with Path.Combine, so the same tests run with the platform's separator.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "fp-test");
    private static readonly string Repo = Path.Combine(Root, "srv", "cmdr");

    private static Func<string, bool> Repos(params string[] folders) => folder => folders.Contains(folder);

    [Fact]
    public void A_file_in_a_repository_is_relative_to_it_then_absolute_then_named()
    {
        string file = Path.Combine(Repo, "docs", "readme.md");

        IReadOnlyList<FilePathEntry> rows = FilePaths.Describe(file, Path.Combine(Root, "elsewhere"), Repos(Repo));

        Assert.Equal(
            new[]
            {
                new FilePathEntry("Relative to repository cmdr", "docs/readme.md"),
                new FilePathEntry("Absolute", Path.GetFullPath(file).Replace('\\', '/')),
                new FilePathEntry("Name", "readme.md"),
            },
            rows);
    }

    [Fact]
    public void The_outermost_repository_is_the_one_the_path_is_relative_to()
    {
        string inner = Path.Combine(Repo, "vendor", "lib");
        string file = Path.Combine(inner, "src", "a.cs");

        IReadOnlyList<FilePathEntry> rows = FilePaths.Describe(file, Root, Repos(Repo, inner));

        Assert.Equal("Relative to repository cmdr", rows[0].Label);
        Assert.Equal("vendor/lib/src/a.cs", rows[0].Text);
    }

    [Fact]
    public void A_file_at_the_repository_root_is_relative_to_it_by_its_name()
    {
        string file = Path.Combine(Repo, "Cmdr.slnx");

        IReadOnlyList<FilePathEntry> rows = FilePaths.Describe(file, Root, Repos(Repo));

        Assert.Equal(new FilePathEntry("Relative to repository cmdr", "Cmdr.slnx"), rows[0]);
    }

    [Fact]
    public void A_file_outside_every_repository_inside_the_current_directory_is_relative_to_it()
    {
        string cwd = Path.Combine(Root, "work");
        string file = Path.Combine(cwd, "notes", "todo.json");

        IReadOnlyList<FilePathEntry> rows = FilePaths.Describe(file, cwd, Repos());

        Assert.Equal(new FilePathEntry("Relative to current directory", "notes/todo.json"), rows[0]);
        Assert.Equal(3, rows.Count);
    }

    [Fact]
    public void A_file_outside_a_repository_and_outside_the_current_directory_has_no_relative_row()
    {
        string file = Path.Combine(Root, "other", "app.json");

        IReadOnlyList<FilePathEntry> rows = FilePaths.Describe(file, Path.Combine(Root, "work"), Repos());

        Assert.Equal(new[] { "Absolute", "Name" }, rows.Select(row => row.Label));
        Assert.Equal("app.json", rows[1].Text);
    }

    [Fact]
    public void A_file_in_a_repository_is_relative_to_it_even_when_the_current_directory_holds_it_too()
    {
        string file = Path.Combine(Repo, "a.txt");

        IReadOnlyList<FilePathEntry> rows = FilePaths.Describe(file, Repo, Repos(Repo));

        Assert.Equal("Relative to repository cmdr", rows[0].Label);
    }

    [Fact]
    public void A_file_named_with_two_dots_is_not_outside_the_current_directory()
    {
        string cwd = Path.Combine(Root, "work");
        string file = Path.Combine(cwd, "..notes.txt");

        IReadOnlyList<FilePathEntry> rows = FilePaths.Describe(file, cwd, Repos());

        Assert.Equal(new FilePathEntry("Relative to current directory", "..notes.txt"), rows[0]);
    }

    [Fact]
    public void Paths_use_a_forward_slash_separator()
    {
        string file = Path.Combine(Repo, "a", "b", "c.txt");

        IReadOnlyList<FilePathEntry> rows = FilePaths.Describe(file, Root, Repos(Repo));

        Assert.DoesNotContain('\\', rows[0].Text);
        Assert.Equal("a/b/c.txt", rows[0].Text);
        Assert.DoesNotContain('\\', rows[1].Text);
    }

    [Fact]
    public void The_absolute_row_is_the_full_path_with_forward_slashes()
    {
        string file = Path.Combine(Root, "x", "..", "y", "z.json");

        IReadOnlyList<FilePathEntry> rows = FilePaths.Describe(file, Path.Combine(Root, "work"), Repos());

        Assert.Equal(Path.GetFullPath(file).Replace('\\', '/'), rows[0].Text);
    }

    [Fact]
    public void A_relative_input_path_is_made_absolute_before_the_rows_are_taken()
    {
        // A relative path is resolved against the process's directory, which is also the current directory passed in here.
        string cwd = Environment.CurrentDirectory;
        string file = Path.Combine("sub", "q.json");

        IReadOnlyList<FilePathEntry> rows = FilePaths.Describe(file, cwd, Repos());

        Assert.Equal("Relative to current directory", rows[0].Label);
        Assert.Equal("sub/q.json", rows[0].Text);
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => FilePaths.Describe(null!, Root, _ => false));
        Assert.Throws<ArgumentNullException>(() => FilePaths.Describe(Root, null!, _ => false));
        Assert.Throws<ArgumentNullException>(() => FilePaths.Describe(Root, Root, null!));
    }

    [Fact]
    public void A_short_path_is_not_cut()
    {
        Assert.Equal("abc", FilePaths.CutMiddle("abc", 5));
        Assert.Equal("abcde", FilePaths.CutMiddle("abcde", 5));
    }

    [Theory]
    [InlineData("abcdefghij", 5, "ab…ij")]
    [InlineData("abcdefghij", 4, "ab…j")]
    [InlineData("abcdefghij", 2, "a…")]
    [InlineData("abcdefghij", 1, "…")]
    [InlineData("abcdefghij", 0, "")]
    [InlineData("日本語テキスト", 7, "日…ト")]
    public void A_long_path_is_cut_in_the_middle_with_both_ends_kept(string text, int columns, string expected)
    {
        Assert.Equal(expected, FilePaths.CutMiddle(text, columns));
    }

    [Fact]
    public void A_cut_never_splits_a_grapheme_cluster()
    {
        // "e" followed by a combining acute accent is one grapheme of one column: the cut keeps it whole or drops it whole.
        string text = "ab" + "é" + "cdefg";

        Assert.Equal("ab…g", FilePaths.CutMiddle(text, 4));
    }
}
