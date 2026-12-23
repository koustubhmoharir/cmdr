using System.Text;
using Dbx.Core;
using Dbx.Core.Catalog;
using Dbx.Core.Connections;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Dbx.Tui;

/// <summary>
/// The Tables and views tab: a filter over the outline of the connection's tables and views (<see cref="CatalogOutline"/>). Row 0 is the
/// filter, with the count at its right; the outline (<see cref="OutlineArea"/>) fills the rows below.
/// </summary>
/// <remarks>
/// <para>
/// The listing loads when the tab is made. An object's details load when it is opened: after every change of the outline, the objects that
/// are open and have no details yet are read in one load; objects opened while a load runs are read in the next one. Every load runs with the
/// view's token and its generation (<see cref="_generation"/>, which Alt+R moves on). A result is applied on the UI thread only while the view
/// is not shut down and its generation is the current one; a cancelled load is silent.
/// </para>
/// <para>
/// The cursor is a line index. Each change of the outline keeps the cursor on the same thing: it is anchored to its object and its offset from
/// the object's line, and found again after the change. The filter's change puts the cursor on the first line.
/// </para>
/// </remarks>
internal sealed partial class TablesAndViewsView : BuiltInTabView
{
    /// <summary>The label before the filter.</summary>
    private const string FilterLabel = "Filter: ";

    /// <summary>The lines the wheel scrolls by.</summary>
    internal const int WheelLines = 3;

    /// <summary>The columns a Ctrl+Left, Ctrl+Right or Shift+wheel scroll moves by.</summary>
    internal const int HorizontalStep = 8;

    /// <summary>The dim text: the counts, the cap note and the secondary text of the outline.</summary>
    internal static readonly Color DimText = new(0x80, 0x80, 0x80);

    private static readonly IReadOnlyList<PaletteCommand> Commands =
    [
        new PaletteCommand("Create table…", InsertKeys.Entry, "Ctrl+;"),
        new PaletteCommand("Expand all", Key.CursorRight.WithShift, "⇧→"),
        new PaletteCommand("Copy line", Key.C.WithCtrl, "^C"),
        new PaletteCommand("Refresh", Key.R.WithAlt, "Alt+R"),
        new PaletteCommand("Statement…", Key.S.WithAlt, "Alt+S"),
        new PaletteCommand("Filter", Key.Tab, "Tab"),
        new PaletteCommand("Scroll left", Key.CursorLeft.WithCtrl, "^←"),
        new PaletteCommand("Scroll right", Key.CursorRight.WithCtrl, "^→"),
        new PaletteCommand("Find", Key.F.WithCtrl, "^F"),
        new PaletteCommand("Find next", Key.F3, "F3"),
        new PaletteCommand("Find previous", Key.F3.WithShift, "Shift+F3"),
    ];

    private static readonly PaletteCommand ColumnSearchCommand = new("Column search", Key.C.WithAlt, "Alt+C");
    private static readonly IReadOnlyList<PaletteCommand> CommandsWithColumnSearch = [.. Commands, ColumnSearchCommand];

    private readonly IApplication _app;
    private readonly ConnectionTab _connection;
    private readonly ICatalogLoader _catalog;
    private readonly Action<string> _copy;
    private readonly Action<string> _showMessage;
    private readonly Action<string, string> _openQuery;
    private readonly Action<TableDraft>? _openDraft;
    private readonly CatalogOutline _outline;
    private readonly bool _definitionsOnly;
    private readonly Label _label;
    private readonly FilterField _filter;
    private readonly OutlineArea _area;

    // The token of the loads. Shutdown cancels it; Alt+R replaces it, cancelling the loads of the old one.
    private CancellationTokenSource _cancel = new();

    // The generation of the loads: Alt+R moves it on, so that the results of the loads before it are dropped.
    private int _generation;

    // Whether a details load runs. Only one runs at a time, and the next one starts when it ends.
    private bool _detailsRunning;
    private bool _shutdown;

