using Shared.Core;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Tests;

/// <summary>
/// How the recent-configs picker looks on screen: the gutter and the bold selection, the colours of the name, the directory, the
/// repository name and the (not found) column, and no focus background on any row. Drawn with the ANSI driver and read back cell by cell.
/// </summary>
[Collection("Terminal GUI")]
public sealed class RecentPickerLookTests : IDisposable
{
    private const int Width = 100;
    private const int Height = 8;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "picker-look-" + Guid.NewGuid().ToString("N"));
    private readonly string _repo;
    private readonly string _store;
    private readonly string _present;
    private readonly string _plain;
    private readonly string _missing;

    public RecentPickerLookTests()
    {
        // The repository is "cmdr" (a .git folder), with docs/a.json and docs/missing.json (not written). plain/b.json is outside it.
        string repo = _repo = Path.Combine(_root, "cmdr");
        string docs = Path.Combine(repo, "docs");
        string plain = Path.Combine(_root, "plain");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        Directory.CreateDirectory(docs);
        Directory.CreateDirectory(plain);

        _present = Path.Combine(docs, "a.json");
        _plain = Path.Combine(plain, "b.json");
        _missing = Path.Combine(docs, "missing.json");
        File.WriteAllText(_present, "{}");
        File.WriteAllText(_plain, "{}");

        _store = Path.Combine(_root, "recent.json");
        RecentFiles seed = RecentFiles.Load(_store);
        seed.Add(_missing);
        seed.Add(_plain);
        seed.Add(_present);
        seed.TrySave();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void The_selected_row_is_gutted_and_bold_and_moving_the_selection_moves_the_mark()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);
        var picker = new RecentPicker<LookConfig>(
            app,
            RecentFiles.Load(_store),
            TryOpen,
            "Recent configs",
            KeyHints.Plain("Enter Open"),
            openFile: false,
            showError: null,
            pickFile: null,
            repoRootOf: directory => RepoRoot.Outermost(directory, folder => folder == _repo));

        try
        {
            List<TerminalScreen> screens = TerminalHarness.RunWindow(
                app,
                picker,
                Width,
                Height,
                () => picker.NewKeyDownEvent(Key.CursorDown));

            TerminalScreen first = screens[0];

            // Row 1 is selected: the gutter is "> " (RowOf finds that text), and every part of the row is bold.
            first.RowOf("> 1  a.json");
            Assert.True(StyleOf(first.At("> 1  a.json")).HasFlag(TextStyle.Bold));
            Assert.True(StyleOf(first.At("1  a.json")).HasFlag(TextStyle.Bold));
            Assert.True(StyleOf(first.At("1  a.json")).HasFlag(TextStyle.Faint));
            Assert.True(StyleOf(first.At("a.json")).HasFlag(TextStyle.Bold));

            // Row 2 is not: two spaces in the gutter, no bold.
            Assert.False(StyleOf(first.At("  2  b.json")).HasFlag(TextStyle.Bold));
            Assert.False(StyleOf(first.At("b.json")).HasFlag(TextStyle.Bold));

            // The title is on row 0 (no frame), and the list starts on row 1.
            Assert.StartsWith("Recent configs", first.Text(0));
            Assert.Equal(1, first.RowOf("> 1  a.json"));

            // Each part has its colour: every name is pale yellow, the directory grey, the repository name blue, and the missing column red.
            // The selected name is a block of that yellow with contrasting text, and only its own text is in the block (not its padding,
            // nor the gutter and the number).
            Color name = PickerColors.Name(first.Normal.Background);
            Attribute selectedName = SelectionColors.OnOwnColor(name, TextStyle.Bold, dimmed: false);
            Assert.Equal(selectedName, first.At("a.json"));
            int nameColumn = first.Text(1).IndexOf("a.json", StringComparison.Ordinal);
            Assert.Equal(selectedName, first.Cells[1][nameColumn + "a.json".Length - 1].Attribute);
            Assert.NotEqual(selectedName.Background, first.Cells[1][nameColumn + "a.json".Length].Attribute.Background);
            Assert.NotEqual(selectedName.Background, first.Cells[1][nameColumn - 1].Attribute.Background);
            Assert.NotEqual(selectedName.Background, first.At("1  a.json").Background);
            Assert.Equal(name, first.At("b.json").Foreground);
            Assert.NotEqual(PickerColors.Repo, name);
            Assert.Equal(first.Normal.Background, first.At("b.json").Background);
            Assert.Equal(PickerColors.Directory, first.At(_root).Foreground);
            Assert.Equal(PickerColors.Repo, first.At("cmdr" + Path.DirectorySeparatorChar + "docs").Foreground);
            Assert.Equal(PickerColors.Directory, first.At(Path.DirectorySeparatorChar + "docs").Foreground);
            Assert.Equal(PickerColors.Missing, first.At("(not found)").Foreground);

            // The plain row (outside the repository) has no repository colour.
            Assert.Equal(PickerColors.Directory, first.At(Path.Combine(_root, "plain")).Foreground);

            // No row takes the focus background: the rows keep the list's normal background.
            Assert.NotEqual(first.Focus.Background, first.Normal.Background);
            int firstRow = first.RowOf("a.json");
            int lastRow = first.RowOf("missing.json");
            for (int row = firstRow; row <= lastRow; row++)
            {
                for (int column = 0; column < Width; column++)
                {
                    Assert.NotEqual(first.Focus.Background, first.Cells[row][column].Attribute.Background);
                }
            }

            // Down moves the mark to row 2 and row 1 loses it.
            TerminalScreen moved = screens[1];
            Assert.True(StyleOf(moved.At("> 2  b.json")).HasFlag(TextStyle.Bold));
            Assert.False(StyleOf(moved.At("1  a.json")).HasFlag(TextStyle.Bold));
            Assert.DoesNotContain("> 1", moved.Text(moved.RowOf("a.json")));
        }
        finally
        {
            picker.Dispose();
        }
    }

    [Fact]
    public void The_title_is_on_row_0_and_the_list_and_the_empty_line_fill_from_row_1_to_the_hints_row()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);
        string emptyStore = Path.Combine(_root, "empty.json");
        var picker = new RecentPicker<LookConfig>(
            app, RecentFiles.Load(emptyStore), TryOpen, "Recent configs", KeyHints.Plain("Enter Open"), openFile: false, showError: null, pickFile: null);

        try
        {
            List<TerminalScreen> screens = TerminalHarness.RunWindow(app, picker, Width, Height);

            // The title bar is the first row, with nothing before the title; the empty line is the first row under it, at column 0.
            Assert.StartsWith("Recent configs", screens[0].Text(0));
            Assert.Equal(1, screens[0].RowOf("No recent configs."));
            Assert.StartsWith("No recent configs.", screens[0].Text(1));
            Assert.Equal(1, picker.EmptyLine.Frame.Y);
            Assert.Equal(0, picker.EmptyLine.Frame.X);

            // The list fills the rows between the title and the hints row, edge to edge.
            Assert.Equal(new System.Drawing.Rectangle(0, 1, Width, Height - 2), picker.Rows.Frame);
            Assert.Equal(Height - 1, screens[0].RowOf("Enter Open"));
        }
        finally
        {
            picker.Dispose();
        }
    }

    private static TextStyle StyleOf(Attribute attribute) => attribute.Style;

    private static (LookConfig? Value, string? Error) TryOpen(string path) => (new LookConfig(path), null);

    private sealed record LookConfig(string Source);
}
