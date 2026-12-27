using Mdedit.Core;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Core.Tests.Editing;

/// <summary>Enter: the split of a block, the pending blocks at its start and end, the line break in code, and the ending of a list or a quote.</summary>
public sealed class EnterTests
{
    // The caret at the end of a block is before the marks that close it, so the new block must be written after them.
    [Theory]
    [InlineData("ab `c`", 5, "ab `c`\n\nd")]
    [InlineData("ab **c**", 6, "ab **c**\n\nd")]
    [InlineData("ab ***`c`***", 8, "ab ***`c`***\n\nd")]
    [InlineData("ab [c](u)", 5, "ab [c](u)\n\nd")]
    [InlineData("- *c*", 4, "- *c*\n- d")]
    [InlineData("# a `b`", 6, "# a `b`\n\nd")]
    [InlineData("# ab #", 4, "# ab #\n\nd")]
    [InlineData("> ~~c~~\n\nz", 5, "> ~~c~~\n>\n> d\n\nz")]
    public void A_block_typed_after_Enter_at_the_end_follows_the_closing_marks(string source, int caret, string expected)
    {
        ViewEditResult.Pending pending = EditCase.Held(EditCase.EnterAt(source, caret));

        EditCase.Outcome outcome = EditCase.Type(source, caret, "d", pending);

        Assert.Equal(expected, outcome.Text);
        Assert.Equal(expected.IndexOf('d') + 1, outcome.Caret);
    }

    [Fact]
    public void A_paste_after_Enter_at_the_end_follows_the_closing_marks()
    {
        ViewEditResult.Pending pending = EditCase.Held(EditCase.EnterAt("ab `c`", 5));

        Assert.Equal(new EditCase.Outcome("ab `c`\n\nde", 10), EditCase.Paste("ab `c`", 5, 5, "de", pending));
    }

    [Fact]
    public void Enter_in_the_middle_of_a_paragraph_splits_it_with_a_blank_line()
    {
        Assert.Equal(new EditCase.Outcome("a\n\nb", 3), EditCase.Enter("ab", 1));
    }

    [Fact]
    public void Enter_preserves_spaces_on_both_sides_of_the_split()
    {
        Assert.Equal(new EditCase.Outcome("one\n\n two", 5), EditCase.Enter("one two", 3));
        Assert.Equal(new EditCase.Outcome("one  \n\ntwo", 7), EditCase.Enter("one  two", 5));
        Assert.Equal(new EditCase.Outcome("abc \n\n def", 6), EditCase.Enter("abc  def", 4));
    }

    [Fact]
    public void Asciidoc_enter_preserves_both_adjacent_spaces()
    {
        const string source = "abc  def";
        AsciidocPlan split = Assert.IsType<AsciidocPlan>(AsciidocStructure.Enter(AsciidocSyntax.Instance.Parse(source), 4, false));
        Assert.Equal("abc \n\n{empty} def", split.Text);
        Assert.Equal(13, split.Caret);
    }

    [Fact]
    public void Asciidoc_enter_after_trailing_space_stays_in_the_paragraph()
    {
        const string source = "plain \n\n= Heading";
        AsciidocPlan split = Assert.IsType<AsciidocPlan>(AsciidocStructure.Enter(AsciidocSyntax.Instance.Parse(source), 6, false));
        Assert.Equal("plain \n\n\n\n= Heading", split.Text);
        Assert.Equal(8, split.Caret);
    }

    [Fact]
    public void Asciidoc_deleting_first_word_protects_the_remaining_leading_space()
    {
        var source = FormatSource.Of(AsciidocSyntax.Instance, "abc def");
        AsciidocPlan result = AsciidocEditing.Replace(source, 0, 3, "");
        Assert.Equal("{empty} def", result.Text);
        Assert.Equal(7, result.Caret);
    }

    [Fact]
    public void Enter_in_a_heading_splits_it_into_two_headings_of_the_same_level()
    {
        // "# a" + blank line + "# " + "b": the caret is before the "b", at 7.
        Assert.Equal(new EditCase.Outcome("# a\n\n# b", 7), EditCase.Enter("# ab", 3));
    }

