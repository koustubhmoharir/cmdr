using Terminal.Gui.Input;

namespace Mdedit.Tests;

public sealed partial class RenderedViewTests
{
    [Fact]
    public void Asciidoc_color_survives_active_span_and_caret_exit()
    {
        const string text = "[.red]#hot# now";
        var view = new Mdedit.Tui.RenderedView(Mdedit.Core.AsciidocSyntax.Instance.Parse(text)) { EditableFormatted = true };
        var result = Run(view,
            v => { v.PlaceCaret(10, null); v.SetInsertionOffset(10); },
            v => v.HandleKey(Key.CursorRight));
        var red = Mdedit.Tui.AsciidocPalette.Combination("red");
        foreach (int frame in new[] { 1, 3 })
        {
            var attr = result.Screens[frame].Cells[0][2].Attribute;
            Assert.Equal(red.Text, attr.Foreground);
            Assert.Equal(red.Background, attr.Background);
            Assert.Equal(frame == 1, attr.Style.HasFlag(Terminal.Gui.Drawing.TextStyle.DoubleUnderline));
        }
        Assert.Equal(result.Snaps[0].Cursor, result.Snaps[1].Cursor);
    }

    [Fact]
    public void Arrows_visit_both_sides_of_hidden_markers()
    {
        var view = View("a **bold** z");
        view.EditableFormatted = true;
        var offsets = new List<int>();
        var columns = new List<int>();
        Run(view, v => v.PlaceCaret(1, null),
            v => { for (int i = 0; i < 9; i++) { v.HandleKey(Key.CursorRight); offsets.Add(v.InsertionOffset); columns.Add(v.CursorColumn); } });
        Assert.Equal(new[] { 2, 4, 5, 6, 7, 8, 10, 11, 12 }, offsets);
        Assert.Equal(columns[0], columns[1]);
        Assert.Equal(columns[5], columns[6]);
    }

    [Fact]
    public void Click_after_formatted_word_selects_outside_and_explicit_offset_restores_inside()
    {
        var view = View("**word** tail");
        view.EditableFormatted = true;
        int click = -1, restored = -1;
        Run(view, v => v.HandleMouse(Click(6, 0)), v => click = v.InsertionOffset,
            v => { v.PlaceCaret(6, null); v.SetInsertionOffset(6); restored = v.InsertionOffset; });
        Assert.Equal(8, click);
        Assert.Equal(6, restored);
    }
    [Fact]
    public void Adjacent_spans_visit_each_shared_boundary_in_both_directions()
    {
        var view = View("*a*__b__");
        view.EditableFormatted = true;
        var forward = new List<int>();
        var backward = new List<int>();
        Run(view, v => { v.PlaceCaret(1, null); v.SetInsertionOffset(0); },
            v => { for (int i = 0; i < 6; i++) { v.HandleKey(Key.CursorRight); forward.Add(v.InsertionOffset); } },
            v => { for (int i = 0; i < 6; i++) { v.HandleKey(Key.CursorLeft); backward.Add(v.InsertionOffset); } });
        Assert.Equal(new[] { 1, 2, 3, 5, 6, 8 }, forward);
        Assert.Equal(new[] { 6, 5, 3, 2, 1, 0 }, backward);
    }

    [Fact]
    public void Nested_spans_visit_each_edge_at_the_same_column()
    {
        var view = View("**_word_**");
        view.EditableFormatted = true;
        var offsets = new List<int>();
        Run(view, v => { v.PlaceCaret(3, null); v.SetInsertionOffset(0); },
            v => { for (int i = 0; i < 8; i++) { v.HandleKey(Key.CursorRight); offsets.Add(v.InsertionOffset); } });
        Assert.Equal(new[] { 2, 3, 4, 5, 6, 7, 8, 10 }, offsets);
    }
    [Fact]
    public void Nested_spans_use_double_underline_without_moving_cells()
    {
        var view = View("**_word_**");
        view.EditableFormatted = true;
        var result = Run(view,
            v => { v.PlaceCaret(3, null); v.SetInsertionOffset(0); },
            v => v.HandleKey(Key.CursorRight),
            v => v.HandleKey(Key.CursorRight));
        var plain = result.Screens[1].Cells[0][2].Attribute;
        Assert.False(plain.Style.HasFlag(Terminal.Gui.Drawing.TextStyle.DoubleUnderline));
        foreach (int frame in new[] { 3, 5 })
        {
            var active = result.Screens[frame].Cells[0][2].Attribute;
            Assert.Equal(plain.Foreground, active.Foreground);
            Assert.True(active.Style.HasFlag(Terminal.Gui.Drawing.TextStyle.DoubleUnderline));
        }
        Assert.Equal(result.Snaps[0].Cursor, result.Snaps[1].Cursor);
        Assert.Equal(result.Snaps[1].Cursor, result.Snaps[2].Cursor);
        Assert.Equal(result.Screens[1].Cells[0][2].Grapheme, result.Screens[3].Cells[0][2].Grapheme);
    }
}
