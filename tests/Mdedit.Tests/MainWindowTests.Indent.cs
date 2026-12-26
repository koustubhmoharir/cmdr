using Terminal.Gui.Input;

namespace Mdedit.Tests;

public sealed partial class MainWindowTests
{
    [Fact]
    public void Indent_list_item_and_undo()
    {
        Assert.Equal("- one\n  - two\n", Keys("- one\n- ¦two\n", false, "notes.md", Key.Tab));
        Assert.Equal("- one\n- two\n", Keys("- one\n- ¦two\n", false, "notes.md", Key.Tab, Key.Z.WithCtrl));
    }

    [Fact]
    public void Indent_outdents_nested_item_with_backspace()
    {
        Assert.Equal("- one\n- two\n", Keys("- one\n  - ¦two\n", false, "notes.md", Key.Backspace));
    }
    [Fact]
    public void Indent_moves_descendants_and_continuation_with_the_item()
    {
        Assert.Equal("- one\n  - two\n    continuation\n    - child\n- three\n",
            Keys("- one\n- ¦two\n  continuation\n  - child\n- three\n", false, "notes.md", Key.Tab));
    }

    [Fact]
    public void Indent_outdents_a_numbered_item_with_shift_tab()
    {
        Assert.Equal("1. one\n1. two\n", Keys("1. one\n   1. ¦two\n", false, "notes.md", Key.Tab.WithShift));
    }

    [Fact]
    public void Indent_code_line_and_undo()
    {
        Assert.Equal("```\n    code\n```\n", Keys("```\n¦code\n```\n", false, "notes.md", Key.Tab));
        Assert.Equal("```\ncode\n```\n", Keys("```\n¦code\n```\n", false, "notes.md", Key.Tab, Key.Z.WithCtrl));
    }

    [Fact]
    public void Indent_first_item_does_not_make_code()
    {
        Assert.Equal("- one\n- two\n", Keys("- ¦one\n- two\n", false, "notes.md", Key.Tab));
    }
    [Fact]
    public void Indent_shift_tab_unindents_a_code_line()
    {
        Assert.Equal("```\ncode\n```\n", Keys("```\n    ¦code\n```\n", false, "notes.md", Key.Tab.WithShift));
    }

    [Fact]
    public void Indent_backspace_unwraps_middle_item_into_separate_paragraph()
    {
        Assert.Equal("- one\n\ntwo\n- three\n", Keys("- one\n- ¦two\n- three\n", false, "notes.md", Key.Backspace));
    }
    [Fact]
    public void Indent_ordered_item_starts_nested_list_at_one()
    {
        Assert.Equal("1. one\n   1. two\n", Keys("1. one\n2. ¦two\n", false, "notes.md", Key.Tab));
    }
}
