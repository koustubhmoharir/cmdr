using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex;

/// <summary>
/// The tab of an archive: the breadcrumbs with the archive's name first, the status at their right, the list of the folder, the preview of a file in
/// its place, the find row, and the hints. The list is the browser's, with the archive's folders as its source (see <see cref="ArchiveSource"/>), so
/// it sorts, marks and finds as the browser does. A copy out takes entries to a folder; a delete or an add waits for the save, and can be undone.
/// </summary>
/// <remarks>
/// The list is made when the archive is first read, and stays: after a change, a save or a refresh it reads the new listing (see
/// <see cref="ShowListing"/>). While the archive is read, or when that failed, the place of the list shows the reading or the failure.
/// </remarks>
internal sealed partial class ArchiveView : View
{
    private readonly IApplication _app;
    private readonly string _archive;
    private readonly PathBreadcrumbs _crumbs = new() { Height = 1 };
    private readonly ArchiveTextRow _status = new() { X = 0, Y = 0, Width = 0, Height = 1 };
    private readonly ArchiveTextRow _notice = new() { X = 0, Y = 2, Width = Dim.Fill(), Height = 1, Visible = false };
    private readonly PreviewHeader _previewHeader;
    private readonly TabRule _rule;
    private readonly ListFindRow _findRow;
    private readonly FilePreview _preview;
    private readonly HintsLine _hints;
    private readonly TextDisplayOptions _display;
    private FileListView? _list;
    private ArchiveDocument? _document;
    private ArchiveSource? _source;
    private FileListFormats _formats = FileListFormats.Default;
    private ArchiveViewState? _keep;
    private bool _wasSearching;
    private int _statusWidth = -1;
    private int _listReserve;
    private string? _activity;

    /// <summary>Creates the tab's view. It shows the archive's name until the archive is read.</summary>
    /// <param name="app">The application the list and the menus run in.</param>
    /// <param name="archive">The archive's file.</param>
    /// <param name="display">The text editor's line numbers, which an entry's text tab shares.</param>
    internal ArchiveView(IApplication app, string archive, TextDisplayOptions display)
    {
        _app = app;
        _archive = archive;
        _display = display;
        CanFocus = true;
        AskPath = (title, folder, buttons, initial, done) => BrowserPathDialog.Ask(app, this, title, folder, buttons, initial, done);
        ShowMenu = (point, groups) => CommandPalette.ShowContext(app, new System.Drawing.Rectangle(point, new System.Drawing.Size(1, 1)), groups);

        _rule = new TabRule { X = 0, Y = 1, Width = Dim.Fill(), Height = 1 };
        _crumbs.Navigate += path =>
        {
            if (_list is { } list && path != list.Folder) list.Open(path);
        };
        _previewHeader = new PreviewHeader { X = 0, Y = 0, Width = Dim.Fill(), Height = 1, Visible = false };
        _findRow = new ListFindRow(text => _list?.Search(text)) { Y = 2, Visible = false };

        // The list and the preview end above the hints, as the browser's panes do.
        _preview = new FilePreview(app) { X = 0, Y = 2, Width = Dim.Fill(), Height = Dim.Fill(1), Visible = false, OnDisk = false };
        _preview.Changed += UpdateStatus;
        _preview.Changed += ShowHints;
        _preview.MenuRequested += at => ShowPreviewMenu(at);
        _preview.Shown += OnPreviewShown;
        _preview.Closed += OnPreviewClosed;
        _preview.Notice += message => Notice?.Invoke(message);
        _preview.OpenRequested += (path, _) =>
        {
            ClosePreview();
            OpenText(EntryPathOf(path));
        };
        _preview.CloseRequested += ClosePreview;

        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        _hints.ViewportChanged += (_, _) => ShowHints();
        ShowHints();

        Add(_crumbs, _status, _previewHeader, _rule, _notice, _findRow, _preview, _preview.FindBar, _hints);
        UpdateStatus();
    }

    /// <summary>Raised when the tab's list, status or preview changed. Raised on the UI thread.</summary>
    internal event Action? Changed;

