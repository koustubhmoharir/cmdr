using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Core.Tests.Editing;

/// <summary>
/// Removing a block's last character retains a plain paragraph's empty source line or holds other block shapes in a pending edit.
/// </summary>
public sealed class LastCharacterTests
{
    [Fact]
    public void Backspace_of_the_last_character_of_a_last_paragraph_preserves_its_empty_line()
    {
        ViewEditResult.Replacement edit = Edit("a\n\nb", ViewEdit.DeleteBackward(RenderDocument.Parse("a\n\nb"), 4));

        Assert.Equal(new EditCase.Outcome("a\n\n", 3), EditCase.Apply("a\n\nb", edit));
        Assert.Null(edit.Then);
    }

    [Fact]
    public void Delete_of_the_last_character_of_the_first_paragraph_preserves_its_empty_line()
    {
        ViewEditResult.Replacement edit = Edit("a\n\nb", ViewEdit.DeleteForward(RenderDocument.Parse("a\n\nb"), 0));

        Assert.Equal(new EditCase.Outcome("\n\nb", 0), EditCase.Apply("a\n\nb", edit));
        Assert.Null(edit.Then);
    }

    [Theory]
    [InlineData("a\n\nb\n\nc", 4, "a\n\n\n\nc", 3)]
    [InlineData("a\r\n\r\nb\r\n\r\nc", 6, "a\r\n\r\n\r\n\r\nc", 5)]
    public void Deleting_a_middle_paragraph_preserves_both_separators(string source, int caret, string expected, int expectedCaret)
    {
        ViewEditResult.Replacement edit = Edit(source, ViewEdit.DeleteBackward(RenderDocument.Parse(source), caret));

        Assert.Equal(new EditCase.Outcome(expected, expectedCaret), EditCase.Apply(source, edit));
        Assert.Null(edit.Then);
    }

    [Fact]
    public void Deleting_the_last_character_of_a_heading_holds_a_heading_marker_above_the_next_block()
    {
        ViewEditResult.Replacement edit = Edit("# a\n\nb", ViewEdit.DeleteForward(RenderDocument.Parse("# a\n\nb"), 2));

        Assert.Equal(new EditCase.Outcome("b", 0), EditCase.Apply("# a\n\nb", edit));
        Assert.Equal(new ViewEditResult.Pending(0, "# ", PendingPlacement.Above, string.Empty, "\n\n"), edit.Then);
    }

    [Fact]
    public void Deleting_the_last_character_of_an_item_leaves_the_empty_item_above_the_next_one()
    {
        ViewEditResult.Replacement edit = Edit("- a\n- b", ViewEdit.DeleteForward(RenderDocument.Parse("- a\n- b"), 2));

        Assert.Equal(new EditCase.Outcome("- \n- b", 2), EditCase.Apply("- a\n- b", edit));
        Assert.Null(edit.Then);
    }

    [Fact]
    public void Deleting_the_last_character_of_a_last_item_leaves_the_empty_item()
    {
        ViewEditResult.Replacement edit = Edit("x\n\n- a", ViewEdit.DeleteBackward(RenderDocument.Parse("x\n\n- a"), 6));

        Assert.Equal(new EditCase.Outcome("x\n\n- ", 5), EditCase.Apply("x\n\n- a", edit));
        Assert.Null(edit.Then);
    }

    // Right under a paragraph a bare marker underlines it as a heading, so the empty item is written apart from it.
    [Fact]
    public void Deleting_the_last_character_of_an_item_under_a_paragraph_leaves_the_empty_item_in_the_source()
    {
        ViewEditResult.Replacement edit = Edit("a\n- b", ViewEdit.DeleteForward(RenderDocument.Parse("a\n- b"), 4));

        Assert.Equal(new EditCase.Outcome("a\n\n- ", 5), EditCase.Apply("a\n- b", edit));
        Assert.Null(edit.Then);
    }

    [Fact]
    public void Deleting_the_last_character_of_the_only_heading_holds_its_marker_inline_at_the_start()
    {
        ViewEditResult.Replacement edit = Edit("# a", ViewEdit.DeleteForward(RenderDocument.Parse("# a"), 2));

        Assert.Equal(new EditCase.Outcome(string.Empty, 0), EditCase.Apply("# a", edit));
        Assert.Equal(new ViewEditResult.Pending(0, "# ", PendingPlacement.Inline, "# "), edit.Then);
    }

    [Fact]
    public void Deleting_the_last_character_of_the_only_item_keeps_its_marker()
    {
        ViewEditResult.Replacement edit = Edit("- a", ViewEdit.DeleteForward(RenderDocument.Parse("- a"), 2));

        Assert.Equal(new EditCase.Outcome("- ", 2), EditCase.Apply("- a", edit));
        Assert.Null(edit.Then);
    }

