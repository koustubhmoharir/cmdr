using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex;

public sealed class TextEditorFactory : IEditorFactory
{
    internal const int MaxBytes = 16 * 1024 * 1024;

    // The choices of the run: every editor this factory opens shows the line numbers the same way (see TextDisplayOptions).
    internal TextDisplayOptions Display { get; } = new();
    public string Id => "text";
    public string Name => "Text";
    public bool Matches(string path) => false;
    public IEditorSession? Open(IEditorHost host, string path, FileCreation creation)
    {
        try
        {
            TextFile file;
            if (creation != FileCreation.None && !File.Exists(path))
            {
                if (creation == FileCreation.Ask && Confirm.Choose(host.App, "New file", $"Create {path}?", "Create", "Cancel") != 0) return null;
                file = TextFile.CreateNew(path, SourceText.Create("", Encoding.UTF8, false), Decode, MaxBytes);
            }
            else file = TextFile.Open(path, Decode, MaxBytes);
            return new TextEditorSession(host, file, Display);
        }
        catch (TextFileException ex) { throw new IOException(ex.Message, ex); }
    }
    /// <summary>
    /// Decodes the bytes of a text file: UTF-8 or a BOM-marked UTF-8 or UTF-16 text, with no NUL character. The text editor and the file
    /// preview use it, so that both refuse the same files with the same messages.
    /// </summary>
    /// <param name="bytes">The bytes of the file, or of the part of it that is read.</param>
    /// <param name="path">The path of the file, for the error.</param>
    /// <exception cref="TextFileException">The bytes are not text, or contain a NUL character.</exception>
    internal static SourceText Decode(byte[] bytes, string path)
    {
        SourceText text = SourceText.Decode(bytes, path);
        if (text.Text.Contains('\0')) throw new TextFileException("The file contains NUL characters and cannot be opened as text.") { Path = path };
        return text;
    }
}

internal sealed class TextEditorSession : IEditorSession, ILineNavigation, IEditorHistory, IEditorViewState
{
    private readonly IEditorHost _host;
    private readonly TextFile _file;
    private readonly TextEditorView _view;
    private string _baseline;
    private SourceText _format;
    private long _revision;
    private bool _loading;
    private bool _dirty;
    // Language is the language chosen for this path alone, which only the workspace keeps (see SyntaxChoices).
    private sealed record ViewState(int Version, int Line, int Column, int X, int Y, int[]? Folds,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Language = null);
    private ViewState? _pendingState;
    private bool _active, _restoring;
    internal TextEditorSession(IEditorHost host, TextFile file, TextDisplayOptions display)
    {
        _host = host; _file = file; _format = file.Text; _baseline = file.Text.Text;
        _view = new TextEditorView(host, file.Path, file.Text, display);
        _view.Area.CaretChanged += (_, _) => { if (!_restoring && !_loading) { _pendingState = null; Code?.CancelPendingFolds(); } };
        _view.UserInput += () => { _pendingState = null; Code?.CancelPendingFolds(); };
        _view.Area.Document!.TextChanged += (_, _) => { if (!_loading) { _revision++; _dirty = _view.Area.Text != _baseline; Changed?.Invoke(); } };
    }
    internal TextEditorView Editor => _view;
    internal CodeDocument? Code { get => _view.Code; set => _view.Code = value; }
    private bool _checking;
    private Action? _afterCheck;

    internal void WhenReady(Action move)
    {
        if (_checking) _afterCheck = move;
        else move();
    }

    public string CaptureViewState()
    {
        string? language = SyntaxChoices.For(_host.App).PathChoice(Path);
        if (_pendingState is { } pending) return JsonSerializer.Serialize(pending with { Language = language });
        var area = _view.Area;
        var location = area.Document!.GetLocation(area.CaretOffset);
        return JsonSerializer.Serialize(new ViewState(1, location.Line, location.Column - 1,
            area.SavedViewport.Left, area.SavedViewport.Top, Code?.CaptureFoldLines() ?? [], language));
    }

