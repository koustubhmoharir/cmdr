using Mdedit.Core.Editing;
using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Mdedit.Tests;

/// <summary>
/// Inline code (Ctrl+') in view mode and edit mode: the selection, the dialog that changes a code or inserts one, the refusals, the single
/// undo step and read mode. The keys are raised on the application, so that the view and the editor see them first.
/// </summary>
public sealed partial class MainWindowTests
{
    private const string Coded = "Run `ls` here.\n";

    private static void InlineCodeKeyPress(IApplication app) => app.Keyboard.RaiseKeyDownEvent(MainWindow.InlineCodeKey);

    // Presses Ctrl+' and answers the dialog: the field's text is kept in `shown`, `typed` replaces it (null keeps it), and Enter or Esc closes.
    internal static void AnswerInlineCode(IApplication app, string? typed, List<string> shown, bool cancel = false)
    {
        using var watch = new DialogWatch(app, "the inline code dialog", view => view is TextInputDialog, view =>
        {
            TextField field = view.SubViews.OfType<TextField>().Single();
            shown.Add($"{view.Title}:{field.Text}");
            if (typed is not null)
            {
                field.Text = typed;
            }

            app.Keyboard.RaiseKeyDownEvent(cancel ? Key.Esc : Key.Enter);
        }, null);
        InlineCodeKeyPress(app);
        watch.Finish();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ctrl_quote_makes_the_selection_inline_code_without_a_dialog(bool source)
    {
        const string text = "Type a`b here.\n";
        Session session = Run(
            Opened("notes.md", text),
            40,
            12,
            (_, window) =>
            {
                if (source)
                {
                    window.NewKeyDownEvent(MainWindow.ModeKey);
                    window.Editor.PlaceCaret(Index(text, " here"), Index(text, "a`b"));
                }
                else
                {
                    window.View.PlaceCaret(Index(text, " here"), Index(text, "a`b"));
                }
            },
            (app, window) =>
            {
                InlineCodeKeyPress(app);
                Assert.Equal("Type ``a`b`` here.\n", window.Editor.Buffer.Text);
                Assert.Equal("Type ``a`b``".Length, source ? window.Editor.CaretOffset : window.View.CursorOffset);
                app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
                Assert.Equal(text, window.Editor.Buffer.Text);
            });

        Assert.False(session.Window.Dirty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ctrl_quote_in_a_code_edits_its_text_and_replaces_the_whole_span(bool source)
    {
        var shown = new List<string>();
        Run(
            Opened("notes.md", Coded),
            40,
            12,
            (_, window) =>
            {
                if (source)
                {
                    window.NewKeyDownEvent(MainWindow.ModeKey);
                    window.Editor.PlaceCaret(Index(Coded, "s`"), null);
                }
                else
                {
                    window.View.PlaceCaret(Index(Coded, "s`"), null);
                }
            },
            (app, window) =>
            {
                AnswerInlineCode(app, "echo `x`", shown);
                Assert.Equal("Run `` echo `x` `` here.\n", window.Editor.Buffer.Text);
                Assert.Equal("Run `` echo `x` ``".Length, source ? window.Editor.CaretOffset : window.View.CursorOffset);
                app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
                Assert.Equal(Coded, window.Editor.Buffer.Text);
            });

        Assert.Equal(["Inline code:ls"], shown);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ctrl_quote_elsewhere_inserts_what_is_typed_and_cancel_or_nothing_changes_nothing(bool source)
    {
        var shown = new List<string>();
        Run(
            Opened("notes.md", Coded),
            40,
            12,
            (_, window) =>
            {
                if (source)
                {
                    window.NewKeyDownEvent(MainWindow.ModeKey);
                    window.Editor.PlaceCaret(Index(Coded, "here"), null);
                }
                else
                {
                    window.View.PlaceCaret(Index(Coded, "here"), null);
                }
            },
            (app, window) =>
            {
                AnswerInlineCode(app, "x", shown, cancel: true);
                AnswerInlineCode(app, null, shown);
                Assert.Equal(Coded, window.Editor.Buffer.Text);
                Assert.False(window.Dirty);
                AnswerInlineCode(app, "cd", shown);
                Assert.Equal("Run `ls` `cd`here.\n", window.Editor.Buffer.Text);
                Assert.Equal("Run `ls` `cd`".Length, source ? window.Editor.CaretOffset : window.View.CursorOffset);
            });

        Assert.Equal(["Inline code:", "Inline code:", "Inline code:"], shown);
    }

    [Fact]
    public void Emptying_the_field_of_a_code_changes_nothing()
    {
        var shown = new List<string>();
        Run(
            Opened("notes.md", Coded),
            40,
            12,
            (_, window) => window.View.PlaceCaret(Index(Coded, "ls"), null),
            (app, window) =>
            {
                AnswerInlineCode(app, string.Empty, shown);
                Assert.Equal(Coded, window.Editor.Buffer.Text);
            });
    }

    [Fact]
    public void The_new_block_of_Enter_and_a_held_space_are_written_with_the_code()
    {
        var shown = new List<string>();
        Run(
            Opened("notes.md", "ab"),
            40,
            12,
            (_, window) => window.View.PlaceCaret(2, null),
            (app, window) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                AnswerInlineCode(app, "c", shown);
                Assert.Equal("ab\n\n`c`", window.Editor.Buffer.Text);
            });
        Run(
            Opened("notes.md", "ab"),
            40,
            12,
            (_, window) => window.View.PlaceCaret(2, null),
            (app, window) =>
            {
                Type(app, " ");
                AnswerInlineCode(app, "d", shown);
                Assert.Equal("ab `d`", window.Editor.Buffer.Text);
            });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_refusal_says_why_and_changes_nothing(bool source)
    {
        const string fenced = "```\nabc\n```\n";
        var shown = new List<string>();
        Session session = Run(
            Opened("notes.md", fenced),
            80,
            12,
            (_, window) =>
            {
                if (source)
                {
                    window.NewKeyDownEvent(MainWindow.ModeKey);
                    window.Editor.PlaceCaret(Index(fenced, "bc"), null);
                }
                else
                {
                    window.View.PlaceCaret(Index(fenced, "bc"), null);
                }
            },
            (app, window) => AnswerInlineCode(app, "x", shown),
            (_, _) => { });

        Assert.Equal(fenced, session.Window.Editor.Buffer.Text);
        Assert.Contains(InlineCode.InBlock, session.Screens[^1].Text(10), StringComparison.Ordinal);
    }

    [Fact]
    public void In_read_mode_Ctrl_quote_is_refused_as_an_editing_key_is()
    {
        Session session = Run(
            Opened("notes.md", Coded),
            80,
            12,
            (_, window) =>
            {
                window.NewKeyDownEvent(MainWindow.ReadKey);
                window.View.PlaceCaret(Index(Coded, "ls"), null);
            },
            (app, _) => InlineCodeKeyPress(app),
            (_, _) => { });

        Assert.Equal(Coded, session.Window.Editor.Buffer.Text);
        Assert.Contains(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(10), StringComparison.Ordinal);
    }

    [Fact]
    public void In_the_search_field_Ctrl_quote_does_nothing()
    {
        Run(
            Opened("notes.md", Coded),
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.F.WithCtrl),
            (app, window) =>
            {
                Type(app, "he");
                InlineCodeKeyPress(app);
                Assert.IsNotType<TextInputDialog>(app.TopRunnableView);
                Assert.Equal(Coded, window.Editor.Buffer.Text);
                Assert.Equal("he", window.Search.Bar.Query.Text);
                Assert.True(window.Search.Bar.HasFieldFocus);
            });
    }

    [Fact]
    public void The_palette_lists_inline_code_where_it_works()
    {
        Assert.Contains(MdeditHints.ViewCommands(onLink: false, inTable: false), c => c is { Name: "Inline code…", KeyText: "^'" });
        Assert.Contains(MdeditHints.EditCommands(), c => c is { Name: "Inline code…", KeyText: "^'" });
        Assert.DoesNotContain(MdeditHints.ReadCommands(onLink: false, inTable: false), c => c.Name == "Inline code…");
        Assert.DoesNotContain("^'", MdeditHints.View.Text + MdeditHints.Edit.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void InlineCode_with_a_tab_is_not_opened_in_the_field_which_would_drop_it()
    {
        const string text = "x `a\tb` y\n";
        bool asked = true;
        Session session = Run(
            Opened("notes.md", text),
            100,
            12,
            (_, window) => window.NewKeyDownEvent(MainWindow.ModeKey),
            (_, window) => window.Editor.PlaceCaret(Index(text, "b"), null),
            (app, _) =>
            {
                InlineCodeKeyPress(app);
                asked = app.TopRunnableView is TextInputDialog;
            });

        Assert.False(asked);
        Assert.Contains(Enumerable.Range(0, 12), row => session.Screens[^1].Text(row).Contains(MainWindow.TabInCode, StringComparison.Ordinal));
        Assert.Equal(text, session.Window.Editor.Buffer.Text);
        Assert.False(session.Window.Dirty);
    }
}