    /// <summary>Raised with a message for the user, such as why a link cannot be opened. Raised on the UI thread.</summary>
    internal event Action<string>? Notice;

    /// <summary>Raised with the path in the archive of a file that is opened (Enter, or Enter in the preview), to be opened read-only.</summary>
    internal event Action<string>? TextRequested;

    /// <summary>Raised when the archive is asked to be read again (F5), whether or not it changed on disk.</summary>
    internal event Action? ReadAgain;

    /// <summary>Raised when a key of the tab changed the document: a delete, an undo or a redo.</summary>
    internal event Action? Edited;

    /// <summary>Raised when the save is chosen in a menu.</summary>
    internal event Action? SaveRequested;

    /// <summary>Whether a save runs, so that changes and a refresh wait.</summary>
    internal Func<bool> IsSaving { get; set; } = () => false;

    /// <summary>Cancels what runs for the tab, as Esc does. False when nothing does.</summary>
    internal Func<bool> CancelActivity { get; set; } = () => false;

    /// <summary>Raised with the formats the user chose in a column menu, so that the workspace keeps them for every browser and tab.</summary>
    internal event Action<FileListFormats>? FormatsChosen;

    /// <summary>
    /// Starts a job for the tab: a copy out or the extract of the whole archive. The workspace starts it, owned by this tab, and gives the answer. False
    /// when it does not start, and then the caller disposes what it was given.
    /// </summary>
    internal Func<FileJobRequest, bool>? StartJob { get; set; }

    /// <summary>The folder that the split browser above the archive shows, or null when no browser is open above it.</summary>
    internal Func<string?> OtherFolder { get; set; } = () => null;

    /// <summary>Asks the path question of a copy without a split browser. Replaced by tests.</summary>
    internal PathQuestion AskPath { get; set; }

    /// <summary>Shows a menu of the tab at a point of the screen. Replaced by tests.</summary>
    internal Action<System.Drawing.Point, IReadOnlyList<PaletteCommand>[]> ShowMenu { get; set; }

    /// <summary>The document of the archive, as it was read, or null while it is read or after a failure.</summary>
    internal ArchiveDocument? Document => _document;

    /// <summary>The list of the folder, or null while the archive is read or after a failure.</summary>
    internal FileListView? List => _list;

    /// <summary>The formats of the columns, as the settings give them.</summary>
    internal FileListFormats Formats => _formats;

    /// <summary>Puts the columns in the formats given, and shows them. The formats are the browser's, which keeps them.</summary>
    /// <param name="formats">The formats to show.</param>
    internal void SetFormats(FileListFormats formats)
    {
        _formats = formats;
        _list?.SetColumns(Columns());
        UpdateStatus();
    }

    /// <summary>Shows that the archive is being read for the first time. A list is shown once it is read.</summary>
    /// <param name="name">The name of the archive's file, which the reading names.</param>
    /// <param name="percent">How much of it is read, or null while that is not known.</param>
    internal void ShowReading(string name, int? percent)
    {
        string read = percent is { } value ? $" {value}%" : string.Empty;
        _notice.Set([($"Reading {name}…{read}", ArchiveTone.Plain)]);
        _notice.Visible = true;
        UpdateStatus();
    }

    /// <summary>
    /// Shows a failure in the missing colour, with the key that tries again. A first read that fails takes the place of the list. A later one keeps
    /// the list and the document read before, and the failure is shown over the tab's top row.
    /// </summary>
    /// <param name="message">The reason the archive cannot be read.</param>
    internal void ShowFailure(string message)
    {
        // The key comes first, so that it is still shown when a long reason is cut at the row's end.
        _notice.Set([($"Press F5 to try again. {message}", ArchiveTone.Missing)]);
        _notice.Visible = true;

        // Added again, the notice is drawn over the list it lies on.
        Remove(_notice);
        Add(_notice);
        UpdateStatus();
    }