    [Fact]
    public void Deleting_the_last_character_of_the_only_quote_paragraph_holds_its_bar()
    {
        ViewEditResult.Replacement edit = Edit("> a", ViewEdit.DeleteForward(RenderDocument.Parse("> a"), 2));

        Assert.Equal(new ViewEditResult.Pending(0, "> ", PendingPlacement.Inline, "│ "), edit.Then);
    }

    [Fact]
    public void Deleting_the_only_block_keeps_the_blank_lines_around_it()
    {
        ViewEditResult.Replacement edit = Edit("\n\na", ViewEdit.DeleteForward(RenderDocument.Parse("\n\na"), 2));

        Assert.Equal(new EditCase.Outcome("\n\n", 2), EditCase.Apply("\n\na", edit));
    }

    [Fact]
    public void Typing_into_the_held_marker_of_an_empty_document_writes_the_block_back()
    {
        Assert.Equal(new EditCase.Outcome("# x", 3), EditCase.Type(string.Empty, 0, "x", new ViewEditResult.Pending(0, "# ", PendingPlacement.Inline, "# ")));
    }

    [Fact]
    public void Typing_into_a_held_item_marker_of_an_empty_document_writes_the_item()
    {
        Assert.Equal(new EditCase.Outcome("- x", 3), EditCase.Type(string.Empty, 0, "x", new ViewEditResult.Pending(0, "- ", PendingPlacement.Inline, "• ")));
    }

    [Fact]
    public void Typing_a_plain_character_into_an_empty_document_writes_a_paragraph()
    {
        Assert.Equal(new EditCase.Outcome("a", 1), EditCase.Type(string.Empty, 0, "a", new ViewEditResult.Pending(0, string.Empty, PendingPlacement.Inline, string.Empty)));
    }

    [Fact]
    public void A_markup_character_typed_into_a_held_heading_marker_is_escaped()
    {
        Assert.Equal(new EditCase.Outcome("# \\#", 4), EditCase.Type(string.Empty, 0, "#", new ViewEditResult.Pending(0, "# ", PendingPlacement.Inline, "# ")));
    }

    [Fact]
    public void A_space_typed_into_an_empty_document_with_a_held_marker_leaves_the_pending_unchanged()
    {
        var held = new ViewEditResult.Pending(0, "# ", PendingPlacement.Inline, "# ");

        Assert.Equal(held, EditCase.Held(ViewEdit.Insert(RenderDocument.Parse(string.Empty), 0, " ", held)));
    }

    [Fact]
    public void Typing_below_a_held_paragraph_writes_the_block_back_after_its_separator()
    {
        Assert.Equal(new EditCase.Outcome("a\n\nx", 4), EditCase.Type("a", 1, "x", new ViewEditResult.Pending(1, "\n\n", PendingPlacement.Below, string.Empty)));
    }

    [Fact]
    public void Typing_below_a_held_item_writes_the_item_with_its_marker()
    {
        Assert.Equal(new EditCase.Outcome("x\n\n- y", 6), EditCase.Type("x", 1, "y", new ViewEditResult.Pending(1, "\n\n- ", PendingPlacement.Below, "• ")));
    }

    [Fact]
    public void Typing_above_a_held_item_writes_the_item_before_the_next_one()
    {
        Assert.Equal(new EditCase.Outcome("- x\n- b", 3), EditCase.Type("- b", 2, "x", new ViewEditResult.Pending(2, string.Empty, PendingPlacement.Above, "• ", "\n- ")));
    }

    [Fact]
    public void Typing_above_a_held_heading_marker_writes_a_heading_and_keeps_the_next_block()
    {
        Assert.Equal(new EditCase.Outcome("# x\n\nb", 3), EditCase.Type("b", 0, "x", new ViewEditResult.Pending(0, "# ", PendingPlacement.Above, string.Empty, "\n\n")));
    }

    [Theory]
    [InlineData("- a\n  - x¦\ntext", "- a\n  - ¦text")]
    [InlineData("- a\n  - x¦\n    text", "- a\n  - ¦text")]
    public void Emptying_a_first_line_pulls_up_the_line_that_continues_it(string marked, string expected)
    {
        int caret = marked.IndexOf('¦');
        EditCase.Outcome outcome = EditCase.Backspace(marked.Remove(caret, 1), caret);

        Assert.Equal(expected, outcome.Text.Insert(outcome.Caret, "¦"));
    }

    private static ViewEditResult.Replacement Edit(string source, ViewEditResult result) => EditCase.Edit(source, result);
}