    public void RestoreViewState(string state)
    {
        try
        {
            var saved = JsonSerializer.Deserialize<ViewState>(state);
            if (saved is not { Version: 1, Line: > 0, Column: >= 0, X: >= 0, Y: >= 0 } ||
                saved.Folds is null || saved.Folds.Length > 100000 || saved.Folds.Any(x => x <= 0)) return;
            _pendingState = saved;
            if (saved.Language is { } language) SyntaxChoices.For(_host.App).Restore(Path, language);
        }
        catch (JsonException) { }
    }

    private void ApplyViewState()
    {
        if (!_active || _pendingState is not { } saved) return;
        _restoring = true;
        try
        {
            _view.GoToLine(saved.Line, saved.Column);
            Code?.RestoreFoldLines(saved.Folds!);
        }
        finally { _restoring = false; }
        _view.Area.RestoreViewport(saved.X, saved.Y);
        _pendingState = null;
    }

    public Action CapturePosition()
    {
        var position = _view.Area.Document!.GetLocation(_view.Area.CaretOffset);
        int top = _view.Area.Viewport.Y;
        return () =>
        {
            GoToLine(position.Line, position.Column - 1);
            _view.Area.Viewport = _view.Area.Viewport with { Y = top };
        };
    }

    public View View => _view;
    public string Path => _file.Path;
    public bool IsDirty => !_file.Exists || _dirty;
    public bool IsBusy => false;
    public long Revision => _revision;
    public string? LossWarning => null;
    public event Action? Changed;
    public bool PrepareToLeave() => true;
    public void Activate()
    {
        _active = true;
        // Another tab may have changed the line numbers while this one was hidden.
        _view.ApplyLineNumbers();
        _view.ApplyWrap();

        // The focus is set first, so that a question about a change on disk, shown over the editor, returns the focus here when it closes.
        _view.Area.SetFocus();
        _checking = true;
        CheckDisk(_ =>
        {
            _checking = false;
            Action? move = _afterCheck;
            _afterCheck = null;
            if (move != null) { _pendingState = null; move(); }
            else ApplyViewState();
        });
    }
    public void Deactivate() { _active = false; _afterCheck = null; Code?.Cancel(); }

    /// <summary>Goes to a line and a column, as Ctrl+G does (see <see cref="TextEditorView.GoToLine"/>).</summary>
    public void GoToLine(int line, int column) => _view.GoToLine(line, column);

    /// <summary>Goes to a match of a query at a line and a column, as the browser's find in files does (see <see cref="TextEditorView.GoToMatch"/>).</summary>
    public void GoToMatch(SearchQuery query, int line, int column) => _view.GoToMatch(query, line, column);

    // Asks what to do about a change on disk, then calls done with whether the document may go on: a reload or a cancel do not. A file error is shown
    // and done gets false. The question is shown over the editor, in its tab.
    private void CheckDisk(Action<bool> done)
    {
        bool changed;
        try
        {
            changed = _file.ChangedOnDisk();
        }
        catch (TextFileException ex)
        {
            FileError(ex.Message, done);
            return;
        }

        if (!changed)
        {
            done(true);
            return;
        }

        Confirm.Choose(_host.App, _view, "Changed on disk", Confirm.FileQuestion(Path, "Reload the file or keep your changes?", IsDirty ? "Reloading discards your unsaved changes." : null), ["Cancel", "Reload", "Keep mine"], choice => AnswerChangedOnDisk(choice, done));
    }

    private void AnswerChangedOnDisk(int? choice, Action<bool> done)
    {
        bool mayGoOn;
        try
        {
            mayGoOn = ChangedOnDiskChoice(choice);
        }
        catch (TextFileException ex)
        {
            FileError(ex.Message, done);
            return;
        }

        done(mayGoOn);
    }

