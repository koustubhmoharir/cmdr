using Shared.Tui;
using Terminal.Gui.App;

namespace Shared.Tui.Tests;

/// <summary>
/// The file path menu's items (<see cref="FilePathMenu.Commands(IApplication, IReadOnlyList{FilePathEntry}, Action{string}, Action{string, bool})"/>):
/// <c>Copy name</c>, <c>Copy relative path</c> and <c>Copy full path</c>, in that order, with the relative item left out when it is the name, and the
/// copy (OSC 52, the clipboard and the report).
/// </summary>
[Collection("Terminal GUI")]
public sealed class FilePathMenuTests
{
    // The folders are built with Path.Combine, so the same tests run with the platform's separator.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "fpm-test");
    private static readonly string Repo = Path.Combine(Root, "srv", "cmdr");

    private static readonly FilePathEntry Relative = new(FilePathKind.Relative, "docs/readme.md");
    private static readonly FilePathEntry Absolute = new(FilePathKind.Absolute, "/home/me/cmdr/docs/readme.md");
    private static readonly FilePathEntry Name = new(FilePathKind.Name, "readme.md");

    private static IReadOnlyList<PaletteCommand> Items(IApplication app, IReadOnlyList<FilePathEntry> entries, List<string>? written = null, List<(string, bool)>? reports = null) =>
        FilePathMenu.Commands(app, entries, (written ?? []).Add, (text, error) => (reports ?? []).Add((text, error)));

    [Fact]
    public void The_items_are_name_then_relative_path_then_full_path_and_each_copies_its_text()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        var written = new List<string>();
        var reports = new List<(string, bool)>();

        // The entries come in any order: the menu's order is name, relative, absolute.
        IReadOnlyList<PaletteCommand> items = Items(app, [Absolute, Relative, Name], written, reports);
        Assert.Equal(["Copy name", "Copy relative path", "Copy full path"], items.Select(c => c.Name));

        foreach (PaletteCommand item in items)
        {
            item.Execute!();
        }

        Assert.Equal([Osc52.Build("readme.md"), Osc52.Build("docs/readme.md"), Osc52.Build(Absolute.Text)], written);
        Assert.Equal(
            [(FilePathMenu.Copied("readme.md"), false), (FilePathMenu.Copied("docs/readme.md"), false), (FilePathMenu.Copied(Absolute.Text), false)],
            reports);
    }

    [Fact]
    public void A_file_outside_every_repository_and_the_current_directory_has_no_relative_item()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");

        IReadOnlyList<FilePathEntry> entries = FilePaths.Describe(Path.Combine(Root, "other", "app.json"), Path.Combine(Root, "work"), _ => false);

        Assert.Equal(["Copy name", "Copy full path"], Items(app, entries).Select(c => c.Name));
    }

    [Fact]
    public void A_file_at_a_repository_root_has_no_relative_item_because_its_relative_path_is_its_name()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        var written = new List<string>();

        IReadOnlyList<FilePathEntry> entries = FilePaths.Describe(Path.Combine(Repo, "Cmdr.slnx"), Root, folder => folder == Repo);
        IReadOnlyList<PaletteCommand> items = Items(app, entries, written);

        Assert.Equal(["Copy name", "Copy full path"], items.Select(c => c.Name));
        items[0].Execute!();
        Assert.Equal([Osc52.Build("Cmdr.slnx")], written);
    }

    [Fact]
    public void A_chosen_item_writes_the_whole_path_through_OSC_52_and_reports_it()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        var written = new List<string>();
        var reports = new List<(string, bool)>();

        Items(app, [Absolute], written, reports)[0].Execute!();

        Assert.Equal([Osc52.Build(Absolute.Text)], written);
        Assert.Equal([(FilePathMenu.Copied(Absolute.Text), false)], reports);
    }

    [Fact]
    public void A_path_over_the_limit_is_not_copied_and_the_report_is_an_error()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        var written = new List<string>();
        var reports = new List<(string, bool)>();
        var huge = new FilePathEntry(FilePathKind.Absolute, "/" + new string('a', Osc52.MaxBytes + 1));

        Items(app, [huge], written, reports)[0].Execute!();

        Assert.Empty(written);
        Assert.Equal([(FilePathMenu.TooLarge, true)], reports);
    }
}