    [Fact]
    public void Enter_in_a_quote_splits_it_with_a_blank_quote_line_and_the_bar_on_the_new_line()
    {
        // "> a", then the blank quote line ">", then "> " and "b".
        Assert.Equal(new EditCase.Outcome("> a\n>\n> b", 8), EditCase.Enter("> ab", 3));
    }

    [Fact]
    public void Enter_in_a_tight_list_item_makes_a_new_item_with_one_line_break()
    {
        Assert.Equal(new EditCase.Outcome("- a\n- b", 6), EditCase.Enter("- ab", 3));
    }

    [Fact]
    public void Enter_in_a_loose_list_item_makes_a_new_item_after_a_blank_line()
    {
        Assert.Equal(new EditCase.Outcome("- a\n\n- b\n\n- c", 12), EditCase.Enter("- a\n\n- bc", 8));
    }

    [Fact]
    public void Enter_in_a_tight_list_keeps_the_list_tight_with_the_new_item_in_it()
    {
        Assert.Equal(new EditCase.Outcome("- a\n- b\n- c", 10), EditCase.Enter("- a\n- bc", 7));
    }

    [Fact]
    public void Enter_in_an_ordered_item_numbers_the_new_item_one_after_the_old_with_its_delimiter()
    {
        Assert.Equal(new EditCase.Outcome("1. a\n2. b", 8), EditCase.Enter("1. ab", 4));
        Assert.Equal(new EditCase.Outcome("3) a\n4) b", 8), EditCase.Enter("3) ab", 4));
    }

    [Fact]
    public void Enter_in_a_task_item_makes_an_unchecked_task_item()
    {
        Assert.Equal(new EditCase.Outcome("- [ ] a\n- [ ] b", 14), EditCase.Enter("- [ ] ab", 7));
    }

    [Fact]
    public void Enter_in_a_nested_item_splits_the_nested_item_and_keeps_the_outer_indent()
    {
        // "- a", "  - b", then the new "  - " item and "c".
        Assert.Equal(new EditCase.Outcome("- a\n  - b\n  - c", 14), EditCase.Enter("- a\n  - bc", 9));
    }

    [Fact]
    public void Enter_in_a_code_block_writes_a_line_break_at_the_caret()
    {
        Assert.Equal(new EditCase.Outcome("```\na\nb\n```", 6), EditCase.Enter("```\nab\n```", 5));
    }

    [Fact]
    public void Enter_at_the_end_of_a_code_block_writes_an_empty_line_inside_the_block()
    {
        Assert.Equal(new EditCase.Outcome("```\nab\n\n```", 7), EditCase.Enter("```\nab\n```", 6));
    }

    [Fact]
    public void Enter_in_an_indented_code_block_writes_the_indentation_too()
    {
        Assert.Equal(new EditCase.Outcome("    a\n    b\n    cd", 10), EditCase.Enter("    ab\n    cd", 5));
    }

    [Fact]
    public void Enter_in_a_code_block_inside_a_quote_writes_the_bar_on_the_new_line()
    {
        Assert.Equal(new EditCase.Outcome("> ```\n> a\n> b\n> ```", 12), EditCase.Enter("> ```\n> ab\n> ```", 9));
    }

    [Fact]
    public void Enter_at_the_end_of_a_paragraph_holds_a_paragraph_below_and_writes_nothing()
    {
        ViewEditResult.Pending held = EditCase.Held(EditCase.EnterAt("ab", 2));

        Assert.Equal(new ViewEditResult.Pending(2, "\n\n", PendingPlacement.Below, string.Empty), held);
    }

    [Fact]
    public void Enter_at_the_end_of_a_heading_holds_a_paragraph_below()
    {
        Assert.Equal(new ViewEditResult.Pending(4, "\n\n", PendingPlacement.Below, string.Empty), EditCase.Held(EditCase.EnterAt("# ab", 4)));
    }