    /// <summary>Shows a read archive: its list, at the folder and the cursor restored, or else at the root.</summary>
    /// <param name="document">The document that was read. The tab keeps its reference and disposes it.</param>
    /// <param name="restoreState">The state the tab was saved with, or null.</param>
    internal void ShowDocument(ArchiveDocument document, string? restoreState)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArchiveViewState? start = _keep ?? (restoreState is null ? null : ParseState(restoreState));
        _keep = null;
        bool viewHadFocus = HasFocus;

        _document = document;
        var source = new ArchiveSource(_archive, document.Listing);
        _source = source;
        var list = new FileListView(_app, source, Columns(), entry => entry.Details ?? new FileDetails(null, null, null))
        {
            X = 0,
            Y = 2 + _listReserve,
            Width = Dim.Fill(),
            Height = Dim.Fill(1),
        };
        list.Changed += OnListChanged;
        list.FileActivated += OnFileActivated;
        list.PreviewRequested += OnPreviewRequested;
        list.Notice += message => Notice?.Invoke(message);
        list.ContextRequested += point => ShowItemMenu(point);
        list.BlankContextRequested += point => ShowFolderMenu(point);
        list.HeaderContextRequested += (menu, anchor) => ShowColumnMenu(menu, anchor);
        _list = list;
        Add(list);