    // The effect of the answer to the question about a change on disk, and whether the document may go on after it.
    private bool ChangedOnDiskChoice(int? choice)
    {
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

    private void FileError(string message, Action<bool> done) => Confirm.Choose(_host.App, _view, "File error", Confirm.FileQuestion(Path, "", message), ["OK"], _ => done(false));

    public void Save(Action<bool> completed)
    {
        // A question about the file is open over the editor, and its answer decides the save: the save is refused meanwhile.
        if (DialogScope.Of(_view)?.HasOpenDialog == true)
        {
            completed(false);
            return;
        }

        CheckDisk(ok =>
        {
            if (!ok)
            {
                completed(false);
                return;
            }

            bool success = false;
            bool asked = false;
            try
            {
                SourceText text = _format.WithText(_view.Area.Text);
                if (text.Text.Contains('\0')) throw new TextFileException("Text contains a NUL character.");
                if (text.Encoding.GetByteCount(text.Text) + (text.HasBom ? (text.Encoding.CodePage == 65001 ? 3 : 2) : 0) > TextEditorFactory.MaxBytes)
                    throw new TextFileException("The text exceeds the 16 MiB limit.");
                _file.Save(text); _format = text; _baseline = text.Text; _dirty = false; success = true; Code?.Saved(); Changed?.Invoke();
            }
            catch (TextFileException ex)
            {
                // The error box answers the save: completed is called when it closes, once.
                asked = true;
                Confirm.Choose(_host.App, _view, "Save error", Confirm.FileQuestion(Path, "", ex.Message), ["OK"], _ => completed(false));
            }
            finally
            {
                if (!asked) completed(success);
            }
        });
    }
    public void Dispose() { Code?.Dispose(); _view.Dispose(); }
}

/// <summary>
/// The view of a text file: the text area, the search bar above the text, the message line with the file's encoding, line break, caret
/// place and line count, and the key hints on the last row (see <see cref="TextEditorHints"/>). The keys are the editor's: the search, Replace,
/// Go to line, undo and redo, and the command palette. The workspace takes Ctrl+S and Ctrl+Q when the editor does not.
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

    /// <summary>Ctrl+G: goes to a line.</summary>
    internal static readonly Key GoToLineKey = Key.G.WithCtrl;

    /// <summary>Alt+L: shows or hides the line numbers, for the run (see <see cref="TextDisplayOptions"/>).</summary>
    internal static readonly Key LineNumbersKey = Key.L.WithAlt;

    /// <summary>Ctrl+Z: undoes the last edit.</summary>
    internal static readonly Key UndoKey = Key.Z.WithCtrl;

    /// <summary>Ctrl+Y: redoes the last undone edit.</summary>
    internal static readonly Key RedoKey = Key.Y.WithCtrl;

    /// <summary>Ctrl+S: saves the file. The workspace takes it.</summary>
    internal static readonly Key SaveKey = Key.S.WithCtrl;

    /// <summary>Ctrl+Q: quits. The workspace takes it.</summary>
    internal static readonly Key QuitKey = Key.Q.WithCtrl;

    /// <summary>The rows below the text when the search bar is closed: the message line and the key hints.</summary>
    private const int ClosedRows = 2;

    private readonly TextAreaSearch _find;
    private readonly IEditorHost _host;
    private readonly TextDisplayOptions _display;
    private readonly string _path;
    private readonly bool _readOnly;
    private readonly bool _onDisk;
    private readonly SyntaxChoices _syntax;

    // The language chosen for the file, or null for the detected one, as the text is coloured.
    private string? _language;
    private bool _languageMessage;
    private ReadOnlyNote? _readOnlyNote;
    private readonly MessageLine _message;
    private string _encoding = string.Empty;
    private string _newline = string.Empty;

    /// <summary>Creates the view of a file's text, with the caret at the start.</summary>
    /// <param name="host">The host of the editor, whose application shows the dialogs and the palette.</param>
    /// <param name="path">The path of the file, which chooses its syntax highlighting.</param>
    /// <param name="text">The text of the file, with its format.</param>
    /// <param name="display">The choices of the run, such as the line numbers, which the view applies when it is made.</param>
    /// <param name="readOnly">Whether the text is only read: the edits are refused and the keys, menus and hints that make them are left out.</param>
    /// <param name="onDisk">Whether the path is a file of the disk, and not an entry of an archive.</param>
    internal TextEditorView(IEditorHost host, string path, SourceText text, TextDisplayOptions display, bool readOnly = false, bool onDisk = true)
    {
        _host = host;
        _onDisk = onDisk;
        _syntax = SyntaxChoices.For(host.App);
        ShowChoices = commands => CommandPalette.Show(host.App, commands);
        _display = display;
        _path = path;
        _readOnly = readOnly;
        CanFocus = true;
        Area = new DocumentArea(() => UserInput?.Invoke())
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(ClosedRows),
            TabInserts = true,
            WordWrap = false,
        };
        ApplyLineNumbers();
        _find = new TextAreaSearch(() => Area, SetSearchOpen);
        _find.Bar.X = 0;
        _find.Bar.Y = 0;
        _find.Bar.Width = Dim.Fill();
        _find.Bar.Height = 1;
        _find.Bar.Visible = false;
        _message = new MessageLine { X = 0, Y = Pos.AnchorEnd(ClosedRows), Width = Dim.Fill(), Height = 1 };
        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        _hints.Show(TextEditorHints.Edit, TextEditorHints.Right);
        _hints.Follow(_find.Bar);
        Add(Area, _find.Bar, _message, _hints);