    [Fact]
    public void Enter_at_the_end_of_a_quote_paragraph_holds_a_quoted_paragraph_below_with_the_bar_shown()
    {
        Assert.Equal(new ViewEditResult.Pending(4, "\n>\n> ", PendingPlacement.Below, "│ "), EditCase.Held(EditCase.EnterAt("> ab", 4)));
    }

    [Fact]
    public void Enter_at_the_end_of_a_bullet_item_holds_a_new_item_below_with_its_bullet_shown()
    {
        Assert.Equal(new ViewEditResult.Pending(4, "\n- ", PendingPlacement.Below, "• "), EditCase.Held(EditCase.EnterAt("- ab", 4)));
    }

    [Fact]
    public void Enter_at_the_end_of_an_ordered_item_holds_the_next_number_below()
    {
        Assert.Equal(new ViewEditResult.Pending(4, "\n2. ", PendingPlacement.Below, "2. "), EditCase.Held(EditCase.EnterAt("1. a", 4)));
    }

    [Fact]
    public void Enter_at_the_end_of_a_task_item_holds_an_unchecked_task_item_below()
    {
        Assert.Equal(new ViewEditResult.Pending(7, "\n- [ ] ", PendingPlacement.Below, "• [ ] "), EditCase.Held(EditCase.EnterAt("- [ ] a", 7)));
    }

    [Fact]
    public void Enter_at_the_end_of_a_loose_item_holds_the_new_item_after_a_blank_line()
    {
        Assert.Equal(new ViewEditResult.Pending(8, "\n\n- ", PendingPlacement.Below, "• "), EditCase.Held(EditCase.EnterAt("- a\n\n- b", 8)));
    }

    [Fact]
    public void Enter_at_the_end_of_a_nested_last_item_holds_a_nested_item_below_with_the_outer_indent()
    {
        Assert.Equal(new ViewEditResult.Pending(9, "\n  - ", PendingPlacement.Below, "  ◦ "), EditCase.Held(EditCase.EnterAt("- a\n  - b", 9)));
    }

    [Fact]
    public void Enter_at_the_start_of_a_paragraph_holds_a_paragraph_above_with_its_tail()
    {
        Assert.Equal(new ViewEditResult.Pending(0, string.Empty, PendingPlacement.Above, string.Empty, "\n\n"), EditCase.Held(EditCase.EnterAt("ab", 0)));
    }

    [Fact]
    public void Enter_at_the_start_of_a_bullet_item_holds_a_new_item_above_with_the_items_marker_in_the_tail()
    {
        Assert.Equal(new ViewEditResult.Pending(2, string.Empty, PendingPlacement.Above, "• ", "\n- "), EditCase.Held(EditCase.EnterAt("- ab", 2)));
    }

    [Fact]
    public void Enter_at_the_start_of_an_ordered_item_holds_an_item_above_with_the_same_number()
    {
        Assert.Equal(new ViewEditResult.Pending(3, string.Empty, PendingPlacement.Above, "3. ", "\n3. "), EditCase.Held(EditCase.EnterAt("3. ab", 3)));
    }

    [Fact]
    public void Enter_at_the_start_of_a_loose_item_holds_the_item_above_after_a_blank_line()
    {
        Assert.Equal(new ViewEditResult.Pending(7, string.Empty, PendingPlacement.Above, "• ", "\n\n- "), EditCase.Held(EditCase.EnterAt("- a\n\n- b", 7)));
    }

    [Fact]
    public void Enter_at_the_start_of_a_heading_holds_a_paragraph_above_not_a_heading()
    {
        Assert.Equal(new ViewEditResult.Pending(2, string.Empty, PendingPlacement.Above, string.Empty, "\n\n"), EditCase.Held(EditCase.EnterAt("# ab", 2)));
    }

    [Fact]
    public void Enter_at_the_start_of_a_quote_paragraph_holds_a_quoted_paragraph_above()
    {
        Assert.Equal(new ViewEditResult.Pending(2, string.Empty, PendingPlacement.Above, "│ ", "\n>\n> "), EditCase.Held(EditCase.EnterAt("> ab", 2)));
    }

