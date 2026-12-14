using System.Text;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

public sealed class TextEditorFactory : IEditorFactory
{
    internal const int MaxBytes = 16 * 1024 * 1024;
    public string Id => "text";
    public string Name => "Text";
    public bool Matches(string path) => false;
    public IEditorSession? Open(IEditorHost host, string path, bool create)
    {
        try
        {
            TextFile file;
            if (create && !File.Exists(path))
            {
                if (Confirm.Choose(host.App, "New file", $"Create {path}?", "Create", "Cancel") != 0) return null;
                file = TextFile.CreateNew(path, SourceText.Create("", Encoding.UTF8, false), Decode, MaxBytes);
            }
            else file = TextFile.Open(path, Decode, MaxBytes);
            return new TextEditorSession(host, file);
        }
        catch (TextFileException ex) { throw new IOException(ex.Message, ex); }
    }
    private static SourceText Decode(byte[] bytes, string path)
    {
        SourceText text = SourceText.Decode(bytes, path);
        if (text.Text.Contains('\0')) throw new TextFileException("The file contains NUL characters and cannot be opened as text.") { Path = path };
        return text;
    }
}

internal sealed class TextEditorSession : IEditorSession
{
    private readonly IEditorHost _host;
    private readonly TextFile _file;
    private readonly TextEditorView _view;
    private string _baseline;
    private SourceText _format;
    private long _revision;
    private bool _loading;
    private bool _dirty;
    internal TextEditorSession(IEditorHost host, TextFile file)
    {
        _host = host; _file = file; _format = file.Text; _baseline = file.Text.Text;
        _view = new TextEditorView(host, file.Path, file.Text);
        _view.Area.Document!.TextChanged += (_, _) => { if (!_loading) { _revision++; _dirty = _view.Area.Text != _baseline; Changed?.Invoke(); } };
    }
    public View View => _view;
    public string Path => _file.Path;
    public bool IsDirty => !_file.Exists || _dirty;
    public bool IsBusy => false;
    public long Revision => _revision;
    public string? LossWarning => null;
    public event Action? Changed;
    public bool PrepareToLeave() => true;
    public void Activate() { CheckDisk(); _view.Area.SetFocus(); }
    public void Deactivate() { }
    private bool CheckDisk()
    {
        try
        {
            if (!_file.ChangedOnDisk()) return true;
            int? choice = Confirm.Choose(_host.App, "Changed on disk", $"{Path} changed on disk.", "Cancel", "Reload", "Keep mine");
            if (choice == 1)
            {
                _file.Reload(); _format = _file.Text; _baseline = _format.Text;
                _loading = true;
                try { _view.Reload(_format); } finally { _loading = false; }
                _dirty = false; _revision++; Changed?.Invoke();
                return false;
            }
            if (choice != 2) return false;
            if (File.Exists(Path))
            {
                _file.AcceptDiskState();
                _baseline = _file.Text.Text;
                _dirty = _view.Area.Text != _baseline;
            }
            else
            {
                _file.MarkMissing();
            }
            Changed?.Invoke();
            return true;
        }
        catch (TextFileException ex) { Confirm.Choose(_host.App, "File error", ex.Message, "OK"); return false; }
    }
    public void Save(Action<bool> completed)
    {
        bool success = false;
        try
        {
            if (!CheckDisk()) return;
            SourceText text = _format.WithText(_view.Area.Text);
            if (text.Text.Contains('\0')) throw new TextFileException("Text contains a NUL character.");
            if (text.Encoding.GetByteCount(text.Text) + (text.HasBom ? (text.Encoding.CodePage == 65001 ? 3 : 2) : 0) > TextEditorFactory.MaxBytes)
                throw new TextFileException("The text exceeds the 16 MiB limit.");
            _file.Save(text); _format = text; _baseline = text.Text; _dirty = false; success = true; Changed?.Invoke();
        }
        catch (TextFileException ex) { Confirm.Choose(_host.App, "Save error", ex.Message, "OK"); }
        finally { completed(success); }
    }
    public void Dispose() => _view.Dispose();
}

