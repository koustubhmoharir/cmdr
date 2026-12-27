using System.Text;
using FormattedEditing;
using Mdedit.Core.Render;
using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

/// <summary>What holds after every key of seeded sequences in a note.</summary>
public class InvariantTests
{
    [Fact]
    public void Seeded_sequences_keep_the_invariants()
    {
        string report = Invariants.Explore(5000, 1500, markdown: false, sequence => new Note(sequence));
        Assert.True(report.Length == 0, report);
    }

    private sealed class Note : ISubject
    {
        private readonly PadEditor _editor;

        public Note(Sequence sequence)
        {
            // A note holds line feeds only.
            string text = sequence.Text.Replace("\r\n", "\n");
            int caret = sequence.Text[..sequence.Caret].Replace("\r\n", "\n").Length;
            _editor = Open(Text(text, w: 60)).Into();

            // The caret goes where keys can take it.
            _editor.ToStart();
            while (Caret < caret && _editor.Move(PadDirection.Right) && _editor.Cursor is TextCursor)
            {
            }
        }

        private void Place(int offset) => _editor.MoveTo(Cursor with { Offset = offset, Anchor = offset }, default);

        private TextCursor Cursor => (TextCursor)_editor.Cursor;

        public string Source => ((TextBlock)_editor.Pad.Blocks[0]).Content;
        public int Caret => Cursor.Offset;
        public int? Anchor => Cursor.Anchor == Cursor.Offset ? null : Cursor.Anchor;

        public RenderDocument Screen => Invariants.Parse(
            PadReader.Read(_editor.Pad.Text).Pad is { Blocks: [TextBlock read, ..] } ? read.Content : "", markdown: false);

        public bool Press(string key)
        {
            _ = key switch
            {
                "Left" => _editor.Move(PadDirection.Left),
                "Right" => _editor.Move(PadDirection.Right),
                "Up" => _editor.Move(PadDirection.Up),
                "Down" => _editor.Move(PadDirection.Down),
                "Shift+Left" => _editor.Move(PadDirection.Left, extend: true),
                "Shift+Right" => _editor.Move(PadDirection.Right, extend: true),
                "Home" => _editor.Home(),
                "End" => _editor.End(),
                "Tab" => _editor.Tab(),
                "Shift+Tab" => _editor.Tab(back: true),
                "Enter" => _editor.Enter(),
                "Shift+Enter" => _editor.NewLine(),
                "Backspace" => _editor.Backspace(),
                "Delete" => _editor.Delete(),
                "Ctrl+Backspace" => _editor.DeleteWordLeft(),
                "Ctrl+Delete" => _editor.DeleteWordRight(),
                "Ctrl+B" => _editor.ToggleBold() is null,
                "Ctrl+I" => _editor.ToggleItalic() is null,
                "Space" => _editor.Type(" "),
                "Paste" => _editor.Paste(Invariants.Pasted),
                "PasteLines" => _editor.Paste(Invariants.PastedLines),
                _ => _editor.Type(key),
            };
            return _editor.Cursor is TextCursor { Source: false };
        }

        public bool Undo() => _editor.CanUndo && _editor.Undo();

        public bool Redo() => _editor.Redo();

        public string? CheckCaret(bool replace)
        {
            PadPoint at = _editor.Layout.CursorCell;
            if (replace)
            {
                if (Anchor is not null) return null;
                int offset = Caret;
                Place(0);
                Place(offset);
                return _editor.Layout.CursorCell == at ? null : "e: placing the caret at its offset moves it";
            }
            if (Anchor is not null) return null;

            // The row shows the words of the source line that the caret is in.
            var block = Screen.Blocks.FirstOrDefault(b => b.Start <= Caret && Caret <= b.End);
            if (block is null || block.Kind is BlockKind.Table) return null;
            string source = Source;
            int start = Caret == 0 ? 0 : source.LastIndexOf('\n', Caret - 1) + 1;
            int end = source.IndexOf('\n', Caret);
            end = end < 0 ? source.Length : end;
            string line = string.Concat(block.Runs.SelectMany(run => run.Cells)
                .Where(c => c.IsMapped && block.Start + c.Offset >= start && block.Start + c.Offset < end).Select(c => c.Text));
            PadRect rect = _editor.Layout.Blocks[0].Rect;
            string[] rows = Picture(_editor).Split('\n');
            string row = at.Y - rect.Y is var y && y >= 0 && y < rows.Length ? rows[y] : "";
            // Terminals differ in how they draw the other characters.
            return line.Normalize(NormalizationForm.FormD).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => char.IsAsciiLetterOrDigit(word[0]))
                .All(word => row.Normalize(NormalizationForm.FormD).Contains(word[0], StringComparison.Ordinal))
                ? null : "e: the caret is not on the row of its source line";
        }

        public void Dispose()
        {
        }
    }
}
