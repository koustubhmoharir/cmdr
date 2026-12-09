using Cmdr.Core.Config;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Tests;

/// <summary>
/// How the list colors its rows: the name of the focused row is drawn on its own color (a focused file row's path in the focus colors),
/// an exclusive group's name is in its own color, and a blocked command's name is dimmed.
/// </summary>
[Collection("Terminal GUI")]
public sealed class CommandListColorsDrawTests
{
    private const int Width = 60;
    private const int Height = 12;

    [Fact]
    public void The_focused_commands_name_is_on_its_own_color_in_black_text_and_its_mark_glyph_and_detail_do_not()
    {
        using TempSession temp = TempSession.Open(Groups());
        Drawn drawn = Draw(temp.Session, CommandFocus("alpha"), isCommandBlocked: null);

        CommandEntry alpha = Command(temp.Session, "alpha");
        int depth = TreeRows.ListDepth(alpha.Group);
        int mainLine = LineOf(drawn, alpha);
        int nameColumn = RowLayout.NameColumn + RowLayout.IndentOf(depth);
        int glyphColumn = RowLayout.GlyphColumn + RowLayout.IndentOf(depth);

        for (int c = nameColumn; c < nameColumn + "alpha".Length; c++)
        {
            Assert.Equal(new Color(0xE8, 0xD8, 0xB0), drawn.Bg(mainLine, c));
            Assert.Equal(new Color(0x00, 0x00, 0x00), drawn.Fg(mainLine, c));
            Assert.Equal(TextStyle.None, drawn.Style(mainLine, c));
        }

        Assert.Equal(drawn.Normal.Background, drawn.Bg(mainLine, RowLayout.MarkColumn));
        Assert.Equal(drawn.Normal.Background, drawn.Bg(mainLine, glyphColumn));
        for (int c = 0; c < Width; c++)
        {
            Assert.Equal(drawn.Normal.Background, drawn.Bg(mainLine + 1, c));
        }
    }

    [Fact]
    public void A_focused_exclusive_groups_name_is_on_the_exclusive_group_color_in_black_text()
    {
        using TempSession temp = TempSession.Open(Groups());
        Drawn drawn = Draw(temp.Session, GroupFocus("excl"), isCommandBlocked: null);

        GroupEntry excl = temp.Session.AllGroups.Single(group => group.Name == "excl");
        int header = HeaderLineOf(drawn, excl);
        int nameColumn = RowLayout.IndentOf(TreeRows.ListDepth(excl)) + 2;

        for (int c = nameColumn; c < nameColumn + "excl".Length; c++)
        {
            Assert.Equal(new Color(0xD6, 0x70, 0xD6), drawn.Bg(header, c));
            Assert.Equal(new Color(0x00, 0x00, 0x00), drawn.Fg(header, c));
        }
    }

    [Fact]
    public void A_focused_blocked_commands_name_is_on_the_mixed_background_with_light_gray_text()
    {
        using TempSession temp = TempSession.Open(Groups());
        Drawn drawn = Draw(temp.Session, CommandFocus("alpha"), isCommandBlocked: entry => entry.Name == "alpha");

        CommandEntry alpha = Command(temp.Session, "alpha");
        int line = LineOf(drawn, alpha);
        int nameColumn = RowLayout.NameColumn + RowLayout.IndentOf(TreeRows.ListDepth(alpha.Group));

        for (int c = nameColumn; c < nameColumn + "alpha".Length; c++)
        {
            Assert.Equal(new Color(116, 108, 88), drawn.Bg(line, c));
            Assert.Equal(new Color(0xC0, 0xC0, 0xC0), drawn.Fg(line, c));
        }
    }