/// <summary>
/// The view of a text file: the text area, the search bar above the message line, the message line with the file's encoding, line break, caret
/// place and line count, and the key hints on the last row (see <see cref="TextEditorHints"/>). The keys are the editor's: the search, Replace,
/// Go to line, undo and redo, and the command palette. The workspace takes Ctrl+S, Ctrl+Q and Shift+F1 when the editor does not.
/// </summary>
internal sealed class TextEditorView : View
{
    /// <summary>Ctrl+F: opens the search bar with its field focused.</summary>
    internal static readonly Key FindKey = Key.F.WithCtrl;

    /// <summary>F3: finds the next match of the search.</summary>
    internal static readonly Key FindNextKey = Key.F3;

    /// <summary>Shift+F3: finds the previous match of the search.</summary>
    internal static readonly Key FindPreviousKey = Key.F3.WithShift;

    /// <summary>Ctrl+R: replaces the matches of the search.</summary>
    internal static readonly Key ReplaceKey = Key.R.WithCtrl;

    /// <summary>
    /// Ctrl+H: the alias of <see cref="ReplaceKey"/>. It has no hint, because many terminals send Ctrl+H as Backspace.
    /// </summary>
    internal static readonly Key ReplaceAliasKey = Key.H.WithCtrl;

    /// <summary>Ctrl+G: goes to a line.</summary>
    internal static readonly Key GoToLineKey = Key.G.WithCtrl;

    /// <summary>Ctrl+Z: undoes the last edit.</summary>
    internal static readonly Key UndoKey = Key.Z.WithCtrl;

    /// <summary>Ctrl+Y: redoes the last undone edit.</summary>
    internal static readonly Key RedoKey = Key.Y.WithCtrl;

    /// <summary>Ctrl+S: saves the file. The workspace takes it.</summary>
    internal static readonly Key SaveKey = Key.S.WithCtrl;

    /// <summary>Ctrl+Q: quits. The workspace takes it.</summary>
    internal static readonly Key QuitKey = Key.Q.WithCtrl;

    /// <summary>Shift+F1: the file path menu. The workspace takes it, as a hosted editor does not show one.</summary>
    internal static readonly Key FilePathKey = Key.F1.WithShift;

    /// <summary>The rows below the text when the search bar is closed: the message line and the key hints.</summary>
    private const int ClosedRows = 2;

    private readonly SearchBar _search;
    private readonly IEditorHost _host;
    private readonly string _path;
    private readonly MessageLine _message;
    private string _encoding = string.Empty;
    private string _newline = string.Empty;

    /// <summary>Creates the view of a file's text, with the caret at the start.</summary>
    /// <param name="host">The host of the editor, whose application shows the dialogs and the palette.</param>
    /// <param name="path">The path of the file, which chooses its syntax highlighting.</param>
    /// <param name="text">The text of the file, with its format.</param>
    internal TextEditorView(IEditorHost host, string path, SourceText text)
    {
        _host = host;
        _path = path;
        CanFocus = true;
        Area = new TextArea { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(ClosedRows), TabInserts = true, WordWrap = false };
        _search = new SearchBar { X = 0, Y = Pos.AnchorEnd(ClosedRows + 1), Width = Dim.Fill(), Height = 1, Visible = false };
        _message = new MessageLine { X = 0, Y = Pos.AnchorEnd(ClosedRows), Width = Dim.Fill(), Height = 1 };
        var hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        hints.Show(TextEditorHints.Edit, TextEditorHints.Right);
        Add(Area, _search, _message, hints);

        // The search bar passes these keys to this view, and the text area does not bind them, so the keys reach the view.
        _search.PassThroughKeys.Add(ReplaceAliasKey);
        _search.PassThroughKeys.Add(ReplaceKey);
        _search.PassThroughKeys.Add(GoToLineKey);
        Area.KeyBindings.Remove(GoToLineKey);
        Area.KeyBindings.Remove(ReplaceAliasKey);
        Area.KeyBindings.Remove(ReplaceKey);
        Load(text);
        _search.Closed += () =>
        {
            SetSearchOpen(false);
            Area.SetFocus();
        };
        _search.FocusPaneRequested += () => Area.SetFocus();
        _search.FindRequested += Find;
        _search.QueryChanged += _ => Find(false);
        Area.Document!.TextChanged += (_, _) => UpdatePosition();
        Area.CaretChanged += (_, _) => UpdatePosition();
    }

