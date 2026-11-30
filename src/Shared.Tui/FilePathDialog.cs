using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// Where the parts of a <see cref="FilePathDialog"/> go at a screen size: the dialog's width and height, the width of the label column, and whether
/// the rows scroll. The dialog is as wide as its widest row needs, up to the screen less a margin, and as tall as its rows and the hint row, up to
/// the screen less a margin; a list taller than that scrolls, and its dialog is one column wider for the scroll bar. Pure, so the sizes are tested
/// without a screen.
/// </summary>
/// <param name="DialogWidth">The dialog's width, borders and shadow included.</param>
/// <param name="DialogHeight">The dialog's height, borders and shadow included.</param>
/// <param name="HasScrollBar">True when the rows are taller than the dialog allows, so they scroll and show a vertical scroll bar.</param>
/// <param name="LabelWidth">The width of the label column, in columns. The path column is the rest of the row.</param>
internal sealed record FilePathDialogLayout(int DialogWidth, int DialogHeight, bool HasScrollBar, int LabelWidth)
{
    /// <summary>The title of the dialog.</summary>
    public const string Title = "File path";

    /// <summary>The hint row at the bottom of the dialog.</summary>
    public const string Hint = "Enter copy · Esc close";

    /// <summary>The columns the screen keeps free beside the dialog (two on each side).</summary>
    public const int ScreenMarginColumns = 4;

    /// <summary>The rows the screen keeps free above and below the dialog (one on each side).</summary>
    public const int ScreenMarginRows = 2;

    /// <summary>The rows the dialog takes beyond its content: the top and bottom borders, and the shadow row under the bottom border.</summary>
    public const int ChromeRows = 3;

    /// <summary>The columns the dialog takes beyond its content: the left and right borders, and the shadow column.</summary>
    public const int ChromeColumns = 3;

    /// <summary>The columns the scroll bar takes when the rows scroll.</summary>
    public const int ScrollBarColumns = 1;

    /// <summary>The columns between the label column and the path.</summary>
    public const int LabelGap = 2;

    // The title's columns beyond its text: the two columns before it and the two after (see BorderView's title position).
    private const int TitleChromeColumns = 4;

    /// <summary>The layout at a screen size, for the rows and their labels.</summary>
    /// <param name="entries">The rows.</param>
    /// <param name="screenWidth">The screen width in columns.</param>
    /// <param name="screenHeight">The screen height in rows.</param>
    public static FilePathDialogLayout Compute(IReadOnlyList<FilePathEntry> entries, int screenWidth, int screenHeight)
    {
        ArgumentNullException.ThrowIfNull(entries);

        int labelWidth = entries.Select(entry => TextWidth.Columns(entry.Label)).DefaultIfEmpty(0).Max();
        int pathWidth = entries.Select(entry => TextWidth.Columns(entry.Text)).DefaultIfEmpty(0).Max();
        int rowWidth = labelWidth + LabelGap + pathWidth;
        int neededWidth = Math.Max(rowWidth, Math.Max(TextWidth.Columns(Hint), TextWidth.Columns(Title) + TitleChromeColumns));

        int maxWidth = Math.Max(1, screenWidth - ScreenMarginColumns);
        int maxHeight = Math.Max(ChromeRows + 1, screenHeight - ScreenMarginRows);

        // The rows, then the hint row.
        int neededHeight = entries.Count + 1 + ChromeRows;
        bool scrolls = neededHeight > maxHeight;
        int height = scrolls ? maxHeight : neededHeight;
        int width = Math.Min(maxWidth, neededWidth + ChromeColumns + (scrolls ? ScrollBarColumns : 0));
        return new FilePathDialogLayout(width, height, scrolls, labelWidth);
    }