    // The cursor line, the first line shown and the first column shown.
    private int _cursor;
    private int _top;
    private int _left;

    /// <summary>Creates the view and starts the listing load. The filter has the focus.</summary>
    /// <param name="context">The application, the connection tab, the catalog loader and the window's copy and message.</param>
    /// <param name="definitionsOnly">Show only objects requested from the editor, without the catalog filter.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <c>null</c>.</exception>
    public TablesAndViewsView(BuiltInTabContext context, bool definitionsOnly = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        _definitionsOnly = definitionsOnly;
        _app = context.App;
        _connection = context.Connection;
        _catalog = context.Catalog;
        _copy = context.Copy;
        _showMessage = context.ShowMessage;
        _openQuery = context.OpenQuery;
        _openDraft = context.OpenDraft;
        _outline = new CatalogOutline(_catalog.CapabilitiesOf(_connection.Spec));

        _label = new Label { X = 0, Y = 0, Text = FilterLabel };
        _filter = new FilterField(OnFilterKey) { X = FilterLabel.Length, Y = 0, Width = Dim.Fill(), Height = 1 };
        _area = new OutlineArea(this) { X = 0, Y = definitionsOnly ? 0 : 1, Width = Dim.Fill(), Height = Dim.Fill() };
        _filter.ValueChanged += (_, _) => OnFilterTextChanged();
        Add(_label, _filter, _area);
        InitSearch();

        if (definitionsOnly)
        {
            _label.Visible = _filter.Visible = false;
            _outline.SetListing(new CatalogListing([], false));
            return;
        }
        _outline.SetListingLoading();
        StartListing(announce: false);
    }

    // A query keeps its own ordered subset. Use the same expansion, detail loader,
    // cursor anchoring and outline as the full catalog, without listing the database again.
    internal void ShowDefinition(CatalogObject item)
    {
        Change(() =>
        {
            var listing = _outline.Listing!;
            if (!listing.Objects.Any(existing => existing.Ref == item.Ref))
                _outline.SetListing(new CatalogListing([.. listing.Objects, item], false));
            _outline.Expand(item.Ref);
            _outline.Expand(item.Ref, CatalogSection.Columns);
        });
        _top = _cursor = _outline.LineOf(item.Ref);
        _left = 0;
        _area.SetNeedsDraw();
    }

    /// <inheritdoc/>
    public override Hint? Hints => _definitionsOnly ? CommonHints : KeyHints.Join(KeyHints.Bound(InsertKeys.Entry, "^; Create"), CommonHints);