        string folder = start is null ? source.Root : ArchiveEntries.FullPathOf(_archive, start.Folder);
        list.Open(folder, start?.Cursor);
        _notice.Visible = false;
        _preview.Read = (path, cancellation) => ReadEntry(source, path, cancellation);
        _preview.Stat = path => StatEntry(source, path);
        if (viewHadFocus) list.SetFocus();
        OnListChanged();
    }

    /// <summary>
    /// Shows the document's entries as they are now, after a change, a save or a refresh. The list keeps its folder, cursor, marks, sort and find; a
    /// folder that is gone gives way to the nearest one above it. A preview reads its entry again, and closes when the entry is gone.
    /// </summary>
    internal void ShowListing() => UpdateListing(list => list.Refresh());

    /// <summary>
    /// Shows the entries after files were added: the marks are cleared, and the cursor goes to the first of them when their folder is the one shown.
    /// </summary>
    /// <param name="folder">The folder they were added to.</param>
    /// <param name="name">The name of the first item added, or null when there is none.</param>
    internal void ShowAdded(string folder, string? name) => UpdateListing(list =>
    {
        list.ClearMarks();
        if (name is not null && !list.IsSearching && PathComparison.Comparer.Equals(folder, FolderShown)) list.Open(list.Folder, name);
        else list.Refresh();
    });

    /// <summary>Shows what runs, such as a save, in the status; null when nothing does.</summary>
    internal void ShowActivity(string? activity)
    {
        _activity = activity;
        UpdateStatus();
        ShowHints();
    }

    /// <summary>The path in the archive of the folder that the list shows.</summary>
    internal string FolderShown => _list is null ? string.Empty : EntryPathOf(_list.Folder);

    /// <summary>The folder and the cursor shown, to save them with the workspace.</summary>
    internal ArchiveViewState CaptureState()
    {
        if (_list is null) return new ArchiveViewState(1, string.Empty, null);
        return new ArchiveViewState(1, ArchiveEntries.EntryPathOf(_archive, _list.Folder), _list.Current?.Name);
    }

    /// <summary>Applies a saved state, when the list is shown. Before that, the state waits for the document (see <see cref="ShowDocument"/>).</summary>
    /// <param name="state">The folder and the cursor.</param>
    internal void Restore(ArchiveViewState state)
    {
        if (_list is null) _keep = state;
        else _list.Open(ArchiveEntries.FullPathOf(_archive, state.Folder), state.Cursor);
    }

    // The source takes the document's new listing before the list reads it again.
    private void UpdateListing(Action<FileListView> read)
    {
        if (_list is not { } list || _source is null || _document is null) return;
        _source.Listing = _document.Listing;
        _notice.Visible = false;
        read(list);
        if (_preview.IsShown) _preview.CheckDisk();
        ShowHints();
        UpdateStatus();
    }

    /// <summary>The entry path of a full path under the archive, as <see cref="ArchiveEntries.EntryPathOf"/> maps it.</summary>
    internal string EntryPathOf(string fullPath) => ArchiveEntries.EntryPathOf(_archive, fullPath);

    /// <summary>The status as the tab shows it: the counts, the format, the read-only mark and the left-out entries.</summary>
    internal string StatusText => string.Join(", ", StatusSegments().Select(segment => segment.Text));

    /// <summary>The number of entries that the extraction leaves out, or zero while the archive is not read.</summary>
    internal int LeftOutCount => _document?.Listing.Refused.Count ?? 0;

    /// <summary>Whether the find row shows, and the list is searched by it.</summary>
    internal bool FindOpen => _findRow.Visible;

    /// <summary>Whether a file's preview shows in the place of the list.</summary>
    internal bool IsPreviewing => _preview.IsShown;

    /// <summary>The preview of a file in the tab.</summary>
    internal FilePreview Preview => _preview;

    /// <summary>The find row above the list.</summary>
    internal ListFindRow FindRow => _findRow;

    /// <summary>The hints on the last row.</summary>
    internal HintsLine Hints => _hints;

    /// <summary>Gets the list's own columns for the formats, with the Mode column left out while no entry has a mode.</summary>
    private IReadOnlyList<FileListColumn> Columns() =>
    [
        ArchiveStateColumn.Of(_archive, () => _source!.Listing),
        .. FileListColumns.Standard(formats: _formats),
        FileListColumns.Permissions(_formats.Mode) with { HideWhenEmpty = true },
    ];

    private static ArchiveViewState? ParseState(string json)
    {
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<ArchiveViewState>(json) is { Version: 1 } state ? state : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    // The file's content, as the preview reads it: the entry's own text, from the archive, on the thread pool.
    private static PreviewRead ReadEntry(ArchiveSource source, string path, CancellationToken cancellation)
    {
        ArchiveListing listing = source.Listing;
        string entry = source.EntryPathOf(path);
        ArchiveNode? node = listing.Find(entry);
        if (node is not { Kind: ArchiveNodeKind.File })
        {
            return new PreviewRead(null, $"{Path.GetFileName(path)} is not a file, so it cannot be previewed.");
        }

        using Stream content = listing.OpenContent(entry, cancellation);
        return PreviewText.ReadStream(content, path, node.Size ?? long.MaxValue, node.ModifiedUtc ?? DateTime.UnixEpoch, cancellation);
    }

    // The state of an entry for the preview's check: its size and time, or none when the entry is gone from the archive.
    private static (long Length, DateTime Modified)? StatEntry(ArchiveSource source, string path)
    {
        ArchiveNode? node = source.Listing.Find(source.EntryPathOf(path));
        return node is { Kind: ArchiveNodeKind.File } ? (node.Size ?? 0, node.ModifiedUtc ?? DateTime.UnixEpoch) : null;
    }

    // The list's folder or cursor moved, or it changed: the breadcrumbs follow the folder, the find row closes when the list ended its search by itself,
    // and the status follows.
    private void OnListChanged()
    {
        if (_list is not { } list) return;
        bool searchEnded = _wasSearching && !list.IsSearching;
        _wasSearching = list.IsSearching;
        if (searchEnded && _findRow.Visible) CloseFind(focusList: false);
        _crumbs.ShowPath(list.Folder, true, _archive);
        UpdateStatus();
        ShowHints();
        Changed?.Invoke();
    }

    // Enter on a row: a folder is entered by the list itself, so only a file comes here. A link has no content, so it says where it points.
    private void OnFileActivated(FolderEntry entry)
    {
        string entryPath = EntryPathOf(entry.FullPath);
        if (entry.IsReparsePoint)
        {
            string target = _document?.Listing.Find(entryPath)?.LinkTarget ?? string.Empty;
            Notice?.Invoke($"{entry.Name} is a link to {target}. Only a file can be opened.");
            return;
        }

        OpenText(entryPath);
    }

    private void OpenText(string entryPath) => TextRequested?.Invoke(entryPath);

    // Right on a file: its preview is read, and the list stays until the read is applied.
    private void OnPreviewRequested(FolderEntry entry)
    {
        if (entry.IsFolder) return;
        _preview.Begin(entry.FullPath);
    }

    // The preview shows: the list is set aside with its find row, and the header takes the path row's place.
    private void OnPreviewShown()
    {
        if (_list is { } list) list.Visible = false;
        _findRow.Visible = false;
        UpdateHeaderRow();
        ShowHints();
        Changed?.Invoke();
    }

    // The preview closes: the list is back with its state and the focus.
    private void OnPreviewClosed()
    {
        if (_list is { } list)
        {
            list.Visible = true;
            list.SetFocus();
        }

        UpdateHeaderRow();
        ShowHints();
        Changed?.Invoke();
    }

    private void ClosePreview() => _preview.Close();

    // The path row's place: while a preview shows, the header names its file, and the status is the header's.
    internal void UpdateHeaderRow()
    {
        bool header = _preview.IsShown || _findRow.Visible;
        _crumbs.Visible = !header;
        _status.Visible = !header;
        _previewHeader.Visible = header;
        UpdateListLayout();
        UpdateStatus();
        ShowHints();
    }

    // The list starts below the find row, when it is shown, and the rule above the list keeps its place.
    private void UpdateListLayout()
    {
        int reserve = _findRow.Visible ? 1 : 0;
        if (reserve == _listReserve) return;
        _listReserve = reserve;
        if (_list is not null) _list.Y = 2 + reserve;
        _findRow.Y = 2;
    }

    // The status at the right of the breadcrumbs: its segments in their colours, and the breadcrumbs take the room that is left.
    private void UpdateStatus()
    {
        IReadOnlyList<(string Text, ArchiveTone Tone)> segments = StatusSegments();
        string text = string.Join(", ", segments.Select(segment => segment.Text));
        int width = TextWidth.Columns(text);
        if (width != _statusWidth)
        {
            _statusWidth = width;
            _status.Width = width;
            _status.X = Pos.AnchorEnd(width);
            _crumbs.Width = Dim.Fill(width == 0 ? 1 : width + 1);
        }

        _status.Set(segments);

        // While a preview shows, the header carries the preview's status, as the browser's does, and names the file. In the find row it names the row
        // under the cursor, with the folder's status.
        if (_preview.IsShown) _previewHeader.Set(DisplayPath(_preview.FilePath ?? string.Empty), isFolder: false, _preview.StatusText());
        else if (_list is { } list && _findRow.Visible) _previewHeader.Set(DisplayPath(list.Current?.FullPath ?? string.Empty), list.Current?.IsFolder ?? false, text);
    }

    // The path a header names: the archive's name, then the entry's path in it, so that the header does not start at the disk's root.
    private string DisplayPath(string fullPath)
    {
        string name = Path.GetFileName(_archive);
        string entry = EntryPathOf(fullPath).Replace('/', Path.DirectorySeparatorChar);
        return entry.Length == 0 ? name : Path.Combine(name, entry);
    }

    // The segments of the status: the counts and the marks, the format, the read-only mark, the entries left out, and what runs. The reading and a failure
    // of the first read have none.
    private IReadOnlyList<(string Text, ArchiveTone Tone)> StatusSegments()
    {
        if (_document is null) return [];
        var segments = new List<(string Text, ArchiveTone Tone)>();
        if (_list is { } list)
        {
            int count = list.Entries.Count(entry => entry is not null);
            segments.Add((count == 1 ? "1 item" : $"{count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} items", ArchiveTone.Plain));
            if (list.MarkedCount > 0) segments.Add(($"{list.MarkedCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} marked", ArchiveTone.Plain));
        }

        segments.Add((FormatName(_document.Format), ArchiveTone.Plain));
        if (_document.ReadOnlyReason is not null) segments.Add(("read-only", ArchiveTone.Warning));
        if (_document.Listing.Refused.Count > 0)
        {
            segments.Add(($"{_document.Listing.Refused.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} left out", ArchiveTone.Missing));
        }

        if (_activity is not null) segments.Add((_activity, ArchiveTone.Plain));
        return segments;
    }

    // The name of a format, as the status shows it: the extension without the dot, so a tar.gz reads as tar.gz.
    internal static string FormatName(ArchiveFormat format) => format switch
    {
        ArchiveFormat.Zip => "zip",
        ArchiveFormat.Tar => "tar",
        ArchiveFormat.TarGzip => "tar.gz",
        ArchiveFormat.SevenZip => "7z",
        ArchiveFormat.Rar => "rar",
        ArchiveFormat.TarXz => "tar.xz",
        ArchiveFormat.TarBzip2 => "tar.bz2",
        ArchiveFormat.TarZstd => "tar.zst",
        _ => format.ToString(),
    };

    // The hints of the preview, or those of the list, whose changes are named while they apply. The menu keys are at the right (see PaneHints).
    private void ShowHints()
    {
        if (_preview.IsShown)
        {
            // Alt+T comes after ^F Find, the second of the preview's hints, and after the hint of Formatted that follows it.
            string? format = _preview.FormatCommandName;
            PaneHints.Show(_hints, FilePreview.PaneHintItems(_preview.ShowsCursor, format: format), 0, format is null ? 2 : 3, PaneHints.PreviewMenu);
            return;
        }

        var left = new List<Hint>
        {
            KeyHints.Bound(Key.C.WithAlt, "Alt+C Copy out"),
            KeyHints.Bound(Key.X.WithAlt, "Alt+X Extract"),
        };
        if (CanSave) left.Add(KeyHints.Bound(Key.S.WithCtrl, "^S Save"));
        if (CanUndo) left.Add(KeyHints.Bound(Key.Z.WithCtrl, "^Z Undo"));

        // There is no ^F hint while the find is open, and a search's rows are not sorted.
        if (!_findRow.Visible) left.Add(KeyHints.Bound(Key.F.WithCtrl, "^F Find"));
        int beforeTabs = left.Count;
        if (_list is not { IsSearching: true }) left.Add(KeyHints.Bound(Key.S.WithAlt, "Alt+S Sort"));
        PaneHints.Show(_hints, left, 0, beforeTabs, PaneHints.ItemMenu, PaneHints.FolderMenu);
    }

    /// <summary>The tab's own row: a run of segments, each in its colour, on the plain band of the rows.</summary>
    internal sealed class ArchiveTextRow : View
    {
        private IReadOnlyList<(string Text, ArchiveTone Tone)> _segments = [];

        /// <summary>Sets the segments drawn from the row's left, in their colours.</summary>
        internal void Set(IReadOnlyList<(string Text, ArchiveTone Tone)> segments)
        {
            _segments = segments;
            SetNeedsDraw();
        }

        /// <inheritdoc/>
        protected override bool OnDrawingContent(DrawContext? context)
        {
            var defaults = App?.Driver?.DefaultAttribute;
            Move(0, 0);
            SetAttribute(new Attribute(PickerColors.Directory, Color.None));
            AddStr(new string(' ', Math.Max(0, Viewport.Width)));
            Move(0, 0);

            // The segments are joined by ", " in the plain colour, as the width of the row counts them (see StatusText).
            for (int i = 0; i < _segments.Count; i++)
            {
                var (text, tone) = _segments[i];
                if (i > 0)
                {
                    SetAttribute(new Attribute(PickerColors.Directory, Color.None));
                    AddStr(", ");
                }

                SetAttribute(tone switch
                {
                    ArchiveTone.Warning => new Attribute(PickerColors.Match(Color.None, defaults), Color.None),
                    ArchiveTone.Missing => new Attribute(PickerColors.Missing, Color.None),
                    _ => new Attribute(PickerColors.Directory, Color.None),
                });
                AddStr(text);
            }

            return true;
        }
    }
}

/// <summary>The colour of a segment of the tab's text: the plain muted one, the warning colour of a read-only mark, or the missing colour of a failure.</summary>
internal enum ArchiveTone
{
    Plain,
    Warning,
    Missing,
}