    [Fact]
    public void A_focused_file_rows_path_is_in_the_focus_colors()
    {
        using TempSession temp = TempSession.Open(Groups());
        Drawn drawn = Draw(temp.Session, row => row is FileRow, isCommandBlocked: null);

        int fileLine = Enumerable.Range(0, drawn.Source.Lines.Count).First(index =>
            !drawn.Source.Lines.IsDetail(index) && drawn.Rows[drawn.Source.Lines.Lines[index].RowIndex] is FileRow);
        string path = temp.Session.MainSource.DisplayPath;
        Assert.NotEqual(drawn.Normal.Background, drawn.Focus.Background);
        for (int c = 2; c < Math.Min(Width, 2 + path.Length); c++)
        {
            Assert.Equal(drawn.Focus.Background, drawn.Bg(fileLine, c));
            Assert.Equal(drawn.Focus.Foreground, drawn.Fg(fileLine, c));
        }
    }

    [Fact]
    public void An_unfocused_exclusive_groups_name_uses_the_exclusive_group_color()
    {
        using TempSession temp = TempSession.Open(Groups());
        Drawn drawn = Draw(temp.Session, CommandFocus("alpha"), isCommandBlocked: null);

        GroupEntry excl = temp.Session.AllGroups.Single(group => group.Name == "excl");
        int header = HeaderLineOf(drawn, excl);
        int nameColumn = RowLayout.IndentOf(TreeRows.ListDepth(excl)) + 2;
        Color expected = ListColors.ExclusiveGroupName(drawn.Normal.Background);

        for (int c = nameColumn; c < nameColumn + "excl".Length; c++)
        {
            Assert.Equal(expected, drawn.Fg(header, c));
        }
    }

    [Fact]
    public void A_plain_groups_name_uses_the_group_color()
    {
        using TempSession temp = TempSession.Open(Groups());
        Drawn drawn = Draw(temp.Session, CommandFocus("alpha"), isCommandBlocked: null);

        GroupEntry plain = temp.Session.AllGroups.Single(group => group.Name == "plain");
        int header = HeaderLineOf(drawn, plain);
        int nameColumn = RowLayout.IndentOf(TreeRows.ListDepth(plain)) + 2;

        Assert.Equal(ListColors.GroupName(drawn.Normal.Background), drawn.Fg(header, nameColumn));
    }

    [Fact]
    public void A_blocked_commands_name_has_its_foreground_dimmed()
    {
        using TempSession temp = TempSession.Open(Groups());
        Drawn drawn = Draw(temp.Session, CommandFocus("alpha"), isCommandBlocked: entry => entry.Name == "beta");

        CommandEntry beta = Command(temp.Session, "beta");
        int line = LineOf(drawn, beta);
        int nameColumn = RowLayout.NameColumn + RowLayout.IndentOf(TreeRows.ListDepth(beta.Group));
        // The expected look is the one Dim gives on the background the list drew with: a mix of the colors when the background is
        // known, faint on the terminal default.
        var plain = new Attribute(ListColors.CommandName(drawn.Normal.Background), drawn.Normal.Background, TextStyle.None);
        Attribute dimmed = ListColors.Dim(plain);

        Assert.True(dimmed.Foreground != plain.Foreground || dimmed.Style != plain.Style, "Dim changed nothing");
        for (int c = nameColumn; c < nameColumn + "beta".Length; c++)
        {
            Assert.Equal(dimmed.Foreground, drawn.Fg(line, c));
            Assert.Equal(dimmed.Style, drawn.Style(line, c));
        }
    }

    private static GroupSpec[] Groups() => new[]
    {
        new GroupSpec
        {
            Name = "excl",
            Mode = GroupMode.Exclusive,
            Items = { Command("alpha"), Command("beta") },
        },
        new GroupSpec { Name = "plain", Items = { Command("gamma") } },
    };

    /// <summary>The focus of the main line of the command with the given name.</summary>
    private static Func<ListRow, bool> CommandFocus(string name) => row => row is CommandRow command && command.Entry.Name == name;

    /// <summary>The focus of the header of the group with the given name.</summary>
    private static Func<ListRow, bool> GroupFocus(string name) => row => row is GroupRow group && group.Group.Name == name;

