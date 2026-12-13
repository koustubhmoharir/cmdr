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

internal sealed class TextEditorView : View
{
    private readonly SearchBar _search;
    private readonly IEditorHost _host;
    private readonly string _path;
    private readonly Label _status;
    private readonly Label _hints;
    internal TextArea Area { get; }
    internal TextEditorView(IEditorHost host, string path, SourceText text)
    {
        _host = host;
        _path = path;
        CanFocus = true;
        Area = new TextArea { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(2), TabInserts = true, WordWrap = false };
        _search = new SearchBar { X = 0, Y = Pos.AnchorEnd(2), Width = Dim.Fill(), Height = 1, Visible = false };
        _status = new Label { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        _hints = new Label { X = 0, Y = Pos.AnchorEnd(2), Width = Dim.Fill(), Height = 1, Text = "^F Find  F3 Next  Shift+F3 Previous  ^H Replace  ^G Go to line" };
        Add(Area, _hints, _search, _status);
        _search.PassThroughKeys.Add(Key.H.WithCtrl);
        _search.PassThroughKeys.Add(Key.G.WithCtrl);
        Area.KeyBindings.Remove(Key.G.WithCtrl);
        Area.KeyBindings.Remove(Key.H.WithCtrl);
        Load(text);
        _search.Closed += () => { _search.Visible = false; _hints.Visible = true; Area.SetFocus(); };
        _search.FocusPaneRequested += () => Area.SetFocus();
        _search.FindRequested += Find;
        _search.QueryChanged += _ => Find(false);
        Area.Document!.TextChanged += (_, _) => UpdateStatus();
        Area.CaretChanged += (_, _) => UpdateStatus();
    }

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
    /// Takes the line break and the encoding of the file for the edits and the status line, and the syntax highlighting for its name and
    /// text. The highlighting is chosen here only, when the text comes from the disk, and not again as the text is edited.
    /// </summary>
    /// <param name="text">The text of the file, with its format.</param>
    private void ShowFormat(SourceText text)
    {
        Area.LineBreak = text.Newline;
        Area.HighlightingDefinition = SyntaxHighlighting.ForFile(_path, text.Text);
        _encoding = text.Encoding.EncodingName + (text.HasBom ? " BOM" : "");
        _newline = text.Newline switch { "\r\n" => "CRLF", "\r" => "CR", _ => "LF" };
        UpdateStatus();
    }

    private string _encoding = "";
    private string _newline = "";
    private void UpdateStatus()
    {
        var pos = Area.Document!.GetLocation(Area.CaretOffset);
        _status.Text = $"Ln {pos.Line}, Col {pos.Column}   {_encoding}   {_newline}";
    }
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.G.WithCtrl)
        {
            string? input = TextInputDialog.Ask(_host.App, "Go to line");
            if (int.TryParse(input, out int line))
                Area.CaretOffset = Area.Document!.GetLineByNumber(Math.Clamp(line, 1, Area.Document.LineCount)).Offset;
            UpdateStatus(); return true;
        }
        if (key == Key.H.WithCtrl)
        {
            Replace();
            return true;
        }
        if (key == Key.F.WithCtrl) { _search.Visible = true; _hints.Visible = false; _search.FocusField(true); return true; }
        if (key == Key.F3 || key == Key.F3.WithShift) { Find(key == Key.F3.WithShift); return true; }
        UpdateStatus();
        return base.OnKeyDown(key);
    }
    private void Replace()
    {
        _search.Visible = true;
        _hints.Visible = false;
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
        int? choice = Confirm.Choose(_host.App, "Replace", $"Replace in {matches.Count} matches?", "Replace next", "Replace all", "Cancel");
        if (choice is not (0 or 1)) return;
        string? replacement = TextInputDialog.Ask(_host.App, "Replace with");
        if (replacement is null) return;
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
    private void Find(bool backward)
    {
        SearchPattern? pattern = SearchPattern.Create(_search.Query, out string? error);
        if (pattern is null) { _search.SetStatus(error ?? ""); return; }
        var matches = pattern.Matches(Area.Text);
        if (matches.Count == 0) { _search.SetStatus(pattern.TimedOut ? "Search timed out" : "No matches"); return; }
        int origin = backward ? Area.SelectionStart : Area.HasSelection ? Area.SelectionEnd : Area.CaretOffset;
        SearchMatch match = backward ? matches.LastOrDefault(m => m.Start < origin, matches[^1]) : matches.FirstOrDefault(m => m.Start >= origin, matches[0]);
        Area.SelectRange(match.Start, match.Length);
        _search.SetStatus($"{matches.Count} matches");
    }
}
