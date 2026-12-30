using Cleanup.Core;
using Cleanup.Core.Scan;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cleanup.Tui;

/// <summary>What the tab shows: a check that runs, the list, a deletion that runs, or one message that fills the tab.</summary>
public abstract record CleanupState;

/// <summary>A check runs. The categories found so far are listed, and the header says how many of the categories have finished.</summary>
/// <param name="Finished">The categories that have finished.</param>
/// <param name="Total">The categories of the check.</param>
public sealed record CheckingState(int Finished, int Total) : CleanupState;

/// <summary>The list is shown, and nothing runs.</summary>
public sealed record ReadyState : CleanupState;

/// <summary>A deletion runs. The list cannot be changed, and the header says how many items are done.</summary>
/// <param name="Done">The items deleted or left so far.</param>
/// <param name="Total">The items to delete.</param>
public sealed record DeletingState(int Done, int Total) : CleanupState;

/// <summary>One message fills the tab in place of the list: not supported here, a configuration that does not load.</summary>
/// <param name="Text">The message.</param>
public sealed record MessageState(string Text) : CleanupState;

/// <summary>
/// The process runs elevated and the user has not agreed to a cleanup with those rights: the notice and its button fill the tab, and nothing
/// was checked.
/// </summary>
/// <param name="Kind">The system, which names the rights.</param>
public sealed record NoticeState(PlatformKind Kind) : CleanupState;

/// <summary>Whether the user agreed to clean up with the rights of an administrator. The host keeps one, so that it is asked once.</summary>
public sealed class ElevationConsent
{
    public bool Given { get; set; }
}

/// <summary>
/// The cleanup tab: a header, the column titles, the rows of the <see cref="CleanupModel"/>, the explanation of the cursor's row and the hints.
/// It draws the model and forwards the keys, the mouse and the palette to it. What it cannot do itself (showing a path, deleting, checking again, editing
/// the configuration, stopping) it raises as an event. The owner changes the model or the state and then calls <see cref="Update"/>, which
/// redraws the header and the explanation only when their text changed.
/// </summary>
/// <remarks>
/// <para>
/// <b>Rows.</b> Row 0 is the header, row 1 the column titles, and the rows follow down to the explanation, which is two
/// rows above the hints on the bottom row. The rows are drawn from the model's rows at the top of the view, so only the visible ones are drawn.
/// </para>
/// <para>
/// <b>Messages.</b> A message replaces the second row of the explanation until the next key, as the logvu's message line does.
/// </para>
/// </remarks>
public sealed partial class CleanupView : View
{
    /// <summary>The number of rows the wheel moves the view by, per event.</summary>
    internal const int WheelRows = 3;

    /// <summary>The row of the header, and the row of the column titles below it.</summary>
    internal const int HeaderRow = 0;

    /// <summary>The row of the column titles. The rows start below it.</summary>
    internal const int TitlesRow = 1;

    /// <summary>The first row of the list.</summary>
    internal const int FirstRow = 2;

    /// <summary>The width of a row's box: <c>[x]</c>.</summary>
    internal const int BoxWidth = 3;

    /// <summary>The column of a top row's mark, <c>▸</c> or <c>▾</c>.</summary>
    internal const int Mark = 4;

    /// <summary>The columns a row moves in by for each depth below the top.</summary>
    internal const int Indent = 4;

    /// <summary>The colour of a check that is more than an hour old, in the header.</summary>
    internal static readonly Color Warning = new(0xEB, 0xCB, 0x8B);

    /// <summary>The name of the command that shows the configs, in the palette of the tab and of its config editor.</summary>
    internal const string ConfigsCommand = "Cleanup configs…";

    private const string DeletingBusy = "Deleting is running. Esc stops it.";
    private const string CheckingBusy = "The check is running. Esc stops it.";

    private readonly CleanupModel _model;
    private readonly Func<DateTime> _utcNow;
    private readonly TimeZoneInfo _zone;
    private readonly Func<IReadOnlyList<DiskSpaceInfo>> _disks;
    private readonly FieldRow _explanationAbove = new(0, new DialogField("", ""));
    private readonly MessageLine _explanation = new();
    private readonly HintsLine _hints = new();
    private readonly Button _continue = new() { X = NoticeColumn, Visible = false };
    private CleanupState _state = new ReadyState();
    private int _top;
    private HeaderText _header = new(string.Empty, false, string.Empty, string.Empty);
    private (string First, string Second) _shownExplanation = (string.Empty, string.Empty);
    private string _shownHints = string.Empty;
    private object? _clock;

