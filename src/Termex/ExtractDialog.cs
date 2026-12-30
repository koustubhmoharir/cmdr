using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Shared.Tui.Files;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex;

/// <summary>
/// Asks where an archive is extracted, and in which layout. The archive is read on a thread of its own when the dialog opens: the layouts are
/// offered when the reading ends, and Extract is disabled until then. The answer is the resolved target and the options of the job.
/// </summary>
internal sealed class ExtractDialog : Dialog<ExtractDialog.Answer?>, IScopedDialog
{
    internal readonly record struct Answer(string Target, bool CreateParents, ExtractOptions Options);

    private const int MaxWidth = 76;

    // The most rows the dialog can need: the first line, the target, the toggle, a blank, the heading, three layouts, the refusals and the problem line.
    private const int ContentRows = 10;
    private readonly IApplication _app;
    private readonly Func<string, CancellationToken, ArchiveContents> _read;
    private readonly string _archivePath;
    private readonly string _fileName;
    private readonly string _stem;
    private readonly string _folder;
    private readonly CancellationTokenSource _reading = new ();
    private readonly List<ArchiveLayout> _layouts = [];
    private readonly ExtractLine _summary;
    private readonly ExtractLine _refused;
    private readonly ExtractLine _targetLine;
    private readonly TextField _target;
    private readonly PathListAutocomplete _completion;
    private readonly ParentToggle _parents;
    private readonly ExtractLine _heading;
    private readonly LayoutList _list;
    private readonly NameField _name;
    private readonly ExtractLine _problemLine;
    private readonly Button _extract;
    private ArchiveContents? _contents;
    private string? _problem;
    private int _chosen;
    private bool _closed;

