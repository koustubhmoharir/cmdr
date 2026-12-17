using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

/// <summary>
/// The copies and cuts of a text field that are also sent to the terminal as OSC 52: the copy and the cut through their commands and the keys, the
/// selection they send, and what is not sent (no selection, a cut in a read-only field, and text over the limit).
/// </summary>
[Collection("Terminal GUI")]
public sealed class TextFieldCopyTests
{
    [Fact]
    public void Copy_sends_the_selection_through_the_writer_and_still_copies_it_to_the_application_clipboard()
    {
        using var f = new Fixture();
        var written = new List<string>();

        f.Run(
            () =>
            {
                TextFieldCopy.SendToTerminal(f.Field, written.Add);
                f.Field.SetFocus();
                f.Field.Text = "hello world";
                f.Field.InsertionPoint = 0;
                SelectForward(f, 5);
            },
            () =>
            {
                f.Field.InvokeCommand(Command.Copy);
                Assert.Equal(new[] { Osc52.Build("hello") }, written);
                Assert.Equal("hello", f.Clipboard.GetClipboardData());
            });
    }

    [Fact]
    public void Ctrl_C_in_the_field_sends_the_selection_as_a_copy_does()
    {
        using var f = new Fixture();
        var written = new List<string>();

        f.Run(
            () =>
            {
                TextFieldCopy.SendToTerminal(f.Field, written.Add);
                f.Field.SetFocus();
                f.Field.Text = "hello world";
                f.Field.InsertionPoint = 6;
                SelectForward(f, 5);
            },
            () =>
            {
                f.Press(Key.C.WithCtrl);
                Assert.Equal(new[] { Osc52.Build("world") }, written);
                Assert.Equal("hello world", f.Field.Text);
            });
    }

    [Fact]
    public void Cut_sends_the_selection_through_the_writer_and_removes_it()
    {
        using var f = new Fixture();
        var written = new List<string>();

        f.Run(
            () =>
            {
                TextFieldCopy.SendToTerminal(f.Field, written.Add);
                f.Field.SetFocus();
                f.Field.Text = "hello world";
                f.Field.InsertionPoint = 0;
                SelectForward(f, 6);
            },
            () =>
            {
                f.Field.InvokeCommand(Command.Cut);
                Assert.Equal("world", f.Field.Text);
                Assert.Equal(new[] { Osc52.Build("hello ") }, written);
            });
    }

    [Fact]
    public void Copy_with_no_selection_sends_nothing()
    {
        using var f = new Fixture();
        var written = new List<string>();

        f.Run(
            () =>
            {
                TextFieldCopy.SendToTerminal(f.Field, written.Add);
                f.Field.SetFocus();
                f.Field.Text = "hello world";
                f.Field.InsertionPoint = 3;
            },
            () =>
            {
                f.Field.InvokeCommand(Command.Copy);
                f.Field.InvokeCommand(Command.Cut);
                Assert.Empty(written);
                Assert.Equal("hello world", f.Field.Text);
            });
    }

    [Fact]
    public void Cut_in_a_read_only_field_sends_nothing_and_removes_nothing()
    {
        using var f = new Fixture();
        var written = new List<string>();

        f.Run(
            () =>
            {
                TextFieldCopy.SendToTerminal(f.Field, written.Add);
                f.Field.ReadOnly = true;
                f.Field.SetFocus();
                f.Field.Text = "hello world";
                f.Field.InsertionPoint = 0;
                SelectForward(f, 5);
            },
            () =>
            {
                f.Field.InvokeCommand(Command.Cut);
                Assert.Equal("hello world", f.Field.Text);
                Assert.Empty(written);
            });
    }

    [Fact]
    public void Text_over_the_limit_is_not_sent()
    {
        using var f = new Fixture();
        var written = new List<string>();
        string large = new('a', Osc52.MaxBytes + 1);

        f.Run(
            () =>
            {
                TextFieldCopy.SendToTerminal(f.Field, written.Add);
                f.Field.SetFocus();
                f.Field.Text = large;
                f.Field.InsertionPoint = 0;
                f.Field.SelectAll();
            },
            () =>
            {
                f.Field.InvokeCommand(Command.Copy);
                Assert.Empty(written);
            });
    }

    // Extends the selection by the characters, one shift and right arrow at a time, as the user does.
    private static void SelectForward(Fixture f, int characters)
    {
        for (int i = 0; i < characters; i++)
        {
            f.Press(Key.CursorRight.WithShift);
        }
    }

    private sealed class Fixture : IDisposable
    {
        private const int Width = 60;
        private const int Height = 4;

        private readonly IApplication _app;
        private readonly Window _window;

        public Fixture()
        {
            Clipboard = new FakeClipboard();
            _app = Application.Create();
            _app.Init("ansi");
            _app.Driver!.SetScreenSize(Width, Height);
            _app.Driver.Clipboard = Clipboard;

            Field = new TextField { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
            _window = new Window { X = 0, Y = 0, Width = Width, Height = Height, BorderStyle = LineStyle.None };
            _window.Add(Field);
        }

        /// <summary>The clipboard the application holds, which Terminal.Gui's own copy writes to.</summary>
        public FakeClipboard Clipboard { get; }

        /// <summary>The text field under test.</summary>
        public TextField Field { get; }

        /// <summary>Sends a key to the application's keyboard, which routes it to the focused view.</summary>
        public void Press(Key key) => _app.Keyboard.RaiseKeyDownEvent(key);

        /// <summary>Runs the window with the steps, as the text area's tests do.</summary>
        public void Run(params Action[] steps) => TerminalHarness.RunWindow(_app, _window, Width, Height, steps);

        public void Dispose() => _app.Dispose();
    }

    /// <summary>An in-memory clipboard, so the tests read what the application's copy put on it.</summary>
    private sealed class FakeClipboard : ClipboardBase
    {
        private string _text = string.Empty;

        public override bool IsSupported => true;

        protected override string GetClipboardDataImpl() => _text;

        protected override void SetClipboardDataImpl(string text) => _text = text;
    }
}
