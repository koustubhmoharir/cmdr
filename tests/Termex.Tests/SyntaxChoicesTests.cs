using Shared.Core;
using Termex;

namespace Termex.Tests;

/// <summary>Where a choice of language is kept and which files it applies to (see <see cref="SyntaxChoices"/>).</summary>
public sealed class SyntaxChoicesTests : IDisposable
{
    private readonly string _root = PhysicalPath.Resolve(Directory.CreateTempSubdirectory("termex-languages-").FullName);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string StorePath => Path.Combine(_root, "data", "languages.json");

    // Only the folders of the test count as repositories, whatever is above the temp folder.
    private SyntaxChoices Choices(string? store = null, bool withStore = true)
    {
        var choices = new SyntaxChoices { HasGit = folder => folder.StartsWith(_root, StringComparison.Ordinal) && GitEntry.Exists(folder) };
        if (withStore) choices.UseStore(store ?? StorePath);
        return choices;
    }

    private string Repository(string name)
    {
        string folder = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(folder, ".git"));
        return folder;
    }

    private string File_(params string[] parts)
    {
        string path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    [Fact]
    public void A_choice_in_a_repository_applies_to_its_extension_there_and_nowhere_else()
    {
        string a = Repository("a");
        Repository("b");
        Repository(Path.Combine("a", "nested"));
        SyntaxChoices choices = Choices();

        (string? repository, bool saved) = choices.Choose(File_("a", "one.foo"), true, "xml");

        Assert.Equal(a, repository);
        Assert.True(saved);
        Assert.Equal("xml", choices.ChoiceFor(File_("a", "dir", "TWO.FOO"), true));
        Assert.Null(choices.ChoiceFor(File_("a", "one.bar"), true));
        Assert.Null(choices.ChoiceFor(File_("b", "one.foo"), true));
        Assert.Null(choices.ChoiceFor(File_("a", "nested", "one.foo"), true));
        Assert.Null(choices.ChoiceFor(File_("one.foo"), true));
    }

    [Theory]
    [InlineData("plain/one.foo", true)]
    [InlineData("a/noextension", true)]
    [InlineData("a/src.zip/one.foo", false)]
    public void A_file_without_a_repository_or_an_extension_or_an_archive_entry_keeps_its_choice_alone(string name, bool onDisk)
    {
        Repository("a");
        string[] parts = name.Split('/');
        string path = Path.Combine([_root, .. parts]);
        string sibling = Path.Combine([_root, .. parts[..^1], "other" + Path.GetExtension(name)]);
        SyntaxChoices choices = Choices();

        (string? repository, _) = choices.Choose(path, onDisk, "json");

        Assert.Null(repository);
        Assert.Equal("json", choices.ChoiceFor(path, onDisk));
        Assert.Null(choices.ChoiceFor(sibling, onDisk));
        Assert.False(File.Exists(StorePath));
    }

    [Fact]
    public void Without_a_store_a_choice_is_for_the_path_alone()
    {
        Repository("a");
        SyntaxChoices choices = Choices(withStore: false);
        string path = File_("a", "one.foo");

        Assert.Null(choices.Choose(path, true, "xml").Repository);
        Assert.Null(choices.ChoiceFor(File_("a", "two.foo"), true));
        Assert.Equal("xml", choices.PathChoice(path));
    }

    [Fact]
    public void Automatic_removes_the_choice_and_a_store_is_read_again()
    {
        Repository("a");
        string path = File_("a", "one.foo");
        Choices().Choose(path, true, "xml");

        SyntaxChoices second = Choices();
        Assert.Equal("xml", second.ChoiceFor(path, true));
        second.Choose(path, true, null);
        Assert.Null(second.ChoiceFor(path, true));
        Assert.Null(Choices().ChoiceFor(path, true));

        string alone = File_("alone.foo");
        second.Choose(alone, true, "xml");
        second.Choose(alone, true, null);
        Assert.Null(second.ChoiceFor(alone, true));
    }

    [Fact]
    public void A_link_takes_the_repository_of_its_target()
    {
        if (OperatingSystem.IsWindows()) return;
        Repository("a");
        string target = File_("a", "one.foo");
        string link = Path.Combine(_root, "link.foo");
        File.CreateSymbolicLink(link, target);
        SyntaxChoices choices = Choices();

        choices.Choose(link, true, "xml");

        Assert.Equal("xml", choices.ChoiceFor(target, true));
    }

    [Fact]
    public void Two_instances_keep_each_others_choices()
    {
        Repository("a");
        SyntaxChoices first = Choices(), second = Choices();
        string one = File_("a", "one.foo"), two = File_("a", "two.bar");

        first.Choose(one, true, "xml");
        second.Choose(two, true, "json");

        SyntaxChoices third = Choices();
        Assert.Equal("xml", third.ChoiceFor(one, true));
        Assert.Equal("json", third.ChoiceFor(two, true));
        Assert.Equal("xml", second.ChoiceFor(one, true));
    }

    [Fact]
    public void A_malformed_store_has_no_choices_and_is_not_overwritten()
    {
        Repository("a");
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        File.WriteAllText(StorePath, "{ nonsense");
        SyntaxChoices choices = Choices();
        string path = File_("a", "one.foo");
        Assert.Null(choices.ChoiceFor(path, true));

        (string? repository, bool saved) = choices.Choose(path, true, "xml");

        Assert.NotNull(repository);
        Assert.False(saved);
        Assert.Equal("{ nonsense", File.ReadAllText(StorePath));
        Assert.Equal("xml", choices.ChoiceFor(File_("a", "two.foo"), true));
    }

    [Fact]
    public void A_failed_save_keeps_the_repository_choice_in_memory_and_says_so()
    {
        Repository("a");
        // The folder of the store is a file, so nothing can be written there.
        File.WriteAllText(Path.Combine(_root, "data"), "");
        SyntaxChoices choices = Choices();
        string path = File_("a", "one.foo");
        string? message = null;
        bool error = false;

        choices.Commands(path, true, "x", (text, failed) => (message, error) = (text, failed))
            .Single(command => command.Name.EndsWith(" XML", StringComparison.Ordinal)).Execute!();

        Assert.Equal("Language of .foo files in a: XML. It could not be saved and lasts until termex closes.", message);
        Assert.True(error);
        Assert.Equal("xml", choices.ChoiceFor(File_("a", "two.foo"), true));
    }

    [Fact]
    public void An_unknown_language_is_ignored_but_kept()
    {
        string a = Repository("a");
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        File.WriteAllText(StorePath, $$"""{ "repositories": { {{System.Text.Json.JsonSerializer.Serialize(a)}}: { ".foo": "cobol" } } }""");
        SyntaxChoices choices = Choices();
        Assert.Null(choices.ChoiceFor(File_("a", "one.foo"), true));

        choices.Choose(File_("a", "one.bar"), true, "xml");

        Assert.Contains("cobol", File.ReadAllText(StorePath));
    }

    [Fact]
    public void The_commands_name_the_detected_language_mark_the_choice_and_report_it()
    {
        SyntaxChoices choices = Choices();
        string path = File_("one.cs");
        var messages = new List<string>();

        var commands = choices.Commands(path, true, "class A;", (text, _) => messages.Add(text));

        Assert.Equal("● Automatic (C#)", commands[0].Name);
        Assert.Equal("  Plain text", commands[1].Name);
        commands.Single(command => command.Name == "  XML").Execute!();
        Assert.Equal("Language of one.cs: XML.", messages[^1]);
        commands = choices.Commands(path, true, "class A;", (text, _) => messages.Add(text));
        Assert.Equal("● XML", commands.Single(command => command.Name.Contains("XML")).Name);
        commands[0].Execute!();
        Assert.Equal("Language of one.cs: automatic.", messages[^1]);

        string longLine = new('x', 30_000);
        choices.Commands(File_("two.txt"), true, longLine, (text, _) => messages.Add(text)).Single(c => c.Name == "  JSON").Execute!();
        Assert.Equal("Language of two.txt: JSON. The text is too large, or has too long a line, to be coloured.", messages[^1]);
        Assert.Equal("● Automatic (plain text)", choices.Commands(File_("three.txt"), true, "", (_, _) => { })[0].Name);
    }

    [Fact]
    public void A_restored_choice_does_not_replace_one_already_made()
    {
        SyntaxChoices choices = Choices();
        string path = File_("one.txt");

        choices.Restore(path, "nonsense");
        Assert.Null(choices.PathChoice(path));
        choices.Restore(path, "json");
        choices.Restore(path, "xml");

        Assert.Equal("json", choices.PathChoice(path));
    }
}
