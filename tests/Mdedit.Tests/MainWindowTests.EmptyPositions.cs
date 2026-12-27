using Terminal.Gui.Input;

namespace Mdedit.Tests;

public sealed partial class MainWindowTests
{
    private const string CommentLine = "**Comment:**";
    private const string EmptyParagraphMarkdown = CommentLine + "\n\n### 5. A suggested empty text gives different blanks\n\n**Workbook:**\n";

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void EmptyParagraph_placement_and_typing_preserve_rows(string nl)
    {
        string source = EmptyParagraphMarkdown.Replace("\n", nl);
        Session session = Run(Opened("notes.md", source), 80, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.End)),
            (_, w) => w.NewKeyDownEvent(Key.Enter),
            (_, w) =>
            {
                Assert.Equal(source.Insert(CommentLine.Length, nl + nl), w.Editor.Buffer.Text);
                Assert.Equal(2, w.View.CursorScreenPosition.Y);
            },
            (_, w) => w.NewKeyDownEvent(new Key('x')));
        Assert.Equal(source.Insert(CommentLine.Length, nl + nl + "x"), session.Window.Editor.Buffer.Text);
        Assert.Contains("5.", session.Screens[2].Line(4));
        Assert.Contains("x", session.Screens[^1].Line(2));
        Assert.Contains("5.", session.Screens[^1].Line(4));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Enter_on_empty_paragraph_adds_one_line(string nl)
    {
        string source = EmptyParagraphMarkdown.Replace("\n", nl);
        Session session = Run(Opened("notes.md", source), 80, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.End)),
            (_, w) => w.NewKeyDownEvent(Key.Enter),
            (_, w) => w.NewKeyDownEvent(Key.Enter),
            (_, w) =>
            {
                Assert.Equal(source.Insert(CommentLine.Length, nl + nl + nl), w.Editor.Buffer.Text);
                Assert.Equal(3, w.View.CursorScreenPosition.Y);
            },
            (_, w) => w.NewKeyDownEvent(Key.X));
        Assert.Equal(source.Insert(CommentLine.Length, nl + nl + nl + "x"), session.Window.Editor.Buffer.Text);
        Assert.Contains("x", session.Screens[^1].Line(3));
        Assert.Contains("5.", session.Screens[^1].Line(5));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Moving_from_empty_paragraph_keeps_rows_and_reaches_neighbor(bool up)
    {
        Key key = up ? Key.CursorUp : Key.CursorDown;
        string changed = EmptyParagraphMarkdown.Insert(CommentLine.Length, "\n\n");
        Session session = Run(Opened("notes.md", EmptyParagraphMarkdown), 80, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.End)),
            (_, w) => w.NewKeyDownEvent(Key.Enter),
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(key)));
        Assert.Equal(changed, session.Window.Editor.Buffer.Text);
        Assert.Contains("5.", session.Screens[^1].Line(4));
        Assert.Equal(up ? 0 : 4, session.Window.View.CursorScreenPosition.Y);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Backspace_or_undo_restores_source_and_caret(bool backspace)
    {
        Key key = backspace ? Key.Backspace : Key.Z.WithCtrl;
        Session session = Run(Opened("notes.md", EmptyParagraphMarkdown), 80, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.End)),
            (_, w) => w.NewKeyDownEvent(Key.Enter),
            (_, w) => w.NewKeyDownEvent(key));
        Assert.Equal(EmptyParagraphMarkdown, session.Window.Editor.Buffer.Text);
        Assert.Equal(CommentLine.Length, session.Window.View.InsertionOffset);
    }

    [Fact]
    public void Redo_restores_empty_paragraph_and_caret()
    {
        Session session = Run(Opened("notes.md", EmptyParagraphMarkdown), 80, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.End)),
            (_, w) => w.NewKeyDownEvent(Key.Enter),
            (_, w) => w.NewKeyDownEvent(Key.Z.WithCtrl),
            (_, w) => w.NewKeyDownEvent(Key.Y.WithCtrl));
        Assert.Equal(EmptyParagraphMarkdown.Insert(CommentLine.Length, "\n\n"), session.Window.Editor.Buffer.Text);
        Assert.Equal(2, session.Window.View.CursorScreenPosition.Y);
        Assert.Contains("5.", session.Screens[^1].Line(4));
    }

    [Fact]
    public void Reopened_empty_paragraph_can_be_reached_and_pasted_into()
    {
        string source = EmptyParagraphMarkdown.Insert(CommentLine.Length, "\n\n");
        Session session = Run(Opened("notes.md", source), 80, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.CursorDown)),
            (_, w) => Assert.Equal(2, w.View.CursorScreenPosition.Y),
            (app, _) => app.RaisePasteEvent("pasted"));
        Assert.Equal(source.Insert(CommentLine.Length + 2, "pasted"), session.Window.Editor.Buffer.Text);
        Assert.Contains("pasted", session.Screens[^1].Line(2));
        Assert.Contains("5.", session.Screens[^1].Line(4));
    }

    [Theory]
    [InlineData("One\n", "One\n\nx\n")]
    [InlineData("One\n\n- item\n", "One\n\nx\n\n- item\n")]
    [InlineData("One\n\n| A |\n|---|\n| B |\n", "One\n\nx\n\n| A |\n|---|\n| B |\n")]
    public void Empty_paragraph_before_block_or_document_end_accepts_text(string source, string expected)
    {
        Session session = Run(Opened("notes.md", source), 80, 12,
            (_, w) => w.View.PlaceCaret(3, null),
            (_, w) => w.NewKeyDownEvent(Key.Enter),
            (_, w) => w.NewKeyDownEvent(Key.X));
        Assert.Equal(expected, session.Window.Editor.Buffer.Text);
        Assert.Contains("x", session.Screens[^1].Line(2));
    }

    [Fact]
    public void ShiftEnter_at_end_creates_editable_hard_break()
    {
        Session session = Run(Opened("notes.md", EmptyParagraphMarkdown), 80, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.End)),
            (_, w) => w.NewKeyDownEvent(Key.Enter.WithShift),
            (_, w) => Assert.Equal(1, w.View.CursorScreenPosition.Y),
            (_, w) => w.NewKeyDownEvent(Key.X));
        Assert.Equal(EmptyParagraphMarkdown.Insert(CommentLine.Length, "\\\nx"), session.Window.Editor.Buffer.Text);
        Assert.Contains("x", session.Screens[^1].Line(1));
    }

    [Theory]
    [InlineData("- one\n- two", 5, "- one\\\n  x\n- two")]
    [InlineData("- one\r\n- two", 5, "- one\\\r\n  x\r\n- two")]
    [InlineData("> one\n\ntwo", 5, "> one\\\n> x\n\ntwo")]
    [InlineData("> one\n- two", 5, "> one\\\n> x\n- two")]
    [InlineData("1. one\n2. two", 6, "1. one\\\n   x\n2. two")]
    [InlineData("one **code** two", 8, "one **co  \nxde** two")]
    [InlineData("**one**", 5, "**one**\\\nx")]
    public void ShiftEnter_carries_the_containers_and_undoes(string source, int caret, string expected)
    {
        Run(Opened("notes.md", source), 80, 12,
            (_, w) => w.View.PlaceCaret(caret, null),
            (_, w) => w.NewKeyDownEvent(Key.Enter.WithShift),
            (_, w) => w.NewKeyDownEvent(Key.X),
            (_, w) =>
            {
                Assert.Equal(expected, w.Editor.Buffer.Text);
                w.NewKeyDownEvent(Key.Z.WithCtrl);
                w.NewKeyDownEvent(Key.Z.WithCtrl);
                Assert.Equal(source, w.Editor.Buffer.Text);
                Assert.Equal(caret, w.View.CursorOffset);
            });
    }

    [Theory]
    [InlineData("- one\n- two", 5)]
    [InlineData("> one\r\n\r\ntwo", 5)]
    public void Backspace_after_ShiftEnter_in_a_container_removes_the_break(string source, int caret)
    {
        Run(Opened("notes.md", source), 80, 12,
            (_, w) => w.View.PlaceCaret(caret, null),
            (_, w) => w.NewKeyDownEvent(Key.Enter.WithShift),
            (_, w) => w.NewKeyDownEvent(Key.Backspace),
            (_, w) => Assert.Equal(source, w.Editor.Buffer.Text));
    }

    [Theory]
    [InlineData("a **one** b", 5, "a **o**\n\n**xne** b")]
    [InlineData("a **one** b\r\n", 5, "a **o**\r\n\r\n**xne** b\r\n")]
    public void Enter_inside_bold_is_one_undo_step(string source, int caret, string expected)
    {
        Run(Opened("notes.md", source), 80, 12,
            (_, w) => w.View.PlaceCaret(caret, null),
            (_, w) => w.NewKeyDownEvent(Key.Enter),
            (_, w) => w.NewKeyDownEvent(Key.X),
            (_, w) =>
            {
                Assert.Equal(expected, w.Editor.Buffer.Text);
                w.NewKeyDownEvent(Key.Z.WithCtrl);
                w.NewKeyDownEvent(Key.Z.WithCtrl);
                Assert.Equal(source, w.Editor.Buffer.Text);
                Assert.Equal(caret, w.View.CursorOffset);
            });
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Backspace_on_hard_break_row_removes_its_marker(string nl)
    {
        string source = EmptyParagraphMarkdown.Replace("\n", nl);
        Run(Opened("notes.md", source), 80, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.End)),
            (_, w) => w.NewKeyDownEvent(Key.Enter.WithShift),
            (_, w) => w.NewKeyDownEvent(Key.Backspace),
            (_, w) =>
            {
                Assert.Equal(source, w.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length, w.View.InsertionOffset);
            });
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Typing_multiple_spaces_after_enter_keeps_caret_in_the_new_paragraph(string nl)
    {
        string source = EmptyParagraphMarkdown.Replace("\n", nl);
        Run(Opened("notes.md", source), 80, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.End)),
            (_, w) => w.NewKeyDownEvent(Key.Enter),
            (_, w) =>
            {
                w.NewKeyDownEvent(new Key('a'));
                Assert.Equal(source.Insert(CommentLine.Length, nl + nl + "a"), w.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length + 2 * nl.Length + 1, w.View.InsertionOffset);
                Assert.Equal(2, w.View.CursorScreenPosition.Y);
                Assert.Equal(3, w.View.CursorColumn);
            },
            (_, w) =>
            {
                w.NewKeyDownEvent(new Key('s'));
                Assert.Equal(source.Insert(CommentLine.Length, nl + nl + "as"), w.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length + 2 * nl.Length + 2, w.View.InsertionOffset);
                Assert.Equal(2, w.View.CursorScreenPosition.Y);
                Assert.Equal(4, w.View.CursorColumn);
            },
            (_, w) =>
            {
                w.NewKeyDownEvent(new Key(' '));
                Assert.Equal(source.Insert(CommentLine.Length, nl + nl + "as "), w.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length + 2 * nl.Length + 3, w.View.InsertionOffset);
                Assert.Equal(2, w.View.CursorScreenPosition.Y);
                Assert.Equal(5, w.View.CursorColumn);
            },
            (_, w) =>
            {
                w.NewKeyDownEvent(new Key(' '));
                Assert.Equal(source.Insert(CommentLine.Length, nl + nl + "as  "), w.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length + 2 * nl.Length + 4, w.View.InsertionOffset);
                Assert.Equal(2, w.View.CursorScreenPosition.Y);
                Assert.Equal(6, w.View.CursorColumn);
            },
            (_, w) =>
            {
                w.NewKeyDownEvent(new Key('d'));
                Assert.Equal(source.Insert(CommentLine.Length, nl + nl + "as  d"), w.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length + 2 * nl.Length + 5, w.View.InsertionOffset);
                Assert.Equal(2, w.View.CursorScreenPosition.Y);
                Assert.Equal(7, w.View.CursorColumn);
            },
            (_, w) =>
            {
                w.NewKeyDownEvent(new Key('f'));
                Assert.Equal(source.Insert(CommentLine.Length, nl + nl + "as  df"), w.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length + 2 * nl.Length + 6, w.View.InsertionOffset);
                Assert.Equal(2, w.View.CursorScreenPosition.Y);
                Assert.Equal(8, w.View.CursorColumn);
            });
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void EmptyParagraph_spaces_then_text_keep_the_caret_on_the_new_row(string nl)
    {
        string source = EmptyParagraphMarkdown.Replace("\n", nl);
        Run(Opened("notes.md", source), 80, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.End)),
            (_, w) => w.NewKeyDownEvent(Key.Enter),
            (_, w) =>
            {
                w.NewKeyDownEvent(new Key(' '));
                Assert.Equal(source.Insert(CommentLine.Length, nl + nl + " "), w.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length + 2 * nl.Length + 1, w.View.InsertionOffset);
                Assert.Equal(2, w.View.CursorScreenPosition.Y);
                Assert.Equal(3, w.View.CursorColumn);
            },
            (_, w) =>
            {
                w.NewKeyDownEvent(new Key(' '));
                Assert.Equal(source.Insert(CommentLine.Length, nl + nl + "  "), w.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length + 2 * nl.Length + 2, w.View.InsertionOffset);
                Assert.Equal(2, w.View.CursorScreenPosition.Y);
                Assert.Equal(4, w.View.CursorColumn);
            },
            (_, w) =>
            {
                w.NewKeyDownEvent(new Key('a'));
                Assert.Equal(source.Insert(CommentLine.Length, nl + nl + "  a"), w.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length + 2 * nl.Length + 3, w.View.InsertionOffset);
                Assert.Equal(2, w.View.CursorScreenPosition.Y);
                Assert.Equal(5, w.View.CursorColumn);
            },
            (_, w) =>
            {
                w.NewKeyDownEvent(new Key('s'));
                Assert.Equal(source.Insert(CommentLine.Length, nl + nl + "  as"), w.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length + 2 * nl.Length + 4, w.View.InsertionOffset);
                Assert.Equal(2, w.View.CursorScreenPosition.Y);
                Assert.Equal(6, w.View.CursorColumn);
            });
    }
    [Fact]
    public void Blank_row_round_trips_through_mouse_source_and_undo()
    {
        const string source = "One\n\n\n\nTwo";
        Run(Opened("notes.md", source), 50, 12,
            (_, w) => w.View.HandleMouse(new Mouse { Flags = MouseFlags.LeftButtonPressed, Position = new(20, 2) }),
            (_, w) =>
            {
                Assert.Equal(5, w.View.InsertionOffset);
                Assert.Equal(2, w.View.CursorColumn);
                w.NewKeyDownEvent(Key.E.WithAlt);
            },
            (_, w) =>
            {
                Assert.Equal(5, w.Editor.CaretOffset);
                w.NewKeyDownEvent(Key.E.WithAlt);
            },
            (_, w) =>
            {
                Assert.Equal(5, w.View.BlankCaret);
                w.NewKeyDownEvent(Key.X);
            },
            (_, w) => w.NewKeyDownEvent(Key.Z.WithCtrl),
            (_, w) =>
            {
                Assert.Equal(5, w.View.BlankCaret);
                Assert.Equal(source, w.Editor.Buffer.Text);
                w.NewKeyDownEvent(Key.Delete);
            },
            (_, w) => Assert.Equal("One\n\nTwo", w.Editor.Buffer.Text));
    }

    [Theory]
    [InlineData("One")]
    [InlineData("One\n")]
    [InlineData("One\n\nTwo")]
    public void Repeated_enter_backspace_and_redo_follow_empty_rows(string source)
    {
        Run(Opened("notes.md", source), 50, 12,
            (_, w) => w.View.PlaceCaret(3, null),
            (_, w) => w.NewKeyDownEvent(Key.Enter),
            (_, w) => w.NewKeyDownEvent(Key.Enter),
            (_, w) =>
            {
                Assert.Equal(6, w.View.BlankCaret);
                w.NewKeyDownEvent(Key.Backspace);
            },
            (_, w) =>
            {
                Assert.Equal(5, w.View.BlankCaret);
                w.NewKeyDownEvent(Key.Z.WithCtrl);
            },
            (_, w) =>
            {
                Assert.Equal(6, w.View.BlankCaret);
                w.NewKeyDownEvent(Key.Y.WithCtrl);
            },
            (_, w) =>
            {
                Assert.Equal(5, w.View.BlankCaret);
                w.NewKeyDownEvent(Key.Backspace);
                Assert.Equal(source, w.Editor.Buffer.Text);
            });
    }

    [Fact]
    public void A_document_of_blank_lines_has_a_caret_on_each_line()
    {
        Run(Opened("notes.md", "\n\n"), 50, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.CursorDown)),
            (_, w) =>
            {
                Assert.Equal(1, w.View.BlankCaret);
                w.NewKeyDownEvent(Key.X);
                Assert.Equal("\nx\n", w.Editor.Buffer.Text);
                Assert.Equal(1, w.View.CursorLine);
            });
    }

    [Fact]
    public void Filling_an_extra_line_keeps_the_following_paragraph_separate()
    {
        Run(Opened("notes.md", "One\n\n\nTwo"), 50, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.CursorDown)),
            (_, w) => w.NewKeyDownEvent(Key.X),
            (_, w) =>
            {
                Assert.Equal("One\n\nx\n\nTwo", w.Editor.Buffer.Text);
                Assert.Equal(2, w.View.CursorLine);
                w.NewKeyDownEvent(Key.Backspace);
            },
            (_, w) =>
            {
                Assert.Equal("One\n\n\n\nTwo", w.Editor.Buffer.Text);
                Assert.Equal(5, w.View.BlankCaret);
                Assert.Null(w.View.Pending);
            });
    }

    [Theory]
    [InlineData("- one\n- ¦\n- two\n", "- one\n- x\n- two\n")]
    [InlineData("- one\r\n- ¦\r\n- two\r\n", "- one\r\n- x\r\n- two\r\n")]
    [InlineData("> one\n>\n> ¦\n> two\n", "> one\n>\n> x\n>\n> two\n")]
    public void Clicking_an_empty_line_and_redrawing_keep_its_stop(string marked, string expected)
    {
        string source = marked.Replace("¦", "");
        Run(Opened("a.md", source), 60, 14, (_, window) => window.View.PlaceCaret(0, null), (_, window) =>
        {
            window.View.PlaceCaret(marked.IndexOf('¦'), null);
            var cursor = window.View.CursorScreenPosition;
            var spot = new System.Drawing.Point(window.View.CursorColumn, window.View.CursorLine - window.View.TopLine);
            window.View.PlaceCaret(0, null);
            window.View.HandleMouse(new Mouse { Flags = MouseFlags.LeftButtonPressed, Position = spot });
            window.View.HandleMouse(new Mouse { Flags = MouseFlags.LeftButtonReleased, Position = spot });
            window.View.SetNeedsLayout();
            Assert.Equal(cursor, window.View.CursorScreenPosition);
            window.NewKeyDownEvent(Key.X);
            Assert.Equal(expected, window.Editor.Buffer.Text);
        });
    }

    public static TheoryData<string, string, string> EmptiedItems => new()
    {
        { "a.md", "- a\n- b\n- x¦\n\nAfter.\n", "- a\n- b\n- ¦\n\nAfter.\n" },
        { "a.md", "- a\r\n- x¦\r\n\r\nAfter.\r\n", "- a\r\n- ¦\r\n\r\nAfter.\r\n" },
        { "a.md", "- a\n- x¦\n- b\n", "- a\n- ¦\n- b\n" },
        { "a.md", "- x¦\n- b\n", "- ¦\n- b\n" },
        { "a.md", "- x¦\n", "- ¦\n" },
        { "a.md", "- a\n- *x¦*\n\nAfter.\n", "- a\n- ¦\n\nAfter.\n" },
        { "a.md", "1. a\n2. x¦\n\nAfter.\n", "1. a\n2. ¦\n\nAfter.\n" },
        { "a.md", "- [ ] x¦\n\nAfter.\n", "- [ ] ¦\n\nAfter.\n" },
        { "a.md", "> - x¦\n\nAfter.\n", "> - ¦\n\nAfter.\n" },
        { "a.md", "- a\n  - b\n  - x¦\n\nAfter.\n", "- a\n  - b\n  - ¦\n\nAfter.\n" },
        { "a.md", "- a\n- x¦\n\n## H\n", "- a\n- ¦\n\n## H\n" },
        { "a.md", "- a\n- x¦\n\n- b\n", "- a\n- ¦\n\n- b\n" },
        { "a.md", "- a\n- x¦\n```\nc\n```\n", "- a\n- ¦\n```\nc\n```\n" },
    };

    [Theory]
    [MemberData(nameof(EmptiedItems))]
    public void Deleting_the_last_character_of_an_item_leaves_the_empty_item(string name, string marked, string emptied)
    {
        string source = marked.Replace("¦", ""), empty = emptied.Replace("¦", "");
        Run(Opened(name, source), 60, 14, (_, window) => window.View.PlaceCaret(marked.IndexOf('¦'), null), (_, window) =>
        {
            window.NewKeyDownEvent(Key.Backspace);
            Assert.Equal(empty, window.Editor.Buffer.Text);
            var cursor = window.View.CursorScreenPosition;
            bool first = window.View.CursorLine == 0;
            window.NewKeyDownEvent(first ? Key.CursorRight : Key.CursorLeft);
            window.NewKeyDownEvent(first ? Key.CursorLeft : Key.CursorRight);
            Assert.Equal(cursor, window.View.CursorScreenPosition);
            window.NewKeyDownEvent(Key.Y);
            Assert.Equal(emptied.Replace("¦", "y"), window.Editor.Buffer.Text);
            window.NewKeyDownEvent(Key.Z.WithCtrl);
            Assert.Equal(empty, window.Editor.Buffer.Text);
            window.NewKeyDownEvent(Key.Z.WithCtrl);
            Assert.Equal(source, window.Editor.Buffer.Text);
        });
    }
}