    /// <summary>The text area, which holds the text of the file.</summary>
    internal TextArea Area { get; }

    /// <summary>Loads the text of a file that was opened. The caret goes to the start, and the undo history is cleared.</summary>
    /// <param name="text">The text of the file.</param>
    internal void Load(SourceText text)
    {
        Area.LoadText(text.Text);
        ShowFormat(text);
    }

    /// <summary>
    /// Shows the text of a file that was reloaded from disk. The undo history is kept, so that an undo brings back the edits that the reload
    /// discarded. The caret keeps its line and column, clamped to the new text.
    /// </summary>
    /// <param name="text">The text of the file on disk.</param>
    internal void Reload(SourceText text)
    {
        TextDocument document = Area.Document!;
        TextLocation caret = document.GetLocation(Area.CaretOffset);
        Area.Text = text.Text;

        int lineNumber = Math.Min(caret.Line, document.LineCount);
        DocumentLine line = document.GetLineByNumber(lineNumber);
        int column = Math.Min(caret.Column - 1, line.Length);
        Area.CaretOffset = line.Offset + column;
        ShowFormat(text);
    }

    /// <summary>
    /// Takes the line break and the encoding of the file for the edits and the message line, and the syntax highlighting for its name and
    /// text. The highlighting is chosen here only, when the text comes from the disk, and not again as the text is edited.
    /// </summary>
    /// <param name="text">The text of the file, with its format.</param>
    private void ShowFormat(SourceText text)
    {
        Area.LineBreak = text.Newline;
        Area.HighlightingDefinition = SyntaxHighlighting.ForFile(_path, text.Text);
        _encoding = text.Encoding.WebName.ToUpperInvariant() + (text.HasBom ? " BOM" : string.Empty);
        _newline = text.Newline switch
        {
            "\r\n" => "CRLF",
            "\r" => "CR",
            _ => "LF",
        };
        UpdatePosition();
    }

    /// <summary>
    /// Shows the right part of the message line: the encoding, the line break, the caret's line and column, and the line count, as
    /// mdedit's edit mode shows them.
    /// </summary>
    private void UpdatePosition()
    {
        TextLocation caret = Area.Document!.GetLocation(Area.CaretOffset);
        int lines = Area.Document.LineCount;
        string count = lines == 1 ? "1 line" : $"{lines} lines";
        _message.SetPosition($"{_encoding}  {_newline}  {caret.Line}:{caret.Column}  {count}");
    }

    /// <summary>
    /// Shows or hides the search bar, on the row above the message line. The text area is one row shorter while the bar is open, so the bar
    /// takes a row of its own and no row of the text or the hints is hidden.
    /// </summary>
    /// <param name="open">Whether the bar is open.</param>
    private void SetSearchOpen(bool open)
    {
        _search.Visible = open;
        Area.Height = open ? Dim.Fill(ClosedRows + 1) : Dim.Fill(ClosedRows);
    }

    /// <summary>Runs the editor's keys that the text area does not take: the search, Replace, Go to line, and the command palette.</summary>
    /// <param name="key">The key.</param>
    protected override bool OnKeyDown(Key key)
    {
        if (key == GoToLineKey)
        {
            string? input = TextInputDialog.Ask(_host.App, "Go to line");
            if (int.TryParse(input, out int line))
            {
                Area.CaretOffset = Area.Document!.GetLineByNumber(Math.Clamp(line, 1, Area.Document.LineCount)).Offset;
            }

            UpdatePosition();
            return true;
        }

        if (key == ReplaceKey || key == ReplaceAliasKey)
        {
            Replace();
            return true;
        }

        if (key == FindKey)
        {
            SetSearchOpen(true);
            _search.FocusField(true);
            return true;
        }

        if (key == FindNextKey || key == FindPreviousKey)
        {
            Find(key == FindPreviousKey);
            return true;
        }

        if (key == CommandPalette.OpenKey)
        {
            ShowPalette();
            return true;
        }

        UpdatePosition();
        return base.OnKeyDown(key);
    }

