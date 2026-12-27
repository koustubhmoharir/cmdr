using Terminal.Gui.Input;
using Mdedit.Core.Render;

namespace Mdedit.Tests;

public sealed partial class MainWindowTests
{
    [Fact]
    public void Completed_markdown_has_separate_literal_and_format_undo_steps()
    {
        Key[] typed = "**hello**".Select(c => new Key(c)).ToArray();
        Assert.Equal("**hello**x\n", Keys("¦x\n", false, "notes.md", typed));
        Assert.Equal(@"\*\*hello\*\*x" + "\n", Keys("¦x\n", false, "notes.md", [.. typed, Key.Z.WithCtrl]));
        Assert.Equal(@"\*\*hello\*x" + "\n", Keys("¦x\n", false, "notes.md", [.. typed, Key.Z.WithCtrl, Key.Z.WithCtrl]));
        Assert.Equal("**hello**x\n", Keys("¦x\n", false, "notes.md", [.. typed, Key.Z.WithCtrl, Key.Y.WithCtrl]));
    }

    [Fact]
    public void Arrow_steps_choose_whether_typing_extends_bold()
    {
        Assert.Equal("**abx** c\n", Keys("**ab¦** c\n", false, "notes.md", Key.CursorLeft, Key.X));
        Assert.Equal("**ab**x c\n", Keys("**ab¦** c\n", false, "notes.md", Key.X));
    }
    [Fact]
    public void TypingFormat_toggles_bold_and_italic_for_new_text()
    {
        Assert.Equal("**ab**x\n", Keys("¦x\n", false, "notes.md", Key.B.WithCtrl, Key.A, Key.B));
        Assert.Equal("***a***x\n", Keys("¦x\n", false, "notes.md", Key.B.WithCtrl, Key.I.WithCtrl, Key.A));
    }

    [Fact]
    public void TypingFormat_can_be_disabled_at_the_end_of_bold()
    {
        Assert.Equal("**ab**x c\n", Keys("**ab¦** c\n", false, "notes.md", Key.CursorLeft, Key.B.WithCtrl, Key.X));
    }

    [Fact]
    public void TypingFormat_disables_bold_inside_and_at_start()
    {
        Assert.Equal("**a**x**b** c\n", Keys("**a¦b** c\n", false, "notes.md", Key.B.WithCtrl, Key.X));
        Assert.Equal("x**ab** c\n", Keys("**¦ab** c\n", false, "notes.md", Key.B.WithCtrl, Key.X));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TypingFormat_splits_nested_styles_and_preserves_the_other(bool disableBold)
    {
        string text = Keys("***a¦b*** c\n", false, "notes.md", disableBold ? Key.B.WithCtrl : Key.I.WithCtrl, Key.X);
        var doc = RenderDocument.Parse(text);
        Assert.Equal("axb c", TextExtraction.PlainText(doc, 0, text.Length).Trim());
        int x = text.IndexOf('x');
        var block = doc.Blocks[0];
        Assert.Equal(!disableBold, block.InlineSpans.Any(s => s.Kind == InlineSpanKind.Strong && block.Start + s.InnerStart <= x && x < block.Start + s.InnerEnd));
        Assert.Equal(disableBold, block.InlineSpans.Any(s => s.Kind == InlineSpanKind.Emphasis && block.Start + s.InnerStart <= x && x < block.Start + s.InnerEnd));
    }

    [Theory]
    [InlineData("* ¦[ ] o\n", "* [ ] xyo\n")]
    [InlineData("- ¦[ ] o\n", "- [ ] xyo\n")]
    [InlineData("# \\¦*T\n", "# xy\\*T\n")]
    public void Typing_at_a_task_box_or_an_escape_lands_outside_it(string before, string after)
    {
        Assert.Equal(after, Keys(before, false, "notes.md", Key.X, Key.Y));
        Assert.Equal(before.Replace("¦", ""), Keys(before, false, "notes.md", Key.X, Key.Z.WithCtrl));
    }

    [Theory]
    [InlineData("¦u\n", "#z", "\\#**z**u\n", "#zu", "z")]
    [InlineData("x ¦u\n", "#zw", "x #**zw**u\n", "x #zwu", "zw")]
    [InlineData("¦**o\n", "q", null, "q**o", "q")]
    [InlineData("¦**o\n", "qr", null, "qr**o", "qr")]
    public void A_typing_style_writes_only_marks_that_read_back(string before, string typed, string? after, string shown, string bold)
    {
        string text = Keys(before, false, "notes.md", [Key.B.WithCtrl, .. typed.Select(c => new Key(c))]);
        if (after is not null) Assert.Equal(after, text);
        var block = RenderDocument.Parse(text).Blocks.Single();
        var cells = block.Runs.SelectMany(run => run.Cells).ToArray();
        Assert.Equal(shown, string.Concat(cells.Select(cell => cell.Text)));
        Assert.Equal(bold, string.Concat(cells.Where(cell => (cell.Style.Inline & InlineStyle.Strong) != 0).Select(cell => cell.Text)));
    }

}
