using Terminal.Gui.Input;

namespace Mdedit.Tests;

public sealed partial class MainWindowTests
{
    private const string CommentLine = "**Comment:**";
    private const string EmptyParagraphMarkdown = CommentLine + "\n\n### 5. A suggested empty text gives different blanks\n\n**Workbook:**\n";

    [Theory]
    [InlineData("\n", 2)]
    [InlineData("\n", 3)]
    [InlineData("\n", 4)]
    [InlineData("\n", 6)]
    [InlineData("\r\n", 2)]
    [InlineData("\r\n", 3)]
    [InlineData("\r\n", 4)]
    [InlineData("\r\n", 6)]
    public void Typing_after_bold_before_blank_gap_keeps_caret_on_same_row(string nl, int gap)
    {
        string source = CommentLine + string.Concat(Enumerable.Repeat(nl, gap))
            + "### 5. A suggested empty text gives different blanks";
        int x = 0, y = 0;
        Run(Opened("notes.md", source), 80, 12,
            (app, _) => app.Keyboard.RaiseKeyDownEvent(new Key(Key.End)),
            (_, w) =>
            {
                Assert.Equal(CommentLine.Length, w.View.InsertionOffset);
                x = w.View.CursorScreenPosition.X;
                y = w.View.CursorScreenPosition.Y;
                w.NewKeyDownEvent(new Key(' '));
            },
            (_, w) =>
            {
                Assert.Equal(source.Insert(CommentLine.Length, " "), w.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length + 1, w.View.InsertionOffset);
                Assert.Equal(x + 1, w.View.CursorScreenPosition.X);
                Assert.Equal(y, w.View.CursorScreenPosition.Y);
                w.NewKeyDownEvent(new Key('a'));
            },
            (_, w) =>
            {
                Assert.Equal(source.Insert(CommentLine.Length, " a"), w.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length + 2, w.View.InsertionOffset);
                Assert.Equal(x + 2, w.View.CursorScreenPosition.X);
                Assert.Equal(y, w.View.CursorScreenPosition.Y);
                w.NewKeyDownEvent(new Key('s'));
            },
            (_, w) =>
            {
                Assert.Equal(source.Insert(CommentLine.Length, " as"), w.Editor.Buffer.Text);
                Assert.Equal(CommentLine.Length + 3, w.View.InsertionOffset);
                Assert.Equal(x + 3, w.View.CursorScreenPosition.X);
                Assert.Equal(y, w.View.CursorScreenPosition.Y);
            });
    }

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
}