    [Fact]
    public void Enter_on_a_pending_item_ends_the_list_with_a_paragraph_after_it()
    {
        var item = new ViewEditResult.Pending(3, "\n- ", PendingPlacement.Below, "• ");

        Assert.Equal(new ViewEditResult.Pending(3, "\n\n", PendingPlacement.Below, string.Empty), EditCase.Held(EditCase.EnterAt("- a", 3, item)));
    }

    [Fact]
    public void Enter_on_a_pending_item_of_a_nested_list_ends_it_with_a_paragraph_in_the_parent_item()
    {
        var item = new ViewEditResult.Pending(9, "\n  - ", PendingPlacement.Below, "  ◦ ");

        Assert.Equal(new ViewEditResult.Pending(9, "\n\n  ", PendingPlacement.Below, "  "), EditCase.Held(EditCase.EnterAt("- a\n  - b", 9, item)));
    }

    [Fact]
    public void Enter_on_a_pending_paragraph_in_a_quote_ends_the_quote()
    {
        var paragraph = new ViewEditResult.Pending(4, "\n>\n> ", PendingPlacement.Below, "│ ");

        Assert.Equal(new ViewEditResult.Pending(4, "\n\n", PendingPlacement.Below, string.Empty), EditCase.Held(EditCase.EnterAt("> ab", 4, paragraph)));
    }

    [Fact]
    public void Enter_on_a_pending_paragraph_outside_any_container_changes_nothing()
    {
        var paragraph = new ViewEditResult.Pending(2, "\n\n", PendingPlacement.Below, string.Empty);

        Assert.Equal(paragraph, EditCase.Held(EditCase.EnterAt("ab", 2, paragraph)));
    }

    [Fact]
    public void A_held_inline_space_is_dropped_and_Enter_acts_at_the_caret()
    {
        Assert.Equal(new EditCase.Outcome("a\n\nb", 3), EditCase.Enter("ab", 1, new ViewEditResult.Pending(1, " ")));
    }

    [Fact]
    public void Enter_over_a_selection_removes_it_and_splits_where_it_started()
    {
        // "b " is removed, leaving "acd"; Enter then splits it between the "a" and the "cd".
        Assert.Equal(new EditCase.Outcome("a\n\ncd", 3), EditCase.EnterOver("ab cd", 1, 3));
    }

    [Fact]
    public void Enter_over_a_whole_paragraph_leaves_its_empty_line()
    {
        ViewEditResult.Replacement edit = EditCase.Edit("a\n\nb", ViewEdit.EnterOver(RenderDocument.Parse("a\n\nb"), 3, 4));

        Assert.Equal(new EditCase.Outcome("a\n\n", 3), EditCase.Apply("a\n\nb", edit));
        Assert.Null(edit.Then);
    }

    private static void Splits(string marked, string expected)
    {
        EditCase.Outcome outcome = EditCase.Enter(marked.Replace("¦", ""), marked.IndexOf('¦'));
        Assert.Equal(expected, outcome.Text.Insert(outcome.Caret, "¦"));
    }

    [Theory]
    [InlineData("a **o¦ne** b", "a **o**\n\n**¦ne** b")]
    [InlineData("a *o¦ne* b", "a *o*\n\n*¦ne* b")]
    [InlineData("a __o¦ne__ b", "a __o__\n\n__¦ne__ b")]
    [InlineData("a ~~o¦ne~~ b", "a ~~o~~\n\n~~¦ne~~ b")]
    [InlineData("a `o¦ne` b", "a `o`\n\n`¦ne` b")]
    [InlineData("a ***o¦ne*** b", "a ***o***\n\n***¦ne*** b")]
    [InlineData("**a _o¦ne_ b**", "**a _o_**\n\n**_¦ne_ b**")]
    [InlineData("**on ¦e**", "**on** \n\n**¦e**")]
    [InlineData("**on¦ e**", "**on**\n\n **¦e**")]
    [InlineData("a **¦one** b", "a \n\n**¦one** b")]
    [InlineData("a **one**¦ b", "a **one**\n\n¦ b")]
    [InlineData("a **o¦ne**\r\n", "a **o**\r\n\r\n**¦ne**\r\n")]
    [InlineData("- **a¦b**", "- **a**\n- **¦b**")]
    [InlineData("## **a¦b**", "## **a**\n\n## **¦b**")]
    public void Enter_inside_formatting_splits_the_phrase(string marked, string expected) => Splits(marked, expected);