        // The search bar passes these keys to this view, and the text area does not bind them, so the keys reach the view.
        _find.Bar.PassThroughKeys.Add(ReplaceKey);
        _find.Bar.PassThroughKeys.Add(GoToLineKey);
        Area.KeyBindings.Remove(GoToLineKey);
        Area.KeyBindings.Remove(ReplaceKey);
        Load(text);
        Area.Document!.TextChanged += (_, _) => UpdatePosition();
        Area.CaretChanged += (_, _) => UpdatePosition();
        if (readOnly) MakeReadOnly();
        else FilePathMenu.AddContextItem(Area, host);

        // As for the file path, the list is shown once the text area's menu has closed.
        Area.ContextMenu?.Root?.Add(new MenuItem(SyntaxChoices.CommandName, Key.Empty, () => host.App.AddTimeout(TimeSpan.FromMilliseconds(1), () =>
        {
            ChooseLanguage();
            return false;
        })));
        _syntax.Changed += ApplyLanguage;
        UserInput += ClearLanguageMessage;
    }

    /// <summary>Shows the list of languages. A test replaces it, since the list is modal.</summary>
    internal Action<IReadOnlyList<PaletteCommand>> ShowChoices { get; set; }

    /// <summary>Asks for the language of the file, which the palette and the context menu do.</summary>
    internal void ChooseLanguage() => ShowChoices(_syntax.Commands(_path, _onDisk, Area.Document!.Text, ShowLanguageMessage));

    // The message stays until the next input. The read-only mark, which lies over the start of the line, gives way to it.
    private void ShowLanguageMessage(string message, bool error)
    {
        _message.ShowMessage(message, error);
        _languageMessage = true;
        if (_readOnlyNote is not null) _readOnlyNote.Visible = false;
    }

    private void ClearLanguageMessage()
    {
        if (!_languageMessage) return;
        _languageMessage = false;
        _message.ClearMessage();
        if (_readOnlyNote is not null) _readOnlyNote.Visible = true;
    }

    // Colours the text again when the choice for the file changed. Only the colours change.
    private void ApplyLanguage()
    {
        string? language = _syntax.ChoiceFor(_path, _onDisk);
        if (language == _language) return;
        _language = language;
        Area.HighlightingDefinition = SyntaxChoices.Definition(_path, Area.Document!.Text, language);
        Area.SetNeedsDraw();
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing) _syntax.Changed -= ApplyLanguage;
        base.Dispose(disposing);
    }

    /// <summary>The words the read-only view shows on its message line, in the warning colour.</summary>
    internal const string ReadOnlyText = "Read-only";

    // The keys that undo and redo, which a read-only view does not bind: the text area's own, and the alternative of Ctrl+Z.
    private static readonly Key[] UndoKeys = [Key.Z.WithCtrl, Key.Y.WithCtrl, Key.Z.WithCtrl.WithShift, new Key('/').WithCtrl];

    // A read-only view refuses the edits in the text area, and leaves the commands that make them out of its keys, its context menu, its hints and its
    // palette. The message line shows that the text is read-only, in the warning colour, over its empty left part.
    private void MakeReadOnly()
    {
        Area.ReadOnly = true;
        foreach (Key key in UndoKeys) Area.KeyBindings.Remove(key);
        if (Area.ContextMenu?.Root is { } menu)
        {
            foreach (View item in menu.GetSubViews(includePadding: true).ToArray())
            {
                if (item is MenuItem { Command: Command.Cut or Command.Paste or Command.DeleteAll or Command.Undo or Command.Redo }) menu.Remove(item);
            }
        }

        _hints.Show(TextEditorHints.ReadOnly, TextEditorHints.Right);
        _readOnlyNote = new ReadOnlyNote { X = 0, Y = Pos.AnchorEnd(ClosedRows), Width = TextWidth.Columns(ReadOnlyText), Height = 1 };
        Add(_readOnlyNote);
    }

    // The words of the read-only mark, in the warning colour, on the band of the message line.
    private sealed class ReadOnlyNote : View
    {
        protected override bool OnDrawingContent(DrawContext? context)
        {
            // The text starts at the note's own first cell, so that it is drawn where the note is, not where the last drawing left the cursor.
            Move(0, 0);
            SetAttribute(new Attribute(PickerColors.Match(BarColors.Background), BarColors.Background, TextStyle.None));
            AddStr(ReadOnlyText);
            return true;
        }
    }

    /// <summary>The text area, which holds the text of the file.</summary>
    internal TextArea Area { get; }
    private readonly HintsLine _hints;
    internal CodeDocument? Code
    {
        get;
        set
        {
            field = value;
            ApplyLineNumbers();
            _hints.Show(value == null ? TextEditorHints.Edit : TextEditorHints.Code, TextEditorHints.Right);
        }
    }

    internal event Action? UserInput;

    private sealed class DocumentArea(Action input) : TextArea
    {
        protected override bool OnKeyDown(Key key)
        {
            input();
            if (key == Key.CursorUp.WithCtrl || key == Key.CursorDown.WithCtrl)
            {
                ScrollRow(key == Key.CursorDown.WithCtrl ? 1 : -1);
                return true;
            }
            return base.OnKeyDown(key);
        }

        protected override bool OnMouseEvent(Mouse mouse)
        {
            if (mouse.IsPressed || mouse.Flags.HasFlag(MouseFlags.WheeledUp) || mouse.Flags.HasFlag(MouseFlags.WheeledDown)) input();
            return base.OnMouseEvent(mouse);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) WordWrap = false;
            base.Dispose(disposing);
        }
    }
    internal MessageLine Status => _message;

    // The palette's Copy file path…: the host shows its menu for the shown document.
    internal void CopyFilePath() => (_host as IEditorHostFilePath)?.ShowFilePathMenu();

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
    /// text, or for the language chosen for the file. The highlighting is chosen when the text comes from the disk and when the choice changes,
    /// and not again as the text is edited.
    /// </summary>
    /// <param name="text">The text of the file, with its format.</param>
    private void ShowFormat(SourceText text)
    {
        Area.LineBreak = text.Newline;
        _language = _syntax.ChoiceFor(_path, _onDisk);
        Area.HighlightingDefinition = SyntaxChoices.Definition(_path, text.Text, _language);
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
    /// Puts the caret at a line and a column, and shows it: the text area scrolls the caret into view when it is set. The line is clamped to the
    /// lines of the text, and the column to the length of its line.
    /// </summary>
    /// <param name="line">The line, counted from 1.</param>
    /// <param name="column">The column, counted from 0 in UTF-16 units.</param>
    internal void GoToLine(int line, int column)
    {
        Code?.Reveal(line);
        DocumentLine target = Area.Document!.GetLineByNumber(Math.Clamp(line, 1, Area.Document.LineCount));
        Area.CaretOffset = target.Offset + Math.Clamp(column, 0, target.Length);
        UpdatePosition();
    }

    /// <summary>
    /// Goes to a match of a query at a line and a column, from outside the editor (the browser's find in files). The find bar opens with the query,
    /// without the focus, and the first match that starts at or after the place is selected (see <see cref="TextAreaSearch.FindAt"/>). When no match
    /// starts there any more, the caret goes to the start of the line. Either way the caret's row is shown in the middle of the text.
    /// </summary>
    /// <param name="query">The query of the search that found the match.</param>
    /// <param name="line">The line of the match, counted from 1.</param>
    /// <param name="column">The column of the match, counted from 0 in UTF-16 units.</param>
    internal void GoToMatch(SearchQuery query, int line, int column)
    {
        Code?.Reveal(line);
        DocumentLine target = Area.Document!.GetLineByNumber(Math.Clamp(line, 1, Area.Document.LineCount));
        if (!_find.FindAt(query, target.Offset + Math.Clamp(column, 0, target.Length)))
        {
            Area.CaretOffset = target.Offset;
        }

        Area.CenterCaretRow();
        UpdatePosition();
    }

    /// <summary>
    /// Shows or hides the search bar, on the first row. The text area is one row shorter while the bar is open, so the bar
    /// takes a row of its own and no row of the text or the hints is hidden.
    /// </summary>
    /// <param name="open">Whether the bar is open.</param>
    private void SetSearchOpen(bool open)
    {
        _find.Bar.Visible = open;
        Area.Y = open ? 1 : 0;
    }

    /// <summary>
    /// Applies the run's choice of the line numbers to the text area's gutter: the numbers, or no gutter, so that the text starts at the first
    /// column. Another tab may change the choice, so the session applies it again when it is shown (see <see cref="TextEditorSession.Activate"/>).
    /// </summary>
    internal void ApplyLineNumbers() => Area.GutterOptions =
        (_display.LineNumbers ? GutterOptions.LineNumbers : GutterOptions.None) |
        (Code != null ? GutterOptions.Folding : GutterOptions.None);

    internal void ApplyWrap()
    {
        bool wrap = ReadingPreferences.For(_host.App).Wrap;
        if (Area.WordWrap != wrap) Area.WordWrap = wrap;
    }

    /// <summary>Runs the editor's keys that the text area does not take: the search, Replace, Go to line, the line numbers, and the command palette.</summary>
    /// <param name="key">The key.</param>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.W.WithAlt)
        {
            ReadingPreferences.For(_host.App).ToggleWrap();
            ApplyWrap();
            return true;
        }

        if (key == LineNumbersKey)
        {
            _display.LineNumbers = !_display.LineNumbers;
            ApplyLineNumbers();
            return true;
        }

        if (key == GoToLineKey)
        {
            // The caret moves when the question closes with a number. The dialog is in this editor's tab.
            TextInputDialog.Ask(_host.App, this, "Go to line", string.Empty, input =>
            {
                if (int.TryParse(input, out int line))
                {
                    GoToLine(line, 0);
                }

                UpdatePosition();
            });
            return true;
        }

        if (key == ReplaceKey && !_readOnly)
        {
            Replace();
            return true;
        }

        if (key == FindKey)
        {
            _find.Open(focusBar: true);
            return true;
        }

        if (key == FindNextKey || key == FindPreviousKey)
        {
            _find.Find(next: key == FindNextKey);
            return true;
        }

        if (key == CommandPalette.OpenKey)
        {
            ShowPalette();
            return true;
        }

        if (key == Key.Esc && _find.HandleEscape())
        {
            return true;
        }

        UpdatePosition();
        return base.OnKeyDown(key);
    }

    /// <summary>
    /// Ctrl+P: shows the command palette over the editor. While the search field has the focus, the focus first goes to the text, so that the
    /// chosen key does not type into the field, and cancelling gives the focus back to the field (see <see cref="CommandPalette"/>).
    /// </summary>
    private void ShowPalette() => CommandPalette.Show(_host.App, _find.Bar, () => Area.SetFocus(), () => Code?.Commands
        ?? (_readOnly ? TextEditorHints.ReadOnlyCommands(CopyFilePath, ChooseLanguage) : TextEditorHints.Commands(CopyFilePath, ChooseLanguage)));

    /// <summary>
    /// Replaces the matches of the search: the next one, or all of them, after the search, the choice and the replacement text are given. The
    /// search bar opens when it is not open, and says why when there is nothing to replace.
    /// </summary>
    private void Replace()
    {
        _find.Reveal();
        TextAreaReplace.Run(_host.App, this, Area, _find.Bar, _find.Pattern, _find.Matches);
    }
}
