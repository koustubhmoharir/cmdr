using System.Diagnostics;
using Shared.Tui.Files;
using Terminal.Gui.Drawing;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests.Files;

/// <summary>A typed path: what it names (<see cref="TypedPath"/>), and what completes it (<see cref="PathCompletion"/> and its folder names).</summary>
public sealed class PathCompletionTests
{
    [Fact]
    public void Typed_paths_resolve_against_the_folder_and_home_for_tilde()
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "shared-resolve");
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal(System.IO.Path.Combine(folder, "sub"), TypedPath.Resolve("sub", folder));
        Assert.Equal(System.IO.Path.GetFullPath(folder), TypedPath.Resolve("", folder));
        Assert.Equal(System.IO.Path.GetFullPath(home), TypedPath.Resolve("~", folder));
        Assert.Equal(System.IO.Path.Combine(home, "x"), TypedPath.Resolve("~/x", folder));
        Assert.Null(TypedPath.Resolve("bad\0name", folder));
    }

    [Fact]
    public void Completion_suggests_names_that_start_with_the_text_shortest_first_with_a_separator_for_folders()
    {
        InFolder(root =>
        {
            Directory.CreateDirectory(Path.Combine(root, "docs"));
            Directory.CreateDirectory(Path.Combine(root, "data"));
            File.WriteAllText(Path.Combine(root, "dog.txt"), string.Empty);
            File.WriteAllText(Path.Combine(root, "data.csv"), string.Empty);
            File.WriteAllText(Path.Combine(root, "zebra"), string.Empty);

            var generator = new PathCompletion(() => root, new FolderNameCache());
            string[] suggestions = Read(generator, "d").Select(s => s.Replacement).ToArray();
            char slash = Path.DirectorySeparatorChar;
            Assert.Equal([$"data{slash}", $"docs{slash}", "dog.txt", "data.csv"], suggestions);
            Assert.All(Read(generator, "d"), s => Assert.Equal(1, s.Remove));
        });
    }

    [Fact]
    public void Completion_suggests_nothing_for_empty_input_or_a_file_typed_in_full()
    {
        InFolder(root =>
        {
            Directory.CreateDirectory(Path.Combine(root, "docs"));
            File.WriteAllText(Path.Combine(root, "dog.txt"), string.Empty);

            var generator = new PathCompletion(() => root, new FolderNameCache());
            Assert.Empty(Read(generator, ""));
            Assert.Empty(Read(generator, Path.Combine(root, "docs") + Path.DirectorySeparatorChar));
            Assert.Empty(Read(generator, "dog.txt"));
            Assert.Equal([$"docs{Path.DirectorySeparatorChar}"], Read(generator, "docs").Select(s => s.Replacement));
        });
    }

    [Fact]
    public void Completion_ignores_case_unless_a_capital_is_typed()
    {
        string[] Of(string typed, params string[] names) => Suggested(typed, names.Select(name => new FolderName(name, false)));

        Assert.Empty(Of("DO", "docs", "Documents"));
        Assert.Equal(["Documents", "MyDocs"], Of("D", "docs", "MyDocs", "Documents"));
        Assert.Equal(["Shared.Tui"], Of("ST", "Shared.Tui", "assets"));
        Assert.Equal(["docs", "Documents"], Of("d", "docs", "Documents"));

        // Only the file typed in full, in its own case, has nothing to add.
        Assert.Equal(["README"], Of("readme", "README", "readme"));
    }

    [Fact]
    public void Completion_matches_inside_the_name_after_the_names_that_start_with_the_text()
    {
        string[] Of(string typed, params string[] names) => Suggested(typed, names.Select(name => new FolderName(name, true)));

        // The start of the name is first, then the start of a word, then letters apart. A name without them all in order is left out.
        Assert.Equal(["core-tests/", "Shared.Core/", "c-o-r-e/"], Of("core", "c-o-r-e", "Shared.Core", "core-tests", "erroc"));
        Assert.Equal(["Shared.Tui.Tests/"], Of("stt", "Shared.Tui.Tests", "Shared.Core"));

        // A space is a part of the name, and the words are not matched in another order.
        Assert.Equal(["My Documents/"], Of("y doc", "My Documents", "doc y"));
    }

    [Theory]
    [InlineData(".", ".git/")]
    [InlineData("..", "")]
    [InlineData("~", "")]
    public void Completion_does_not_match_a_dot_or_a_tilde_inside_the_name(string typed, string expected)
    {
        string[] suggested = Suggested(typed, new[] { ".git", "a.b.c", "old~" }.Select(name => new FolderName(name, true)));
        Assert.Equal(expected.Length == 0 ? [] : [expected], suggested);
    }

    [Fact]
    public void Bare_text_suggests_the_pins_whose_last_segment_matches_in_full_and_reads_no_folder()
    {
        string Pin(params string[] parts) => Path.Combine([Path.GetTempPath(), .. parts]);
        PinnedPath[] pins =
        [
            new(Pin("x", "my-docs"), true),
            new(Pin("docs", "other"), true),
            new(Pin("b", "Docs"), false),
            new(Pin("z", "docs"), true),
            new(Pin("a", "docs"), true),
        ];
        var generator = new PathCompletion(() => throw new InvalidOperationException(), new FolderNameCache(_ => throw new InvalidOperationException()), pins: () => pins);
        char slash = Path.DirectorySeparatorChar;

        Assert.Equal(
            [Pin("a", "docs") + slash, Pin("z", "docs") + slash, Pin("b", "Docs"), Pin("x", "my-docs") + slash],
            Suggest(generator, "docs").Select(s => s.Replacement));
        Assert.All(Suggest(generator, "docs"), s => Assert.Equal(4, s.Remove));
        Assert.Null(generator.Pending);

        // A typed capital matches only capitals.
        Assert.Equal([Pin("b", "Docs")], Suggest(generator, "D").Select(s => s.Replacement));

        // Empty text lists all the pins by their last segment in either case, then by their path.
        Assert.Equal(
            [Pin("a", "docs") + slash, Pin("b", "Docs"), Pin("z", "docs") + slash, Pin("x", "my-docs") + slash, Pin("docs", "other") + slash],
            Suggest(generator, "").Select(s => s.Replacement));
    }

    [Fact]
    public void Text_with_a_separator_suggests_names_and_no_pins()
    {
        InFolder(root =>
        {
            Directory.CreateDirectory(Path.Combine(root, "docs"));
            var generator = new PathCompletion(() => root, new FolderNameCache(), pins: () => [new PinnedPath(Path.Combine(root, "pinned"), true)]);
            char slash = Path.DirectorySeparatorChar;
            Assert.Equal([$"docs{slash}"], Read(generator, $".{slash}").Select(s => s.Replacement));
            if (OperatingSystem.IsWindows()) Assert.DoesNotContain(Read(generator, Path.GetPathRoot(root)![..2]), s => s.Replacement.Contains("pinned"));
        });
    }

    [Fact]
    public void A_pinned_root_has_one_separator_and_a_pinned_file_none()
    {
        string root = Path.GetPathRoot(Path.GetTempPath())!;
        string file = Path.Combine(root, "a.txt");
        var generator = new PathCompletion(() => root, new FolderNameCache(), pins: () => [new PinnedPath(file, false), new PinnedPath(root, true)]);
        Assert.Equal([root, file], Suggest(generator, "").Select(s => s.Replacement));
    }

    private static string[] Suggested(string typed, IEnumerable<FolderName> names)
    {
        FolderName[] all = names.ToArray();
        var generator = new PathCompletion(() => Path.GetTempPath(), new FolderNameCache(_ => all));
        return Read(generator, typed).Select(suggestion => suggestion.Replacement).ToArray();
    }

    private static IEnumerable<Suggestion> Suggest(ISuggestionGenerator generator, string typed) =>
        generator.GenerateSuggestions(new AutocompleteContext(Cell.ToCellList(typed), typed.Length)).ToArray();

    [Fact]
    public void A_folder_read_slower_than_50_ms_gives_no_suggestion_and_does_not_block_the_ui()
    {
        using var gate = new ManualResetEventSlim(false);
        var cache = new FolderNameCache(_ =>
        {
            gate.Wait(TimeSpan.FromSeconds(10));
            return [new FolderName("slow", true)];
        });
        var watch = Stopwatch.StartNew();
        Assert.Null(cache.Names("/slow-folder"));
        Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(400), $"The wait took {watch.Elapsed}");

        gate.Set();
        IReadOnlyList<FolderName>? names = null;
        for (int i = 0; i < 100 && names is null; i++) names = cache.Names("/slow-folder");
        Assert.Equal([new FolderName("slow", true)], names);
    }

    private static void InFolder(Action<string> test)
    {
        string root = Path.Combine(Path.GetTempPath(), $"shared-completion-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            test(root);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // A busy machine can answer after the wait of the cache; the next request has the names.
    private static IEnumerable<Suggestion> Read(PathCompletion generator, string typed)
    {
        IEnumerable<Suggestion> suggestions = Suggest(generator, typed);
        for (int i = 0; generator.Pending is { } pending && i < 100; i++)
        {
            pending.Wait(TimeSpan.FromSeconds(5));
            suggestions = Suggest(generator, typed);
        }

        return suggestions;
    }
}
