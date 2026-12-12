using Shared.Tui;
using Terminal.Gui.App;

namespace Shared.Tui.Tests;

/// <summary>
/// The file path menu's items (<see cref="FilePathMenu.Commands(IApplication, IReadOnlyList{FilePathEntry}, Action{string}, Action{string, bool})"/>):
/// <c>Copy</c> and a path with no labels, one item for each different text, a path cut in the middle when the row is narrow while the filter still
/// matches it whole, and the copy (OSC 52, the clipboard and the report).
/// </summary>
[Collection("Terminal GUI")]
public sealed class FilePathMenuTests
{
    private static readonly FilePathEntry Relative = new("Relative to repository cmdr", "docs/readme.md");
    private static readonly FilePathEntry Absolute = new("Absolute", "/home/me/cmdr/docs/readme.md");
    private static readonly FilePathEntry Name = new("Name", "readme.md");

    private static IReadOnlyList<PaletteCommand> Items(IApplication app, IReadOnlyList<FilePathEntry> entries, List<string>? written = null, List<(string, bool)>? reports = null) =>
        FilePathMenu.Commands(app, entries, (written ?? []).Add, (text, error) => (reports ?? []).Add((text, error)));

    [Fact]
    public void Each_path_is_an_item_that_says_Copy_and_the_path_with_no_label()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");

        Assert.Equal(["Copy docs/readme.md", "Copy /home/me/cmdr/docs/readme.md", "Copy readme.md"], Items(app, [Relative, Absolute, Name]).Select(c => c.Name));
    }

    [Fact]
    public void The_same_text_is_one_item()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");

        // A file with no folder: the absolute path and the name can be the same text.
        Assert.Equal(["Copy readme.md"], Items(app, [new FilePathEntry("Absolute", "readme.md"), Name]).Select(c => c.Name));
    }

    [Fact]
    public void A_narrow_row_cuts_the_path_in_the_middle_and_keeps_the_verb()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        PaletteCommand command = Items(app, [Absolute])[0];

        string label = CommandPaletteRows.Label(command, 20);
        Assert.Equal(20, TextWidth.Columns(label));
        Assert.StartsWith("Copy /home", label, StringComparison.Ordinal);
        Assert.Contains("…", label, StringComparison.Ordinal);
        Assert.EndsWith("me.md", label.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_filter_matches_the_whole_path_even_where_the_row_shows_it_cut()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        IReadOnlyList<PaletteCommand> items = Items(app, [Absolute, Name]);

        // "cmdr/docs" is in the cut part of the narrow row, and still selects the absolute path.
        IReadOnlyList<FilterRow> rows = CommandPaletteRows.Rows(items, "cmdr/docs", 20);
        Assert.Single(rows);
        Assert.Equal(0, rows[0].Item);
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
        var huge = new FilePathEntry("Absolute", "/" + new string('a', Osc52.MaxBytes + 1));

        Items(app, [huge], written, reports)[0].Execute!();

        Assert.Empty(written);
        Assert.Equal([(FilePathMenu.TooLarge, true)], reports);
    }
}