    /// <summary>
    /// The text cut to <paramref name="columns"/> columns with an ellipsis in the middle, so that both its start and its end stay visible: the
    /// start gets the extra column when the room is odd. Cut at grapheme boundaries. Text that fits is returned unchanged (control characters are
    /// shown as one column each, as <see cref="TextWidth.Clean"/> does).
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="columns">The columns it may take.</param>
    public static string CutMiddle(string text, int columns)
    {
        ArgumentNullException.ThrowIfNull(text);

        string shown = TextWidth.Clean(text);
        if (columns <= 0)
        {
            return string.Empty;
        }

        if (TextWidth.Columns(shown) <= columns)
        {
            return shown;
        }

        const string ellipsis = "…";
        int budget = columns - TextWidth.Columns(ellipsis);
        if (budget <= 0)
        {
            return ellipsis;
        }

        int headBudget = (budget + 1) / 2;
        int tailBudget = budget - headBudget;
        List<(int Offset, int Length, int Width)> graphemes = TextWidth.Graphemes(shown).ToList();

        int headEnd = 0;
        int headWidth = 0;
        foreach ((int offset, int length, int width) in graphemes)
        {
            if (headWidth + width > headBudget)
            {
                break;
            }

            headWidth += width;
            headEnd = offset + length;
        }

        int tailStart = shown.Length;
        int tailWidth = 0;
        for (int i = graphemes.Count - 1; i >= 0; i--)
        {
            (int offset, _, int width) = graphemes[i];
            if (offset < headEnd || tailWidth + width > tailBudget)
            {
                break;
            }

            tailWidth += width;
            tailStart = offset;
        }

        return shown[..headEnd] + ellipsis + shown[tailStart..];
    }
}

/// <summary>
/// The File path dialog: the paths of a file, one row each, with its label before it. Up and Down move the selection and Enter, or a click on a row,
/// returns that row's text, which the caller copies. Esc returns null. A path that does not fit is cut in the middle (see
/// <see cref="FilePathDialogLayout.CutMiddle"/>), and the rows scroll when they are taller than the screen allows. The hint row is at the bottom.
/// </summary>
public sealed class FilePathDialog : Dialog<string?>
{
    private readonly IApplication _app;
    private readonly RowsView _rows;