    /// <summary>Creates the tab over a model. It draws nothing until it is laid out.</summary>
    /// <param name="model">The model the tab shows.</param>
    /// <param name="utcNow">The clock, in UTC: the age of the check, and the stale warning, are measured against it.</param>
    /// <param name="zone">The time zone that times are shown in.</param>
    /// <param name="disks">The mounts with their free space, read when the header is made.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public CleanupView(CleanupModel model, Func<DateTime> utcNow, TimeZoneInfo zone, Func<IReadOnlyList<DiskSpaceInfo>> disks)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _utcNow = utcNow ?? throw new ArgumentNullException(nameof(utcNow));
        _zone = zone ?? throw new ArgumentNullException(nameof(zone));
        _disks = disks ?? throw new ArgumentNullException(nameof(disks));
        CanFocus = true;
        ShowMenu = (anchor, groups) => CommandPalette.ShowContext(RequireApp(), anchor, groups);
        ShowPalette = commands => CommandPalette.Show(RequireApp(), commands);

        _explanationAbove.Y = Pos.AnchorEnd(3);
        _explanationAbove.Width = Dim.Fill();
        _explanationAbove.Height = 1;
        _explanation.Y = Pos.AnchorEnd(2);
        _explanation.Width = Dim.Fill();
        _explanation.Height = 1;
        _hints.Y = Pos.AnchorEnd(1);
        _hints.Width = Dim.Fill();
        _hints.Height = 1;
        Add(_explanationAbove);
        Add(_explanation);
        Add(_hints);
        _continue.Y = Pos.Func(_ => FirstRow + NoticeLines().Count + 1);
        _continue.Accepting += (_, e) =>
        {
            e.Handled = true;
            ContinueRequested?.Invoke();
        };
        Add(_continue);
        Update();
    }

    /// <summary>The model the tab shows.</summary>
    public CleanupModel Model => _model;

    /// <summary>What the tab shows now.</summary>
    public CleanupState State => _state;

    /// <summary>Raised by Enter, or a click on an item's path, with the path that is shown in a browser tab.</summary>
    public event Action<string>? ShowRequested;

    /// <summary>Raised by Del, when the tab is ready. The owner asks the question, and deletes what the user chose.</summary>
    public event Action? DeleteRequested;

    /// <summary>Raised by F5, when the tab is ready. The owner checks again; the ticks stay.</summary>
    public event Action? CheckRequested;

    /// <summary>Raised by F4. The owner opens the configuration in the tab.</summary>
    public event Action? ConfigRequested;

    /// <summary>Raised by Ctrl+O. The owner shows the configs to choose from.</summary>
    public event Action? ConfigsRequested;

    /// <summary>Raised by the button of the notice, and by Enter or Space while it is shown. The owner starts the check.</summary>
    public event Action? ContinueRequested;

    /// <summary>The button of the notice. For the tests.</summary>
    internal Button ContinueButton => _continue;

    /// <summary>Raised by Esc while a check or a deletion runs. The owner stops it.</summary>
    public event Action? StopRequested;

    /// <summary>Shows the context menu at a screen rectangle. Tests replace it, so that no dialog is left open.</summary>
    internal Action<System.Drawing.Rectangle, IReadOnlyList<PaletteCommand>[]> ShowMenu { get; set; }

    /// <summary>Shows the command palette. Tests replace it, so that no dialog is left open.</summary>
    internal Action<IReadOnlyList<PaletteCommand>> ShowPalette { get; set; }

    /// <summary>Sets what the tab shows. Call <see cref="Update"/> afterwards.</summary>
    /// <param name="state">The state.</param>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <c>null</c>.</exception>
    public void SetState(CleanupState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
        var notice = state as NoticeState;
        if (_continue.Visible != (notice != null))
        {
            bool focused = HasFocus;
            if (notice != null) _continue.Text = CleanupTexts.ContinueButton(notice.Kind);
            _continue.Visible = notice != null;
            if (focused) (notice != null ? _continue : (View)this).SetFocus();
            SetNeedsLayout();
        }

        SetNeedsDraw(); // one message may follow another, and the header is empty in both
        Update();
    }

    /// <summary>
    /// Shows a message on the message line, in place of the explanation, until the next key. A message is about what the key was for, so it is
    /// cleared by the next key whatever that key does.
    /// </summary>
    /// <param name="text">The message.</param>
    /// <param name="error">Whether the message reports an error.</param>
    public void ShowMessage(string text, bool error = false) => _explanation.ShowMessage(text, error);

    /// <summary>
    /// Makes the header and the explanation match the model and the state. The header is redrawn only when its text changed, so that an idle
    /// tab does not redraw. Also keeps the cursor's row in view.
    /// </summary>
    public void Update()
    {
        HeaderText header = MakeHeader();
        if (!header.Equals(_header))
        {
            _header = header;
            SetNeedsDraw();
        }

        (string First, string Second) explanation = Explanation();
        if (explanation != _shownExplanation)
        {
            _shownExplanation = explanation;
            var kind = CursorRow?.Key.Kind switch
            {
                CleanupRowKind.Directory => FieldKind.Folder,
                CleanupRowKind.Refused or CleanupRowKind.Item or CleanupRowKind.MissingPath => FieldKind.File,
                _ => FieldKind.Text,
            };
            _explanationAbove.Field = new DialogField("", explanation.First, kind);
            _explanation.SetStatus(explanation.Second);
        }

        Hint hints = HintsFor(_state);
        if (hints.Text != _shownHints)
        {
            _shownHints = hints.Text;
            _hints.Show(hints, RightHints);
        }

        EnsureCursorVisible();
    }

    /// <summary>
    /// Starts the clock that refreshes the header's age once a minute, while the tab is shown, and updates the header now. The owner calls
    /// <see cref="Deactivate"/> when the tab is hidden.
    /// </summary>
    public void Activate()
    {
        _clock ??= App?.AddTimeout(TimeSpan.FromMinutes(1), OnMinute);
        Update();
    }

    /// <summary>Stops the clock of <see cref="Activate"/>.</summary>
    public void Deactivate()
    {
        if (_clock is { } timer)
        {
            App?.RemoveTimeout(timer);
            _clock = null;
        }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Deactivate();
        }

        base.Dispose(disposing);
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key) => HandleKey(key) || base.OnKeyDown(key);

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse) => HandleMouse(mouse) || base.OnMouseEvent(mouse);

    /// <summary>Handles a key of the tab. Returns <c>false</c> for a key the tab does not bind, so it reaches the window.</summary>
    /// <param name="key">The key.</param>
    internal bool HandleKey(Key key)
    {
        _explanation.ClearMessage();
        if (key == CommandPalette.OpenKey)
        {
            ShowPalette(Commands());
            return true;
        }

        if (_state is NoticeState)
        {
            return HandleNoticeKey(key);
        }

        int count = _model.Rows.Count;
        int rows = VisibleRows;
        if (key == Key.CursorUp)
        {
            return MoveBy(-1);
        }

        if (key == Key.CursorDown)
        {
            return MoveBy(1);
        }

        if (key == Key.PageUp)
        {
            return MoveBy(-Math.Max(1, rows));
        }

        if (key == Key.PageDown)
        {
            return MoveBy(Math.Max(1, rows));
        }

        if (key == Key.Home)
        {
            _model.CursorTo(0);
            return Moved();
        }

        if (key == Key.End)
        {
            _model.CursorTo(count - 1);
            return Moved();
        }

        if (key == Key.CursorRight)
        {
            _model.Right(_model.CursorIndex);
            return Moved();
        }

        if (key == Key.CursorLeft)
        {
            _model.Left(_model.CursorIndex);
            return Moved();
        }

        if (key == Key.D0.WithAlt)
        {
            if (_model.CanExpandAll)
            {
                if (_model.IsAnyCollapsed)
                {
                    _model.ExpandAll();
                }
                else
                {
                    _model.CollapseAll();
                }
            }

            return Moved();
        }

        if (key == Key.Space)
        {
            return IsDeleting ? Busy(DeletingBusy) : TickCursor();
        }

        if (key == Key.Enter)
        {
            return ShowCursor();
        }

        if (key == Key.Delete)
        {
            if (IsDeleting || _state is CheckingState)
            {
                return Busy(IsDeleting ? DeletingBusy : CheckingBusy);
            }

            DeleteRequested?.Invoke();
            return true;
        }

        if (key == Key.F5)
        {
            if (IsDeleting || _state is CheckingState)
            {
                return Busy(IsDeleting ? DeletingBusy : CheckingBusy);
            }

            CheckRequested?.Invoke();
            return true;
        }

        if (key == Key.F4)
        {
            if (IsDeleting)
            {
                return Busy(DeletingBusy);
            }

            ConfigRequested?.Invoke();
            return true;
        }

        if (key == Key.O.WithCtrl)
        {
            ConfigsRequested?.Invoke();
            return true;
        }

        if (key == Key.Esc && (IsDeleting || _state is CheckingState))
        {
            StopRequested?.Invoke();
            return true;
        }

        return false;
    }

    // While the notice is shown the list's keys do nothing, and are taken so that they move nothing else either.
    private bool HandleNoticeKey(Key key)
    {
        if (key == Key.Enter || key == Key.Space)
        {
            ContinueRequested?.Invoke();
        }
        else if (key == Key.F4)
        {
            ConfigRequested?.Invoke();
        }
        else if (key == Key.O.WithCtrl)
        {
            ConfigsRequested?.Invoke();
        }
        else
        {
            return key == Key.CursorUp || key == Key.CursorDown || key == Key.CursorLeft || key == Key.CursorRight || key == Key.PageUp
                || key == Key.PageDown || key == Key.Home || key == Key.End || key == Key.D0.WithAlt || key == Key.Delete || key == Key.F5;
        }

        return true;
    }

    /// <summary>
    /// Handles a mouse event on the rows. The wheel moves the view by <see cref="WheelRows"/> rows. A click selects the row, and a click on its box
    /// ticks it, and a click on its mark expands or collapses it. A double-click shows the row, and the right button opens the menu of commands.
    /// </summary>
    /// <param name="mouse">The mouse event.</param>
    internal bool HandleMouse(Mouse mouse)
    {
        _model.CancelPendingCursor();
        if (_state is NoticeState)
        {
            if (!mouse.Flags.HasFlag(MouseFlags.RightButtonClicked)) return false;
            ShowMenu(new System.Drawing.Rectangle(mouse.ScreenPosition, new System.Drawing.Size(1, 1)), [Commands()]);
            return true;
        }

        if (mouse.Flags.HasFlag(MouseFlags.WheeledUp))
        {
            return ScrollBy(-WheelRows);
        }

        if (mouse.Flags.HasFlag(MouseFlags.WheeledDown))
        {
            return ScrollBy(WheelRows);
        }

        if (mouse.Position is not { } point || point.Y < FirstRow || point.Y >= FirstRow + VisibleRows)
        {
            return false;
        }

        int index = _top + point.Y - FirstRow;
        if (index >= _model.Rows.Count)
        {
            return true;
        }

        if (mouse.Flags.HasFlag(MouseFlags.RightButtonClicked))
        {
            _model.CursorTo(index);
            Moved();
            ShowMenu(new System.Drawing.Rectangle(mouse.ScreenPosition, new System.Drawing.Size(1, 1)), [Commands()]);
            return true;
        }

        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked))
        {
            _model.CursorTo(index);
            Moved();
            ShowCursor();
            return true;
        }

        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
        {
            return false;
        }

        SetFocus();
        _model.CursorTo(index);
        CleanupRow row = _model.Rows[index];
        if (point.X < BoxWidth && HasBox(row))
        {
            TickCursor(index);
        }
        else if (row.Expandable && point.X == MarkColumn(row.Depth, CleanupColumns.For(Viewport.Width)))
        {
            if (row.Expanded)
            {
                _model.Collapse(index);
            }
            else
            {
                _model.Expand(index);
            }
        }

        Moved();
        return true;
    }

    /// <summary>The commands of the tab, for the palette and the menu, in the order they are shown. Each one does what its key does.</summary>
    internal IReadOnlyList<PaletteCommand> Commands()
    {
        if (_state is NoticeState notice)
        {
            return
            [
                new PaletteCommand(CleanupTexts.ContinueButton(notice.Kind).Replace("_", ""), () => HandleKey(Key.Enter), "Enter"),
                new PaletteCommand("Edit config", () => HandleKey(Key.F4), "F4"),
                new PaletteCommand(ConfigsCommand, () => HandleKey(Key.O.WithCtrl), "^O"),
            ];
        }

        CleanupRow? row = CursorRow;
        bool ticked = row is not null && _model.BoxOf(row) == CleanupBox.On;
        bool collapsing = _model.IsAnyCollapsed;
        return
        [
            new PaletteCommand("Open folder", () => HandleKey(Key.Enter), "Enter"),
            new PaletteCommand(ticked ? "Untick" : "Tick", () => HandleKey(Key.Space), "Space"),
            new PaletteCommand("Expand", () => HandleKey(Key.CursorRight), "→"),
            new PaletteCommand("Collapse", () => HandleKey(Key.CursorLeft), "←"),
            new PaletteCommand(collapsing ? "Expand all" : "Collapse all", () => HandleKey(Key.D0.WithAlt), "Alt+0"),
            new PaletteCommand("Delete ticked items", () => HandleKey(Key.Delete), "Del"),
            new PaletteCommand("Check again", () => HandleKey(Key.F5), "F5"),
            new PaletteCommand("Edit config", () => HandleKey(Key.F4), "F4"),
            new PaletteCommand(ConfigsCommand, () => HandleKey(Key.O.WithCtrl), "^O"),
            new PaletteCommand("Stop", () => HandleKey(Key.Esc), "Esc"),
        ];
    }

    private bool IsDeleting => _state is DeletingState;

    private CleanupRow? CursorRow
    {
        get
        {
            int index = _model.CursorIndex;
            return index >= 0 ? _model.Rows[index] : null;
        }
    }

    // The number of rows the list shows: the rows between the titles and the explanation.
    internal int VisibleRows => Math.Max(0, Viewport.Height - FirstRow - 3);

    // Keep room for a name even in a deep tree on a narrow terminal.
    private static int MarkColumn(int depth, CleanupColumnLayout layout) =>
        Mark + Math.Min(Indent * depth, Math.Max(0, layout.NameWidth - 10));

    // Show a disabled box when a category, directory or item has no eligible targets.
    private static bool HasBox(CleanupRow row) =>
        row.Key.Kind is CleanupRowKind.Category or CleanupRowKind.KeptCategory or CleanupRowKind.Item or CleanupRowKind.Refused or CleanupRowKind.Directory;

    private bool Moved()
    {
        EnsureCursorVisible();
        SetNeedsDraw();
        Update();
        return true;
    }

    private bool MoveBy(int delta)
    {
        _model.MoveCursor(delta);
        return Moved();
    }

    // Enter shows the path of the cursor's row, when the row has one. The key is handled either way, so that it does nothing else.
    private bool ShowCursor()
    {
        if (CursorRow?.ShowPath is { } path)
        {
            ShowRequested?.Invoke(path);
        }

        return true;
    }

    private bool TickCursor() => TickCursor(_model.CursorIndex);

    private bool TickCursor(int index)
    {
        if (IsDeleting)
        {
            return Busy(DeletingBusy);
        }

        if (index < 0 || _model.BoxOf(_model.Rows[index]) == CleanupBox.None)
        {
            return true;
        }

        if (!_model.TickAt(index))
        {
            return false;
        }

        SetNeedsDraw();
        Update();
        return true;
    }

    // Says why a key does nothing, on the message line. The key is handled, so it does not reach the window.
    private bool Busy(string text)
    {
        _explanation.ShowMessage(text, error: false);
        return true;
    }

    // Scrolls the view by rows, and moves the cursor into the rows shown when it would be out of them.
    private bool ScrollBy(int delta)
    {
        int rows = VisibleRows;
        int last = Math.Max(0, _model.Rows.Count - Math.Max(1, rows));
        _top = Math.Clamp(_top + delta, 0, last);
        int index = _model.CursorIndex;
        if (rows > 0 && index >= 0)
        {
            if (index < _top)
            {
                _model.CursorTo(_top);
            }
            else if (index >= _top + rows)
            {
                _model.CursorTo(_top + rows - 1);
            }
        }

        SetNeedsDraw();
        Update();
        return true;
    }

    private void EnsureCursorVisible()
    {
        int rows = VisibleRows;
        int index = _model.CursorIndex;
        int last = Math.Max(0, _model.Rows.Count - Math.Max(1, rows));
        if (rows > 0 && index >= 0)
        {
            if (index < _top)
            {
                _top = index;
            }
            else if (index >= _top + rows)
            {
                _top = index - rows + 1;
            }
        }

        int clamped = Math.Clamp(_top, 0, last);
        if (clamped != _top)
        {
            _top = clamped;
            SetNeedsDraw();
        }
    }

    private bool OnMinute()
    {
        Update();
        return true;
    }

    private static Hint RightHints => KeyHints.Join(CommandPalette.Hint, KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit"));

    private static Hint HintsFor(CleanupState state) => state switch
    {
        CheckingState => KeyHints.Join(
            KeyHints.Bound(Key.Space, "Space Tick"),
            KeyHints.Bound(Key.CursorRight, "→ Open"),
            KeyHints.Bound(Key.Enter, "Enter Open folder"),
            KeyHints.Bound(Key.Esc, "Esc Stop")),
        DeletingState => KeyHints.Join(
            KeyHints.Bound(Key.CursorRight, "→ Open"),
            KeyHints.Bound(Key.Enter, "Enter Open folder"),
            KeyHints.Bound(Key.Esc, "Esc Stop")),
        MessageState => KeyHints.Join(
            KeyHints.Bound(Key.F5, "F5 Check"),
            KeyHints.Bound(Key.F4, "F4 Config"),
            KeyHints.Bound(Key.O.WithCtrl, "^O Configs")),
        NoticeState => KeyHints.Join(
            KeyHints.Bound(Key.Enter, "Enter Continue"),
            KeyHints.Bound(Key.F4, "F4 Config"),
            KeyHints.Bound(Key.O.WithCtrl, "^O Configs")),
        _ => KeyHints.Join(
            KeyHints.Bound(Key.Space, "Space Tick"),
            KeyHints.Bound(Key.CursorRight, "→ Open"),
            KeyHints.Bound(Key.Enter, "Enter Open folder"),
            KeyHints.Bound(Key.Delete, "Del Delete"),
            KeyHints.Bound(Key.F5, "F5 Check"),
            KeyHints.Bound(Key.F4, "F4 Config"),
            KeyHints.Bound(Key.O.WithCtrl, "^O Configs")),
    };

    private (string First, string Second) Explanation()
    {
        if (_state is MessageState or NoticeState || CursorRow is not { } row)
        {
            return (string.Empty, string.Empty);
        }

        return CleanupTexts.Explain(row);
    }

    private HeaderText MakeHeader()
    {
        if (_state is MessageState or NoticeState)
        {
            return new HeaderText(string.Empty, false, string.Empty, string.Empty);
        }

        DateTime now = _utcNow();
        string left = string.Empty;
        bool stale = false;
        switch (_state)
        {
            case CheckingState checking:
                left = CleanupTexts.Checking(checking.Finished, checking.Total);
                break;
            case DeletingState deleting:
                left = CleanupTexts.Deleting(deleting.Done, deleting.Total);
                break;
            default:
                if (_model.CheckedAtUtc is { } checkedAt)
                {
                    left = CleanupTexts.HeaderLeft(checkedAt, now, _zone);
                    stale = CleanupTexts.IsStale(checkedAt, now);
                }

                break;
        }

        (string full, string shortened) = SelectedText();
        return new HeaderText(left, stale, full, shortened);
    }

    // The selected part of the header, with the free space when the ticked items are on one drive: the full text, and the short one without the free part.
    private (string Full, string Short) SelectedText()
    {
        long selected = _model.TickedBytes;
        long all = _model.AllBytes;
        string shortened = CleanupTexts.HeaderRight(selected, all, null, _model.UnsafeTickedBytes, _model.UnsafeTickedCount);
        IReadOnlyDictionary<string, long> drives = _model.TickedBytesByDrive();
        if (drives.Count != 1)
        {
            return (shortened, shortened);
        }

        (string drive, long bytes) = drives.First();
        if (_disks().FirstOrDefault(mount => string.Equals(mount.Mount, drive, StringComparison.Ordinal)) is not { } free)
        {
            return (shortened, shortened);
        }

        string change = CleanupTexts.FreeChange(free.FreeBytes, free.FreeBytes + bytes);
        return (CleanupTexts.HeaderRight(selected, all, change, _model.UnsafeTickedBytes, _model.UnsafeTickedCount), shortened);
    }

    // The application the tab is in, for the menu and the palette, which are shown in it.
    private IApplication RequireApp() => App ?? throw new InvalidOperationException("The cleanup tab is not in an application.");

    /// <summary>The header's texts: the left part, whether it is stale, and the right part in full and without the free space.</summary>
    private sealed record HeaderText(string Left, bool Stale, string Right, string RightShort);
}
