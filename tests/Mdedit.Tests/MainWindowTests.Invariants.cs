using System.Reflection;
using System.Text;
using FormattedEditing;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Mdedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>What holds after every key of seeded sequences in the Markdown and AsciiDoc editors.</summary>
public sealed partial class InvariantTests
{
    [Fact]
    public void Seeded_Markdown_sequences_keep_the_invariants() => Check(markdown: true);

    [Fact]
    public void Seeded_AsciiDoc_sequences_keep_the_invariants() => Check(markdown: false);

    private static void Check(bool markdown)
    {
        using var terminal = new Terminal();
        string report = Invariants.Explore(1000, 60, markdown, sequence => terminal.Open(sequence, markdown));
        Assert.True(report.Length == 0, report);
    }

    private sealed class Terminal : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), $"mdedit-invariants-{Guid.NewGuid():N}");
        private readonly IApplication _app = Application.Create();

        public Terminal()
        {
            Directory.CreateDirectory(_dir);
            _app.Init("ansi");
            _app.Driver!.SetScreenSize(90, 30);
            _app.Driver.Clipboard = new FakeClipboard();
        }

        public ISubject Open(Sequence sequence, bool markdown) => new Window(_app, Path.Combine(_dir, markdown ? "d.md" : "d.adoc"), sequence, markdown);

        public void Dispose()
        {
            _app.Dispose();
            Directory.Delete(_dir, true);
        }
    }

    private sealed class Window : ISubject
    {
        private readonly IApplication _app;
        private readonly MainWindow _window;
        private readonly SessionToken _session;
        private readonly bool _markdown;

        public Window(IApplication app, string path, Sequence sequence, bool markdown)
        {
            (_app, _markdown) = (app, markdown);
            File.WriteAllText(path, sequence.Text, new UTF8Encoding(false));
            var host = new FakeEditorHost(app);
            _window = new MainWindow(MdeditHost.Load(path), host, (_, _) => () => { }, display: new DisplayOptions { LineNumbers = false },
                language: markdown ? DocumentLanguage.Markdown : DocumentLanguage.Asciidoc)
            { X = 0, Y = 0, Width = 90, Height = 30 };
            host.Window = _window;
            _window.ShowEditableView();
            _window.ActivateSession();
            _session = app.Begin(_window)!;
            app.LayoutAndDraw();
            _window.View.PlaceCaret(sequence.Caret, null);
            app.LayoutAndDraw();
        }

        private object? Field(string name)
        {
            const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var type = typeof(MainWindow);
            return type.GetProperty(name, Any) is { } property ? property.GetValue(_window) : type.GetField(name, Any)!.GetValue(_window);
        }

        public string Source => _window.Editor.Buffer.Text;
        public int Caret => (int?)Field("EmptyOffset") ?? _window.View.InsertionOffset;
        public int? Anchor => _window.View.SelectionAnchor;
        // The layout draws the projection that keeps the spaces the parser leaves out.
        public RenderDocument Screen => EditableWhitespace.Project(_window.View.Document, markdown: _markdown);

        private void Raise(Key key)
        {
            _app.Keyboard.RaiseKeyDownEvent(key);
            _app.LayoutAndDraw();
        }

        public bool Press(string name)
        {
            Key key = name switch
            {
                "Left" => Key.CursorLeft, "Right" => Key.CursorRight, "Up" => Key.CursorUp, "Down" => Key.CursorDown,
                "Shift+Left" => Key.CursorLeft.WithShift, "Shift+Right" => Key.CursorRight.WithShift,
                "Tab" => Key.Tab, "Shift+Tab" => Key.Tab.WithShift, "Home" => Key.Home, "End" => Key.End,
                "Enter" => Key.Enter, "Shift+Enter" => Key.Enter.WithShift, "Backspace" => Key.Backspace, "Delete" => Key.Delete,
                "Ctrl+Backspace" => Key.Backspace.WithCtrl, "Ctrl+Delete" => Key.Delete.WithCtrl, "Space" => Key.Space,
                "Ctrl+B" => Key.B.WithCtrl, "Ctrl+I" => Key.I.WithCtrl, "Paste" or "PasteLines" => Key.V.WithCtrl,
                _ => new Key(name[0]),
            };
            if (name.StartsWith("Paste", StringComparison.Ordinal))
                _app.Driver!.Clipboard!.SetClipboardData(name == "Paste" ? Invariants.Pasted : Invariants.PastedLines);
            Raise(key);
            return Field("_fragmentEditor") is null && Field("_cellField") is null && !_window.InEditMode;
        }

        private bool History(Key key)
        {
            var before = (Source, Caret, Anchor);
            Raise(key);
            return before != (Source, Caret, Anchor);
        }

        public bool Undo()
        {
            if (Field("_fragmentEditor") is not null || Field("_cellField") is not null) Raise(Key.Esc);
            return History(Key.Z.WithCtrl);
        }

        public bool Redo() => History(Key.Y.WithCtrl);

        public string? CheckCaret(bool replace)
        {
            var view = _window.View;
            var at = view.CursorScreenPosition;
            if (replace)
            {
                if (view.SelectionAnchor is not null || view.Pending is not null || Field("EmptyOffset") is not null) return null;
                int offset = view.InsertionOffset;
                view.PlaceCaret(offset, null);
                view.SetInsertionOffset(offset);
            }
            view.SetNeedsDraw();
            _app.LayoutAndDraw();
            if (view.CursorScreenPosition != at) return replace ? "e: placing the caret at its offset moves it" : "e: redrawing moves the caret";
            // A pending block, as an emptied heading, holds no source yet: the caret is on its own row.
            if (replace || view.SelectionAnchor is not null || view.Pending is not null) return null;

            // The row shows the words of the source line that the caret is in.
            int caret = Caret;
            var block = view.Document.Blocks.FirstOrDefault(b => b.Start <= caret && caret <= b.End);
            if (block is null || block.Kind is BlockKind.Table) return null;
            string source = Source;
            int start = caret == 0 ? 0 : source.LastIndexOf('\n', caret - 1) + 1;
            int end = source.IndexOf('\n', caret);
            end = end < 0 ? source.Length : end;
            string line = string.Concat(block.Runs.SelectMany(run => run.Cells)
                .Where(c => c.IsMapped && block.Start + c.Offset >= start && block.Start + c.Offset < end).Select(c => c.Text));
            var contents = _app.Driver!.Contents!;
            string row = string.Concat(Enumerable.Range(0, _app.Driver.Cols).Select(x => contents[at.Y, x].Grapheme));
            // Terminals differ in how they draw the other characters.
            return line.Normalize(NormalizationForm.FormD).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => char.IsAsciiLetterOrDigit(word[0]))
                .All(word => row.Normalize(NormalizationForm.FormD).Contains(word[0], StringComparison.Ordinal))
                ? null : "e: the caret is not on the row of its source line";
        }

        public void Dispose()
        {
            _app.End(_session);
            _window.Dispose();
        }
    }
}