    private ExtractDialog(IApplication app, string archivePath, string folder, Func<string, CancellationToken, ArchiveContents> read)
    {
        _app = app;
        _read = read;
        _archivePath = archivePath;
        _fileName = Path.GetFileName(archivePath);
        _stem = ExtractText.Stem(_fileName);
        _folder = folder;
        Title = "Extract";
        Width = Dim.Func(_ => Math.Max(1, Math.Min(MaxWidth, SuperView?.Viewport.Width ?? app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(ContentRows + 4, SuperView?.Viewport.Height ?? app.Screen.Height)));

        _summary = new ExtractLine(width => ExtractText.Summary(_contents, _fileName, width)) { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
        _refused = new ExtractLine(_ => ExtractText.Refused(Refused)) { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
        _targetLine = new ExtractLine(ExtractText.TargetRow) { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
        _target = new TextField { X = ExtractText.TargetColumn, Y = 0, Width = Dim.Func(_ => Math.Max(1, Viewport.Width - ExtractText.TargetColumn - 1)), Text = folder };
        TextFieldCopy.SendToTerminal(_target);
        _completion = new PathListAutocomplete(_target, this, () => folder, new FolderNameCache(), PathCompletionMode.Dialog);
        _target.Autocomplete = _completion;
        _parents = new ParentToggle(false) { X = 0, Y = 0, Width = Dim.Fill() };
        _heading = new ExtractLine(_ => ExtractText.Heading()) { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
        _list = new LayoutList(this) { X = 0, Y = 0, Width = Dim.Fill(), Height = 1, Visible = false };
        _name = new NameField(this)
        {
            X = ExtractText.NameColumn,
            Y = 0,
            Width = Dim.Func(_ => ExtractText.NameFieldWidth(_stem, Items, Viewport.Width)),
            Text = _stem,
            CanFocus = false,
            Visible = false,
        };
        _problemLine = new ExtractLine(_ => ExtractText.Problem(_problem)) { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };

        Add(_summary, _refused, _targetLine, _target, _parents, _heading, _list, _name, _problemLine);

        _extract = new Button { Text = "_Extract", Enabled = false };
        _extract.Accepting += (_, e) => { e.Handled = true; Extract(); };
        AddButton(_extract);
        var cancel = new Button { Text = "_Cancel" };
        cancel.Accepting += (_, e) => { e.Handled = true; RequestStop(); };
        AddButton(cancel);
        DefaultButtonIndex = 0;

        Initialized += (_, _) => ShowInitial();
        Arrange();
        TabRing.Attach(this);
    }

    /// <summary>The problem that stopped the last read, when the read failed. The dialog is closed then, and the browser shows it.</summary>
    internal string? ReadError { get; private set; }

    /// <summary>Whether a layout is chosen and its new folder's name is the one typed. The name field can be focused only then.</summary>
    private bool NameChosen => _layouts.Count > 0 && _layouts[_chosen] == ArchiveLayout.NewFolder;

    private int Refused => _contents?.Refused.Count ?? 0;

    private int Items => _contents?.DirectItems ?? 0;

    /// <summary>
    /// Shows the dialog over <paramref name="from"/>, then reads the archive on a thread of its own. The result is given to <paramref name="done"/>
    /// when the dialog closes: the answer, or none when it was cancelled or the read failed (see <see cref="ReadError"/>).
    /// </summary>
    /// <param name="read">Reads the archive. Null reads it with <see cref="ArchiveContents.Read"/>; a test gives its own.</param>
    internal static void Ask(IApplication app, View from, string archivePath, string folder, Action<ExtractDialog> done,
        Func<string, CancellationToken, ArchiveContents>? read = null)
    {
        var dialog = new ExtractDialog(app, archivePath, folder, read ?? ArchiveContents.Read);
        DialogScope.Show(app, from, dialog, closed => done(closed));
        dialog.StartReading();
    }

    public override void RequestStop()
    {
        _closed = true;
        _reading.Cancel();
        if (!DialogScope.Stop(this)) base.RequestStop();
    }

    protected override void Dispose(bool disposing)
    {
        _closed = true;
        _reading.Cancel();
        base.Dispose(disposing);
    }

    // Enter in a field arrives here as the accept command. The base would close the dialog then, even when Extract is disabled, so it is not called:
    // Enter completes while the list of completions is open, and otherwise extracts.
    protected override bool OnAccepting(CommandEventArgs args)
    {
        if (_target.HasFocus && _completion.Popup.Visible)
        {
            _completion.ProcessKey(Key.Enter);
            return true;
        }

        Extract();
        return true;
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.I.WithAlt) { _parents.Toggle(); return true; }
        if (_target.HasFocus && _completion.Popup.Visible && (key == Key.Enter || key == Key.Esc))
        {
            _completion.ProcessKey(key);
            return true;
        }

        if (key == Key.Esc) { RequestStop(); return true; }
        if (_name.HasFocus && (key == Key.CursorUp || key == Key.CursorDown))
        {
            Choose(_chosen + (key == Key.CursorDown ? 1 : -1), focus: true);
            return true;
        }

        if (key == Key.Enter)
        {
            // Enter on the Cancel button cancels, as the button does. Otherwise it extracts, which does nothing while the archive is read.
            if (Array.FindIndex(Buttons, button => button.HasFocus) == 1) { RequestStop(); return true; }
            Extract();
            return true;
        }

        return base.OnKeyDown(key);
    }

    private void StartReading()
    {
        string path = _archivePath;
        CancellationToken token = _reading.Token;
        _ = Task.Run(() => ReadArchive(path, token));
    }

    // Runs on a thread of its own. A cancelled read says nothing; any other failure is sent to the UI thread, which closes the dialog.
    private void ReadArchive(string path, CancellationToken token)
    {
        ArchiveContents contents;
        try
        {
            contents = _read(path, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            string message = ex is ArchiveException ? ex.Message : $"{_fileName} cannot be read: {ex.Message}";
            _app.Invoke(() => Failed(message));
            return;
        }

        _app.Invoke(() => Finished(contents));
    }

    // The UI thread. A result that comes after the dialog has closed is dropped.
    private void Finished(ArchiveContents contents)
    {
        if (_closed) { return; }

        _contents = contents;
        if (contents.DirectItems > 0)
        {
            _layouts.AddRange(ExtractText.Offered(contents));
            _chosen = _layouts.IndexOf(ExtractText.Default(contents));
        }

        _extract.Enabled = contents.DirectItems > 0;
        Arrange();
    }

    private void Failed(string message)
    {
        if (_closed) { return; }

        ReadError = message;
        RequestStop();
    }

    private void Extract()
    {
        if (_contents is not { DirectItems: > 0 }) { return; }

        _problem = null;
        string typed = _target.Text;
        string? resolved = string.IsNullOrWhiteSpace(typed) ? null : TypedPath.Resolve(typed, _folder);
        if (resolved is null || File.Exists(resolved) || (!_parents.Checked && !Directory.Exists(resolved)))
        {
            Problem($"'{typed}' is not an existing folder.", _target);
            return;
        }

        ArchiveLayout layout = _layouts[_chosen];
        string? newName = layout == ArchiveLayout.NewFolder ? _name.Text : null;
        if (newName is not null && FileOperations.CheckName(newName) is { } refusal)
        {
            Problem(refusal, _name);
            return;
        }

        Result = new Answer(resolved, _parents.Checked, new ExtractOptions(layout, newName));
        RequestStop();
    }

    private void Problem(string message, View focus)
    {
        _problem = message;
        _problemLine.SetNeedsDraw();
        focus.SetFocus();
    }

    // Chooses a layout. The list keeps the focus when asked, so that the arrows and the typing go on from there.
    internal void Choose(int index, bool focus)
    {
        if (_layouts.Count == 0) { return; }

        if (focus) { _list.SetFocus(); }
        _chosen = Math.Clamp(index, 0, _layouts.Count - 1);
        _name.CanFocus = NameChosen;
        _list.SetNeedsDraw();
    }

    // A printable key that the list gets while the new folder's layout is chosen goes into its name, which takes the focus.
    internal bool TypeIntoName(Key key)
    {
        if (!NameChosen || key.IsAlt || key.IsCtrl || key.AsRune.Value < 0x20) { return false; }

        _name.SetFocus();
        return _name.NewKeyDownEvent(key);
    }

    private void ShowInitial()
    {
        ColourName();
        _target.SetFocus();
        _target.SelectAll();
    }

    // The name is drawn in the folder colour, bold, as the folder names of the lines are.
    private void ColourName()
    {
        Attribute editable = _name.GetAttributeForRole(VisualRole.Editable);
        Attribute focus = _name.GetAttributeForRole(VisualRole.Focus);
        Color folder = PickerColors.FolderName(editable.Background, App?.Driver?.DefaultAttribute);
        _name.SetScheme(_name.GetScheme() with
        {
            Editable = new Attribute(folder, editable.Background, TextStyle.Bold),
            Focus = new Attribute(folder, focus.Background, TextStyle.Bold),
        });
    }

    // Places the rows for the state they are in. The dialog's size does not change, and a result that arrives moves nothing that was shown.
    private void Arrange()
    {
        int y = 1;
        _targetLine.Y = _target.Y = y++;
        _parents.Y = y++;
        y++;
        bool layouts = _layouts.Count > 0;
        _heading.Visible = _list.Visible = _name.Visible = layouts;
        if (layouts)
        {
            _heading.Y = y++;
            _list.Y = y;
            _list.Height = _layouts.Count;
            _name.Y = y + _layouts.IndexOf(ArchiveLayout.NewFolder);
            y += _layouts.Count;
        }

        // The refusals come below the layouts, so that the target does not move while the user types in it.
        _refused.Visible = Refused > 0;
        if (_refused.Visible) { _refused.Y = y++; }

        _name.CanFocus = NameChosen;
        _problemLine.Y = y;
        foreach (View row in new View[] { _summary, _refused, _targetLine, _heading, _list, _problemLine }) { row.SetNeedsDraw(); }
    }

    // The row of one layout, with its mark: a bold dot on the chosen one, on the focus colour while the list has the focus.
    private void DrawLayout(View view, int row, int width)
    {
        bool chosen = row == _chosen;
        Attribute normal = view.GetAttributeForRole(VisualRole.Normal);
        Attribute mark = chosen && view.HasFocus
            ? SelectionColors.OnOwnColor(normal with { Style = TextStyle.Bold }, view.App?.Driver?.DefaultAttribute, false)
            : new Attribute(normal.Foreground, normal.Background, chosen ? normal.Style | TextStyle.Bold : normal.Style);
        view.Move(0, row);
        view.SetAttribute(mark);
        view.AddStr(chosen ? "(•)" : "( )");
        view.SetAttribute(normal);
        ExtractText.Draw(view, ExtractText.Layout(_layouts[row], _contents!, _fileName, width), ExtractText.MarkWidth, row, width, chosen);
    }

    // A line of the dialog, drawn from the pieces that its builder gives for the width.
    private sealed class ExtractLine(Func<int, IReadOnlyList<ExtractPiece>> pieces) : View
    {
        protected override bool OnDrawingContent(DrawContext? context)
        {
            ExtractText.Draw(this, pieces(Viewport.Width), 0, 0, Viewport.Width);
            return true;
        }
    }

    // The layouts, one row each. The arrows move the choice, a click chooses a row, and a printable key goes into the name.
    private sealed class LayoutList : View
    {
        private readonly ExtractDialog _owner;

        internal LayoutList(ExtractDialog owner)
        {
            _owner = owner;
            CanFocus = true;
            TabStop = TabBehavior.TabStop;
        }

        protected override bool OnDrawingContent(DrawContext? context)
        {
            for (int row = 0; row < _owner._layouts.Count; row++)
            {
                _owner.DrawLayout(this, row, Viewport.Width);
            }

            return true;
        }

        protected override bool OnKeyDown(Key key)
        {
            if (key == Key.CursorUp || key == Key.CursorDown)
            {
                _owner.Choose(_owner._chosen + (key == Key.CursorDown ? 1 : -1), focus: true);
                return true;
            }

            return _owner.TypeIntoName(key) || base.OnKeyDown(key);
        }

        protected override bool OnMouseEvent(Mouse mouse)
        {
            if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked)) { return base.OnMouseEvent(mouse); }
            if (mouse.Position is not { } point || point.Y >= _owner._layouts.Count) { return base.OnMouseEvent(mouse); }

            _owner.Choose(point.Y, focus: true);
            return true;
        }
    }

    // The name of the new folder. A click on it chooses its layout first, so that the field can take the focus.
    private sealed class NameField(ExtractDialog owner) : TextField
    {
        protected override bool OnMouseEvent(Mouse mouse)
        {
            if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked)) { owner.Choose(owner._layouts.IndexOf(ArchiveLayout.NewFolder), focus: false); }

            return base.OnMouseEvent(mouse);
        }
    }
}