    /// <summary>A command with the given name, run by the shell.</summary>
    private static CommandSpec Command(string name) => new() { Name = name, Program = "sh" };

    private static CommandEntry Command(CmdrSession session, string name) =>
        session.AllEntries.Single(entry => entry.Name == name);

    /// <summary>The display line of the main line of a command.</summary>
    private static int LineOf(Drawn drawn, CommandEntry entry) =>
        Enumerable.Range(0, drawn.Source.Lines.Count).First(line =>
            !drawn.Source.Lines.IsDetail(line)
            && drawn.Rows[drawn.Source.Lines.Lines[line].RowIndex] is CommandRow row
            && ReferenceEquals(row.Entry, entry));

    /// <summary>The display line of the header of a group.</summary>
    private static int HeaderLineOf(Drawn drawn, GroupEntry group) =>
        Enumerable.Range(0, drawn.Source.Lines.Count).First(line =>
            drawn.Rows[drawn.Source.Lines.Lines[line].RowIndex] is GroupRow row
            && ReferenceEquals(row.Group, group));

    /// <summary>
    /// The attribute of each cell of the list, and the normal and focus attributes the list drew with. The cells are read by row and
    /// column, where a row is a line of the list.
    /// </summary>
    private sealed record Drawn(Attribute?[][] Attrs, Attribute Normal, Attribute Focus, IReadOnlyList<ListRow> Rows, CommandListSource Source)
    {
        /// <summary>The background of a cell. The terminal default when the cell has no attribute.</summary>
        public Color Bg(int row, int column) => Attrs[row][column]?.Background ?? Color.None;

        /// <summary>The foreground of a cell. The terminal default when the cell has no attribute.</summary>
        public Color Fg(int row, int column) => Attrs[row][column]?.Foreground ?? Color.None;

        /// <summary>The style of a cell. None when the cell has no attribute.</summary>
        public TextStyle Style(int row, int column) => Attrs[row][column]?.Style ?? TextStyle.None;
    }

    /// <summary>
    /// Draws the command list of the session in a list of the test size, with the main line of the first row for which
    /// <paramref name="isFocus"/> is true selected, and the commands for which <paramref name="isCommandBlocked"/> is true blocked.
    /// Returns the attribute of each cell.
    /// </summary>
    private static Drawn Draw(CmdrSession session, Func<ListRow, bool> isFocus, Func<CommandEntry, bool>? isCommandBlocked)
    {
        var source = new CommandListSource(
            new Selection(),
            new HashSet<object>(ReferenceEqualityComparer.Instance),
            isCommandBlocked: isCommandBlocked);
        IReadOnlyList<ListRow> rows = session.BuildRows();
        source.Rows = rows;

        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);

        var list = new ListView { X = 0, Y = 0, Width = Width, Height = Height, Source = source };
        var window = new Window { X = 0, Y = 0, Width = Width, Height = Height, BorderStyle = LineStyle.None };
        window.Add(list);

        Drawn? result = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
        {
            list.SelectedItem = Enumerable.Range(0, source.Lines.Count).First(line =>
                !source.Lines.IsDetail(line) && isFocus(rows[source.Lines.Lines[line].RowIndex]));
            list.SetNeedsDraw();
            app.LayoutAndDraw();

            var driver = app.Driver!;
            var attrs = new Attribute?[Height][];
            for (int r = 0; r < Height; r++)
            {
                attrs[r] = new Attribute?[Width];
                for (int c = 0; c < Width; c++)
                {
                    attrs[r][c] = driver.Contents![r, c].Attribute;
                }
            }

            result = new Drawn(attrs, list.GetAttributeForRole(VisualRole.Normal), list.GetAttributeForRole(VisualRole.Focus), rows, source);
            app.RequestStop(window);
            return false;
        });
        app.Run(window);
        return result ?? throw new InvalidOperationException("The list was not drawn.");
    }
}