    [Theory]
    [InlineData("a **o¦ne** b", "a **o  \n¦ne** b")]
    [InlineData("**one**¦", "**one**\\\n¦")]
    [InlineData("**one¦**", "**one**\\\n¦")]
    [InlineData("one ¦- two", "one   \n\\¦- two")]
    [InlineData("one¦# two", "one  \n\\¦# two")]
    [InlineData("one¦1. two", "one  \n¦1\\. two")]
    [InlineData("one¦> two", "one  \n\\¦> two")]
    [InlineData("one¦+ two", "one  \n\\¦+ two")]
    [InlineData("one¦===", "one  \n\\¦===")]
    [InlineData("one¦---", "one  \n\\¦---")]
    [InlineData("one¦\ntwo", "one\\\n¦two")]
    [InlineData("> a¦b", "> a  \n> ¦b")]
    [InlineData("1. a¦b", "1. a  \n   ¦b")]
    [InlineData("a¦b\r\n", "a  \r\n¦b\r\n")]
    [InlineData("## a¦b", "## a\n\n## ¦b")]
    [InlineData("a `co¦de` b", "a `co`  \n`¦de` b")]
    public void ShiftEnter_writes_a_hard_break_that_keeps_the_text(string marked, string expected)
    {
        string source = marked.Replace("¦", "");
        EditCase.Outcome outcome = EditCase.Apply(source, ViewEdit.HardBreak(RenderDocument.Parse(source), marked.IndexOf('¦')));
        Assert.Equal(expected, outcome.Text.Insert(outcome.Caret, "¦"));
    }

    [Theory]
    [InlineData("a [li¦nk](u) b")]
    public void ShiftEnter_is_refused_where_no_break_can_be_written(string marked) => Assert.Equal(EditMessages.CantEdit,
        EditCase.Refusal(ViewEdit.HardBreak(RenderDocument.Parse(marked.Replace("¦", "")), marked.IndexOf('¦'))));

    [Theory]
    [InlineData("[a¦b](u) c")]
    [InlineData("![a¦b](u) c")]
    [InlineData("[**a¦b**](u) c")]
    public void Enter_inside_a_link_or_image_is_refused(string marked) =>
        Assert.Equal(EditMessages.CantEdit, EditCase.Refusal(EditCase.EnterAt(marked.Replace("¦", ""), marked.IndexOf('¦'))));

    [Theory]
    [InlineData("one¦\ntwo", "one\n\n¦two")]
    [InlineData("one\n¦two", "one\n\n¦two")]
    [InlineData("one¦\\\ntwo", "one\n\n¦two")]
    [InlineData("one\\\n¦two", "one\n\n¦two")]
    [InlineData("one¦  \ntwo", "one\n\n¦two")]
    [InlineData("one  \n¦two", "one\n\n¦two")]
    [InlineData("one¦\\\r\ntwo", "one\r\n\r\n¦two")]
    [InlineData("**one¦\ntwo**", "**one**\n\n**¦two**")]
    [InlineData("> one¦\n> two", "> one\n>\n> ¦two")]
    [InlineData("- one¦\\\n  two", "- one\n- ¦two")]
    public void Enter_at_a_line_break_replaces_it_with_the_separator(string marked, string expected)
    {
        Splits(marked, expected);
    }

    [Fact]
    public void Enter_in_a_table_cell_moves_to_the_next_row_and_writes_nothing()
    {
        const string source = "| a | b |\n|---|---|\n| 1 | 2 |\n";

        Assert.Equal(new ViewEditResult.Move(source.IndexOf('1')), EditCase.EnterAt(source, source.IndexOf('a')));
    }
}