    private FilePathDialog(IApplication app, IReadOnlyList<FilePathEntry> entries, FilePathDialogLayout layout)
    {
        _app = app;
        Title = FilePathDialogLayout.Title;
        X = Pos.Center();
        Y = Pos.Center();
        Width = layout.DialogWidth;
        Height = layout.DialogHeight;

        _rows = new RowsView(entries, layout.LabelWidth, Accept)
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(1),
        };
        var hint = new Label
        {
            X = 0,
            Y = Pos.AnchorEnd(1),
            Width = Dim.Fill(),
            Height = 1,
            Text = FilePathDialogLayout.Hint,
        };
        Add(_rows, hint);
        _rows.SetFocus();
    }

    /// <summary>
    /// Shows the dialog and returns when it is closed: the text of the row that was chosen, or null when the dialog was cancelled with Esc.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="entries">The rows, in the order they are shown.</param>
    /// <exception cref="ArgumentNullException">A parameter is null.</exception>
    public static string? Ask(IApplication app, IReadOnlyList<FilePathEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(entries);

        FilePathDialogLayout layout = FilePathDialogLayout.Compute(entries, app.Screen.Width, app.Screen.Height);
        using var dialog = new FilePathDialog(app, entries, layout);
        app.Run(dialog);
        return dialog.Result;
    }

    /// <summary>Internal for the tests: the rows, so that their selection and scroll can be read.</summary>
    internal RowsView Rows => _rows;

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            Result = null;
            _app.RequestStop(this);
            return true;
        }

        return base.OnKeyDown(key);
    }

    // Returns the text of a row and closes the dialog.
    private void Accept(string text)
    {
        Result = text;
        _app.RequestStop(this);
    }

    /// <summary>
    /// The rows, drawn from the top of the view and scrolled to keep the selected one in view. The label column is padded to the widest label, and the
    /// path is cut in the middle to the rest of the row. The view takes the focus.
    /// </summary>
    internal sealed class RowsView : View
    {
        private readonly IReadOnlyList<FilePathEntry> _entries;
        private readonly int _labelWidth;
        private readonly Action<string> _accept;

        /// <summary>Creates the view over the rows.</summary>
        /// <param name="entries">The rows.</param>
        /// <param name="labelWidth">The width of the label column.</param>
        /// <param name="accept">Receives the text of the row that is chosen.</param>
        public RowsView(IReadOnlyList<FilePathEntry> entries, int labelWidth, Action<string> accept)
        {
            _entries = entries;
            _labelWidth = labelWidth;
            _accept = accept;
            CanFocus = true;
            ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar;
            SetContentSize(new System.Drawing.Size(1, entries.Count));
        }

        /// <summary>The index of the selected row.</summary>
        public int Selected { get; private set; }

        /// <summary>Up, Down, Page Up, Page Down, Home and End move the selection, and Enter chooses the selected row. Other keys are not taken here.</summary>
        /// <param name="key">The key.</param>
        /// <inheritdoc/>
        protected override bool OnKeyDown(Key key)
        {
            int page = Math.Max(1, Viewport.Height);
            if (key == Key.CursorUp)
            {
                Move(-1);
            }
            else if (key == Key.CursorDown)
            {
                Move(1);
            }
            else if (key == Key.PageUp)
            {
                Move(-page);
            }
            else if (key == Key.PageDown)
            {
                Move(page);
            }
            else if (key == Key.Home)
            {
                Move(-_entries.Count);
            }
            else if (key == Key.End)
            {
                Move(_entries.Count);
            }
            else if (key == Key.Enter)
            {
                Choose(Selected);
            }
            else
            {
                return base.OnKeyDown(key);
            }

            return true;
        }

        /// <summary>A click on a row selects it and chooses it. Clicks outside the rows are not taken.</summary>
        /// <param name="mouse">The mouse event. Its position is in the viewport's coordinates.</param>
        /// <inheritdoc/>
        protected override bool OnMouseEvent(Mouse mouse)
        {
            // The click only, not the release before it: the terminal sends both, and the click would reach the window after the dialog closed.
            if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked)
                || mouse.Position is not { } position
                || position.X < 0
                || position.X >= Viewport.Width)
            {
                return base.OnMouseEvent(mouse);
            }

            int index = Viewport.Y + position.Y;
            if (index < 0 || index >= _entries.Count)
            {
                return base.OnMouseEvent(mouse);
            }

            Selected = index;
            SetNeedsDraw();
            Choose(index);
            return true;
        }

        /// <inheritdoc/>
        protected override bool OnDrawingContent(DrawContext? context)
        {
            int width = Viewport.Width;
            int pathWidth = Math.Max(0, width - _labelWidth - FilePathDialogLayout.LabelGap);
            Attribute normal = GetAttributeForRole(VisualRole.Normal);
            Attribute selected = GetAttributeForRole(VisualRole.Focus);
            for (int row = 0; row < Viewport.Height; row++)
            {
                int index = Viewport.Y + row;
                SetAttribute(index == Selected ? selected : normal);
                Move(0, row);
                string line = index < _entries.Count
                    ? TextWidth.Fit(_entries[index].Label, _labelWidth) + new string(' ', FilePathDialogLayout.LabelGap)
                      + FilePathDialogLayout.CutMiddle(_entries[index].Text, pathWidth)
                    : string.Empty;
                AddStr(TextWidth.Fit(line, width));
            }

            return true;
        }

        // Moves the selection by a number of rows, kept inside the list, and scrolls it into view.
        private void Move(int delta)
        {
            if (_entries.Count == 0)
            {
                return;
            }

            Selected = Math.Clamp(Selected + delta, 0, _entries.Count - 1);
            EnsureVisible();
        }

        // Scrolls the rows so that the selected one is in the viewport, kept between the first row and the last row that can be at the top.
        private void EnsureVisible()
        {
            int height = Math.Max(1, Viewport.Height);
            int top = Viewport.Y;
            int y = Selected < top ? Selected : Selected >= top + height ? Selected - height + 1 : top;
            y = Math.Clamp(y, 0, Math.Max(0, _entries.Count - height));
            if (y != Viewport.Y)
            {
                Viewport = Viewport with { Y = y };
            }

            SetNeedsDraw();
        }

        private void Choose(int index)
        {
            if (index >= 0 && index < _entries.Count)
            {
                _accept(_entries[index].Text);
            }
        }
    }
}