    private static Hint CommonHints => KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Open"),
        KeyHints.Bound(Key.F.WithCtrl, "^F Find"),
        KeyHints.Bound(Key.CursorRight, "←→ Fold"),
        KeyHints.Bound(Key.C.WithCtrl, "^C Copy"),
        KeyHints.Bound(Key.R.WithAlt, "Alt+R Refresh"),
        KeyHints.Bound(Key.S.WithAlt, "Alt+S Statement"));

    /// <inheritdoc/>
    public override IReadOnlyList<PaletteCommand> PaletteCommands =>
        _definitionsOnly ? Commands.Where(command => command.Key != Key.Tab && command.Key != InsertKeys.Entry).ToArray() :
        _outline.Capabilities.HasFlag(CatalogCapabilities.ColumnSearch) ? CommandsWithColumnSearch : Commands;

    /// <summary>The line the cursor is on, for the tests and the outline's drawing.</summary>
    internal int CursorLine => _cursor;

    /// <summary>The first line shown, for the tests and the outline's drawing.</summary>
    internal int FirstLine => _top;

    /// <summary>The filter field, for the tests.</summary>
    internal TextField FilterBox => _filter;

    /// <summary>The outline, for the tests.</summary>
    internal CatalogOutline Outline => _outline;

    /// <summary>Loads the listing again (Alt+R): the loads in progress are cancelled, the details are dropped, and the counts are shown when the listing arrives.</summary>
    public override void RefreshData()
    {
        if (_shutdown)
        {
            return;
        }

        _cancel.Cancel();
        _cancel = new CancellationTokenSource();
        _generation++;
        _detailsRunning = false;
        _pending = null;

        // In column mode the search runs again once the listing has loaded (see ListingLoaded).
        StopColumnSearch();
        if (_definitionsOnly)
        {
            var listing = _outline.Listing!;
            Change(() =>
            {
                _outline.Reset();
                _outline.SetListing(listing);
            });
            return;
        }
        Change(_outline.Reset);
        StartListing(announce: true);
    }

    /// <summary>Cancels the loads, closes the statement menu, and cancels the column search and removes its pause. A late result is dropped, so nothing changes after the tab closes.</summary>
    public override void Shutdown()
    {
        if (_shutdown)
        {
            return;
        }

        _shutdown = true;
        _cancel.Cancel();
        _pending = null;
        StopColumnSearch();
    }

    /// <inheritdoc/>
    protected override void OnHasFocusChanged(bool newHasFocus, View? previousFocusedView, View? focusedView)
    {
        base.OnHasFocusChanged(newHasFocus, previousFocusedView, focusedView);

        // The window gives the view the focus when it shows the tab; the filter takes it, as it does when the tab opens.
        if (newHasFocus && !_filter.HasFocus && !_area.HasFocus)
        {
            if (_definitionsOnly) _area.SetFocus();
            else _filter.SetFocus();
        }
    }

    // The listing's load: its result is applied when it arrives, and announced (the counts or the cap) only when the load is a refresh.
    private void StartListing(bool announce)
    {
        int generation = _generation;
        Task<CatalogListing> task = _catalog.ListObjectsAsync(_connection.Spec, _cancel.Token);
        _ = task.ContinueWith(
            done => _app.Invoke(() => ListingLoaded(generation, announce, done)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // The listing's result, on the UI thread.
    private void ListingLoaded(int generation, bool announce, Task<CatalogListing> done)
    {
        if (_shutdown || generation != _generation || done.IsCanceled)
        {
            return;
        }

        if (done.IsFaulted)
        {
            string message = FailureMessage(done.Exception!);
            Change(() => _outline.SetListingFailed(message));
            return;
        }

        CatalogListing listing = done.Result;
        Change(() => _outline.SetListing(listing));
        if (announce)
        {
            Announce(listing);
        }

        if (_columnMode)
        {
            StartColumnSearch();
        }
    }

    // The message after a refresh: the counts of tables and views, or the cap when the listing stopped at it.
    private void Announce(CatalogListing listing)
    {
        string prefix = $"Tables and views of {_connection.Title}: ";
        if (listing.Capped)
        {
            _showMessage(prefix + _outline.CappedText + ".");
            return;
        }

        int tables = listing.Objects.Count(obj => obj.Kind is CatalogObjectKind.Table or CatalogObjectKind.PartitionedTable or CatalogObjectKind.ForeignTable);
        int views = listing.Objects.Count(obj => obj.Kind is CatalogObjectKind.View or CatalogObjectKind.MaterializedView);
        _showMessage($"{prefix}{Plural(tables, "table", "tables")}, {Plural(views, "view", "views")}");
    }

    // Starts the details load of the open objects that have none, when none runs and the listing is loaded. The objects are marked loading
    // first, so that they show it.
    private void PumpDetails()
    {
        if (_shutdown || _detailsRunning || _outline.ListingState != ListingState.Loaded)
        {
            return;
        }

        IReadOnlyList<CatalogObjectRef> wanted = _outline.WantedDetails;
        if (wanted.Count == 0)
        {
            return;
        }

        Mutate(() =>
        {
            foreach (CatalogObjectRef obj in wanted)
            {
                _outline.SetDetailsLoading(obj);
            }
        });

        _detailsRunning = true;
        int generation = _generation;
        Task<IReadOnlyDictionary<CatalogObjectRef, CatalogDetails>> task = _catalog.LoadDetailsAsync(_connection.Spec, wanted, _cancel.Token);
        _ = task.ContinueWith(
            done => _app.Invoke(() => DetailsLoaded(generation, wanted, done)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // A details load's result, on the UI thread: each object asked for gets its details, is absent, or fails; the next load starts if more are wanted.
    private void DetailsLoaded(
        int generation,
        IReadOnlyList<CatalogObjectRef> asked,
        Task<IReadOnlyDictionary<CatalogObjectRef, CatalogDetails>> done)
    {
        if (_shutdown || generation != _generation || done.IsCanceled)
        {
            return;
        }

        _detailsRunning = false;
        if (done.IsFaulted)
        {
            string message = FailureMessage(done.Exception!);
            Change(() =>
            {
                foreach (CatalogObjectRef obj in asked)
                {
                    _outline.SetDetailsFailed(obj, message);
                }
            });
            CompletePending();
            return;
        }

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> found = done.Result;
        Change(() =>
        {
            foreach (CatalogObjectRef obj in asked)
            {
                if (found.TryGetValue(obj, out CatalogDetails? details))
                {
                    _outline.SetDetails(details);
                }
                else
                {
                    _outline.SetDetailsAbsent(obj);
                }
            }
        });
        CompletePending();
    }

    // The text of a failed load: a DbxException's message, or the type of any other exception, as the schema's messages say.
    private static string FailureMessage(AggregateException exception)
    {
        Exception error = exception.InnerException ?? exception;
        return error is DbxException failure ? failure.Message : $"unexpected error: {error.GetType().Name}";
    }

    private static string Plural(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{count} {many}";

    /// <summary>The lines of the outline for the outline's width, so that the object lines fit the view.</summary>
    internal IReadOnlyList<OutlineLine> Lines() => _outline.Lines(_area.Viewport.Width);

    // The rows of the outline that are shown: the view's rows less the filter's row and the search bar's row while it is open. At least one, so
    // that the cursor's line is kept in view before the view is laid out. Computed here, not read from the outline's viewport, because the bar's
    // row is taken as soon as the search opens, before the next layout.
    private int ViewHeight => Math.Max(1, Viewport.Height - (_definitionsOnly ? 0 : 1) - (_searchOpen ? 1 : 0));

    /// <summary>The first column shown, kept within the widest visible line; the drawing asks for it.</summary>
    internal int ClampedLeft()
    {
        _left = Math.Clamp(_left, 0, MaxLeft());
        return _left;
    }

    // The most the view can scroll sideways: the widest visible line less the view's width.
    private int MaxLeft()
    {
        IReadOnlyList<OutlineLine> lines = Lines();
        int widest = 0;
        for (int i = _top; i < Math.Min(lines.Count, _top + ViewHeight); i++)
        {
            widest = Math.Max(widest, lines[i].Width);
        }

        return Math.Max(0, widest - _area.Viewport.Width);
    }

    // Applies a change of the outline, keeping the cursor on the same thing (or on the first line when first is set, as a filter change does),
    // then keeps the cursor in view, shows the new count and starts the details that are wanted.
    private void Change(Action change, bool first = false)
    {
        (CatalogObjectRef? Object, int Offset) anchor = Anchor();
        _currentMatch = -1;
        change();
        if (first)
        {
            _cursor = 0;
            _top = 0;
        }
        else
        {
            Restore(anchor);
        }

        EnsureCursorVisible();
        UpdateFilterWidth();
        _area.SetNeedsDraw();
        PumpDetails();
    }

    // Applies a change of the outline that keeps the cursor where it is, and starts nothing: used by the loads' own state changes, which
    // start the next load themselves.
    private void Mutate(Action change)
    {
        (CatalogObjectRef? Object, int Offset) anchor = Anchor();
        _currentMatch = -1;
        change();
        Restore(anchor);
        UpdateFilterWidth();
        _area.SetNeedsDraw();
    }

    // The cursor's object and its offset from the object's line. A line with no object (a listing status) anchors to nothing.
    private (CatalogObjectRef? Object, int Offset) Anchor()
    {
        IReadOnlyList<OutlineLine> lines = Lines();
        if (_cursor < 0 || _cursor >= lines.Count || lines[_cursor].Object is not { } obj)
        {
            return (null, 0);
        }

        int start = _outline.LineOf(obj);
        return (obj, start < 0 ? 0 : _cursor - start);
    }

    // Finds the anchored line again: the object's line plus the offset, clamped to the object's lines; line 0 when the object is not visible.
    private void Restore((CatalogObjectRef? Object, int Offset) anchor)
    {
        IReadOnlyList<OutlineLine> lines = Lines();
        if (anchor.Object is not { } obj)
        {
            _cursor = Math.Clamp(_cursor, 0, lines.Count - 1);
            return;
        }

        int start = _outline.LineOf(obj);
        if (start < 0)
        {
            _cursor = 0;
            return;
        }

        int end = start + 1;
        while (end < lines.Count && lines[end].Object == obj)
        {
            end++;
        }

        _cursor = start + Math.Clamp(anchor.Offset, 0, end - start - 1);
    }

    // Keeps the cursor's line in view: the first line shown moves to it when it is above or below the view.
    private void EnsureCursorVisible()
    {
        int count = Lines().Count;
        int height = ViewHeight;
        _top = Math.Clamp(_top, 0, Math.Max(0, count - height));
        if (_cursor < _top)
        {
            _top = _cursor;
        }
        else if (_cursor >= _top + height)
        {
            _top = _cursor - height + 1;
        }
    }

    // The count at the right of the filter row, and the filter's width that leaves it room.
    private void UpdateFilterWidth()
    {
        int reserve = CountWidth();
        _filter.Width = Dim.Fill(reserve == 0 ? 0 : reserve + 2);
    }

    // The width of the count text and its cap note, with the gap between them. Zero when there is no count.
    private int CountWidth()
    {
        if (_outline.CountText.Length == 0)
        {
            return 0;
        }

        return TextWidth.Columns(_outline.CountText) + (_outline.CappedText is { } capped ? 2 + TextWidth.Columns(capped) : 0);
    }

    /// <summary>
    /// Draws the count at the right of the filter row, and the cap note after it, dim. The filter covers the left of the row: its width leaves
    /// the count's room (see <see cref="UpdateFilterWidth"/>), so the view draws first and the filter over it.
    /// </summary>
    /// <param name="context">The draw context, which the view does not use.</param>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        string count = _outline.CountText;
        if (_definitionsOnly || width <= 0 || count.Length == 0)
        {
            return true;
        }

        string? capped = _outline.CappedText;
        int total = TextWidth.Columns(count) + (capped is null ? 0 : 2 + TextWidth.Columns(capped));
        int x = Math.Max(0, width - total);
        Attribute normal = GetAttributeForRole(VisualRole.Normal);
        Attribute dim = new(DimText, normal.Background);
        Move(x, 0);
        SetAttribute(normal);
        AddStr(TextWidth.Truncate(count, width - x));
        if (capped is not null)
        {
            SetAttribute(dim);
            AddStr(TextWidth.Truncate("  " + capped, Math.Max(0, width - x - TextWidth.Columns(count))));
        }

        return true;
    }

    // The keys of the filter: Enter, Down, PgDn and Tab go to the outline; Up, PgUp, Home and End move the outline's cursor without moving the
    // focus; Esc clears the text when it has some. Returns true for a key it handled.
    private bool OnFilterKey(Key key)
    {
        if (CreateTable(key) || OnColumnKey(key) || OnSearchKey(key) || OnStatementKey(key))
        {
            return true;
        }

        if (key == Key.Enter || key == Key.CursorDown || key == Key.PageDown || key == Key.Tab)
        {
            _ = _area.SetFocus();
            return true;
        }

        if (key == Key.CursorUp || key == Key.PageUp || key == Key.Home || key == Key.End)
        {
            return MoveCursor(key);
        }

        if (key == Key.Esc && _filter.Text.Length > 0)
        {
            _filter.Text = string.Empty;
            return true;
        }

        return false;
    }

    /// <summary>
    /// The keys of the outline, whichever of its parts has the focus.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns><c>true</c> when the key is handled; a key that is declined goes to the window.</returns>
    internal bool OnOutlineKey(Key key)
    {
        if ((!_definitionsOnly && (CreateTable(key) || OnColumnKey(key))) || OnSearchKey(key) || OnStatementKey(key))
        {
            return true;
        }

        if (key == Key.Esc && _searchOpen)
        {
            CloseSearch();
            return true;
        }

        if (!_definitionsOnly && key == Key.Tab)
        {
            _ = _filter.SetFocus();
            return true;
        }

        if (key == Key.Enter)
        {
            Activate();
            return true;
        }

        if (key == Key.CursorRight.WithShift)
        {
            ExpandAll();
            return true;
        }

        if (key == Key.CursorRight)
        {
            Right();
            return true;
        }

        if (key == Key.CursorLeft)
        {
            Left();
            return true;
        }

        if (key == Key.CursorRight.WithCtrl)
        {
            ScrollLeft(HorizontalStep);
            return true;
        }

        if (key == Key.CursorLeft.WithCtrl)
        {
            ScrollLeft(-HorizontalStep);
            return true;
        }

        if (key == Key.C.WithCtrl)
        {
            CopyLine();
            return true;
        }

        // Up on the first line goes back to the filter.
        if (!_definitionsOnly && key == Key.CursorUp && _cursor == 0)
        {
            _ = _filter.SetFocus();
            return true;
        }

        if (MoveCursor(key))
        {
            return true;
        }

        // A printable key starts a filter: it is appended to the text, and the filter takes the focus. A field that takes the focus
        // selects its text, so the selection is cleared and the caret goes to the end, or the next key would replace the text.
        if (!_definitionsOnly && !key.IsCtrl && !key.IsAlt && key.AsRune.Value != 0 && !Rune.IsControl(key.AsRune))
        {
            _filter.Text += key.AsRune.ToString();
            _ = _filter.SetFocus();
            _filter.ClearAllSelection();
            _filter.InsertionPoint = GraphemeHelper.GetGraphemeCount(_filter.Text);
            return true;
        }

        return false;
    }

    internal IEnumerable<CatalogDetails> LoadedTables() =>
        (_outline.Listing?.Objects ?? []).Select(item => _outline.DetailsOf(item.Ref).Details).OfType<CatalogDetails>();

    private bool CreateTable(Key key)
    {
        if (InsertKeys.Read(key) != InsertKeys.Entry)
        {
            return false;
        }

        var lines = Lines();
        string schema = _cursor >= 0 && _cursor < lines.Count ? lines[_cursor].Object?.Schema ?? "" : "";
        _openDraft?.Invoke(new TableDraft(schema, "", []));

        return true;
    }

    // The cursor moves by the keys of navigation. Returns true for a key of navigation.
    private bool MoveCursor(Key key)
    {
        int count = Lines().Count;
        int height = ViewHeight;
        int target;
        if (key == Key.CursorUp)
        {
            target = _cursor - 1;
        }
        else if (key == Key.CursorDown)
        {
            target = _cursor + 1;
        }
        else if (key == Key.PageUp)
        {
            target = _cursor - height;
        }
        else if (key == Key.PageDown)
        {
            target = _cursor + height;
        }
        else if (key == Key.Home)
        {
            target = 0;
        }
        else if (key == Key.End)
        {
            target = count - 1;
        }
        else
        {
            return false;
        }

        _cursor = Math.Clamp(target, 0, count - 1);
        EnsureCursorVisible();
        _area.SetNeedsDraw();
        return true;
    }

    // Enter: a foldable line toggles; a table row opens its cells in the value viewer; a metadata line opens its full value.
    private void Activate()
    {
        IReadOnlyList<OutlineLine> lines = Lines();
        OutlineLine line = lines[_cursor];
        if (line.CanFold)
        {
            Toggle(line);
            return;
        }

        if (line.Kind == OutlineLineKind.TableRow && line.Cells is { } cells && line.Object is { } table && line.Section is { } section)
        {
            string title = OutlineFilter.Qualified(table) + " — " + section;
            ShowValue(title, string.Join('\n', cells.Select(cell => cell.Header + ": " + cell.Value)));
        }
        else if (line.Kind == OutlineLineKind.Metadata && line.Object is { } obj)
        {
            // The metadata lines follow the object's line in the stored order; the line's place among them is its entry.
            int ordinal = 0;
            for (int i = _cursor - 1; i >= 0 && lines[i].Kind == OutlineLineKind.Metadata && lines[i].Object == obj; i--)
            {
                ordinal++;
            }

            if (_outline.DetailsOf(obj).Details is { } details && ordinal < details.Metadata.Count)
            {
                ShowValue(details.Metadata[ordinal].Key, details.Metadata[ordinal].Value);
            }
        }
    }

    // Opens or closes a foldable line: an object, or a section of an object.
    private void Toggle(OutlineLine line)
    {
        if (line.Object is not { } obj)
        {
            return;
        }

        if (line.Kind == OutlineLineKind.Object)
        {
            Change(() =>
            {
                if (line.Expanded)
                {
                    ForgetPendingOf(obj);
                    _outline.Collapse(obj);
                }
                else
                {
                    _outline.Expand(obj);
                }
            });
        }
        else if (line.Section is { } section)
        {
            Change(() =>
            {
                if (line.Expanded)
                {
                    _outline.Collapse(obj, section);
                }
                else
                {
                    _outline.Expand(obj, section);
                }
            });
        }
    }

    // Right: opens the object or the section of the cursor's line when it is folded. An object whose details failed is opened again, which
    // retries its details.
    private void Right()
    {
        OutlineLine line = Lines()[_cursor];
        if (line.Object is not { } obj)
        {
            return;
        }

        Change(() =>
        {
            if (line.Kind == OutlineLineKind.Object || _outline.DetailsOf(obj).State == DetailsState.Failed)
            {
                _outline.Expand(obj);
            }
            else if (line.CanFold && line.Section is { } section)
            {
                _outline.Expand(obj, section);
            }
        });
    }

    // Left: closes the cursor's line when it is an open foldable line; otherwise the cursor moves to the line's parent.
    private void Left()
    {
        IReadOnlyList<OutlineLine> lines = Lines();
        OutlineLine line = lines[_cursor];
        if (line.CanFold && line.Expanded)
        {
            Toggle(line);
            return;
        }

        if (line.Object is not { } obj || line.Kind == OutlineLineKind.Object)
        {
            return;
        }

        // Depth 1 (metadata, sections, object messages) belongs to the object's line; depth 2 (a table's rows, a definition's lines) to its section.
        int parent = line.Depth <= 1 ? _outline.LineOf(obj) : SectionLineOf(lines, obj, line.Section);
        if (parent < 0)
        {
            return;
        }

        _cursor = parent;
        EnsureCursorVisible();
        _area.SetNeedsDraw();
    }

    // The line of an object's section, before the cursor; -1 when there is none.
    private int SectionLineOf(IReadOnlyList<OutlineLine> lines, CatalogObjectRef obj, CatalogSection? section)
    {
        for (int i = _cursor - 1; i >= 0; i--)
        {
            if (lines[i].Kind == OutlineLineKind.Section && lines[i].Object == obj && lines[i].Section == section)
            {
                return i;
            }
        }

        return -1;
    }

    // Shift+Right: the cursor's object opens with all its sections.
    private void ExpandAll()
    {
        if (Lines()[_cursor].Object is { } obj)
        {
            Change(() => _outline.ExpandAll(obj));
        }
    }

    // Ctrl+C: a table row copies its cells, tab-separated; any other line copies its text, trimmed.
    private void CopyLine()
    {
        OutlineLine line = Lines()[_cursor];
        string text = line.Cells is { } cells
            ? string.Join('\t', cells.Select(cell => cell.Value))
            : string.Concat(line.Spans.Select(span => span.Text)).Trim();
        _copy(text);
    }

    /// <summary>Scrolls sideways by the columns, not past the start or the widest visible line.</summary>
    /// <param name="columns">The columns to move by; negative to the left.</param>
    internal void ScrollLeft(int columns)
    {
        _left = Math.Clamp(_left + columns, 0, MaxLeft());
        _area.SetNeedsDraw();
    }

    // The wheel: the first line moves by the lines, and the cursor moves only when it leaves the view.
    private void Wheel(int lines)
    {
        int count = Lines().Count;
        int height = ViewHeight;
        _top = Math.Clamp(_top + lines, 0, Math.Max(0, count - height));
        if (_cursor < _top)
        {
            _cursor = _top;
        }
        else if (_cursor >= _top + height)
        {
            _cursor = Math.Min(count - 1, _top + height - 1);
        }

        _area.SetNeedsDraw();
    }

    /// <summary>
    /// The mouse on the outline: the wheel scrolls (Shift+wheel sideways); a click moves the cursor, and on a fold glyph opens or closes the
    /// line; a double click opens or closes a foldable line. A right click opens the table statement menu.
    /// </summary>
    /// <param name="mouse">The mouse event.</param>
    /// <returns><c>true</c> when the event is handled.</returns>
    internal bool OnOutlineMouse(Mouse mouse)
    {
        if (mouse.Flags.HasFlag(MouseFlags.WheeledUp) || mouse.Flags.HasFlag(MouseFlags.WheeledDown))
        {
            int sign = mouse.Flags.HasFlag(MouseFlags.WheeledUp) ? -1 : 1;
            if (mouse.Flags.HasFlag(MouseFlags.Shift))
            {
                ScrollLeft(sign * HorizontalStep);
            }
            else
            {
                Wheel(sign * WheelLines);
            }

            return true;
        }

        if (mouse.Position is not { } point || point.Y < 0 || point.Y >= _area.Viewport.Height)
        {
            return false;
        }

        IReadOnlyList<OutlineLine> lines = Lines();
        int row = _top + point.Y;
        if (row >= lines.Count)
        {
            return false;
        }

        OutlineLine line = lines[row];
        if (mouse.Flags.HasFlag(MouseFlags.RightButtonClicked))
        {
            Statement(row, tablesOnly: true);
            return true;
        }

        bool onGlyph = OnFoldGlyph(line, point.X);
        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked))
        {
            _cursor = row;
            _ = _area.SetFocus();

            // The glyph's single click has opened or closed the line already.
            if (line.CanFold && !onGlyph)
            {
                Toggle(line);
            }

            return true;
        }

        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
        {
            _cursor = row;
            EnsureCursorVisible();
            _ = _area.SetFocus();
            if (line.CanFold && onGlyph)
            {
                Toggle(line);
            }
            else
            {
                _area.SetNeedsDraw();
            }

            return true;
        }

        return false;
    }

    // Whether a column is on the fold glyph of a line: the two columns of the glyph, after the line's indent.
    private static bool OnFoldGlyph(OutlineLine line, int column)
    {
        int indent = 0;
        foreach (OutlineSpan span in line.Spans)
        {
            if (span.Role == OutlineRole.Fold)
            {
                break;
            }

            indent += TextWidth.Columns(span.Text);
        }

        return column >= indent && column < indent + 2;
    }

    // Shows the full text in the value viewer, modal, and returns when it closes.
    private void ShowValue(string title, string text)
    {
        using var dialog = new ValueDialog(_app, title, text, _copy);
        _app.Run(dialog);
    }

    // The focus of the filter field: its keys go to the view first (see OnFilterKey).
    private sealed class FilterField(Func<Key, bool> onKey) : TextField
    {
        protected override bool OnKeyDown(Key key) => onKey(key) || base.OnKeyDown(key);
    }
}