    /// <summary>
    /// Ctrl+F1: shows the command palette over the editor. While the search field has the focus, the focus first goes to the text, so that the
    /// chosen key does not type into the field, and cancelling gives the focus back to the field (see <see cref="CommandPalette"/>).
    /// </summary>
    private void ShowPalette() => CommandPalette.Show(_host.App, _search, () => Area.SetFocus(), () => TextEditorHints.Commands);

    /// <summary>
    /// Replaces the matches of the search: the next one, or all of them, after the search, the choice and the replacement text are given. The
    /// search bar opens when it is not open, and says why when there is nothing to replace.
    /// </summary>
    private void Replace()
    {
        SetSearchOpen(true);
        SearchPattern? pattern = SearchPattern.Create(_search.Query, out string? error);
        if (pattern is null)
        {
            _search.SetStatus(error ?? "Enter a search term first");
            _search.FocusField(true);
            return;
        }

        var matches = pattern.Matches(Area.Text);
        if (pattern.TimedOut || matches.Count == 0)
        {
            _search.SetStatus(pattern.TimedOut ? "Search timed out" : "No matches");
            return;
        }

        int? choice = Confirm.Choose(_host.App, "Replace", matches.Count == 1 ? "Replace 1 match?" : $"Replace in {matches.Count} matches?", "Replace next", "Replace all", "Cancel");
        if (choice is not (0 or 1))
        {
            return;
        }

        string? replacement = TextInputDialog.Ask(_host.App, "Replace with");
        if (replacement is null)
        {
            return;
        }

        replacement = replacement.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", Area.LineBreak);
        if (choice == 0)
        {
            int origin = Area.HasSelection ? Area.SelectionStart : Area.CaretOffset;
            SearchMatch match = matches.FirstOrDefault(m => m.Start >= origin, matches[0]);
            Area.Document!.Replace(match.Start, match.Length, replacement);
            Area.CaretOffset = match.Start + replacement.Length;
        }
        else
        {
            string text = Area.Text;
            var result = new StringBuilder(text.Length);
            int offset = 0;
            foreach (SearchMatch match in matches)
            {
                result.Append(text, offset, match.Start - offset);
                result.Append(replacement);
                offset = match.End;
            }

            result.Append(text, offset, text.Length - offset);
            Area.Document!.Replace(0, text.Length, result.ToString());
        }

        Area.SetFocus();
    }

    /// <summary>Selects the next match of the search after the caret, or the previous one before the selection, and says how many there are.</summary>
    /// <param name="backward">Whether to find the previous match.</param>
    private void Find(bool backward)
    {
        SearchPattern? pattern = SearchPattern.Create(_search.Query, out string? error);
        if (pattern is null)
        {
            _search.SetStatus(error ?? string.Empty);
            return;
        }

        var matches = pattern.Matches(Area.Text);
        if (matches.Count == 0)
        {
            _search.SetStatus(pattern.TimedOut ? "Search timed out" : "No matches");
            return;
        }

        int origin = backward ? Area.SelectionStart : Area.HasSelection ? Area.SelectionEnd : Area.CaretOffset;
        SearchMatch match = backward
            ? matches.LastOrDefault(m => m.Start < origin, matches[^1])
            : matches.FirstOrDefault(m => m.Start >= origin, matches[0]);
        Area.SelectRange(match.Start, match.Length);
        _search.SetStatus(matches.Count == 1 ? "1 match" : $"{matches.Count} matches");
    }
}
