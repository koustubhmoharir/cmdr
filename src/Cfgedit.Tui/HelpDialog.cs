using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cfgedit.Tui;

/// <summary>
/// Where the parts of a <see cref="HelpDialog"/> go at a screen size: the dialog's width and height, whether the text scrolls, and the width the text
/// is wrapped to. The dialog is as wide as 80 columns or the screen, whichever is less, and as tall as its text, up to the screen. When the text is
/// taller than the screen allows, the dialog is as tall as the screen, the text scrolls and its lines are wrapped one column narrower, so the
/// vertical scroll bar takes that column. Pure: no Terminal.Gui types, so the sizes are tested without a screen.
/// </summary>
/// <param name="DialogWidth">The dialog's width, borders included.</param>
/// <param name="DialogHeight">The dialog's height, borders included.</param>
/// <param name="HasScrollBar">True when the text is taller than the dialog, so it scrolls and shows a vertical scroll bar.</param>
/// <param name="TextWidth">The width in columns the text is wrapped to (less the scroll bar's column when it scrolls).</param>
internal sealed record HelpDialogLayout(int DialogWidth, int DialogHeight, bool HasScrollBar, int TextWidth)
{
    /// <summary>The widest a help dialog is, in columns (it is narrower on a smaller screen).</summary>
    public const int MaxWidth = 80;

    /// <summary>
    /// The rows the dialog takes beyond its text: the top and bottom borders (see
    /// <see cref="ListRowsLayout.ChromeRows"/>).
    /// </summary>
    public const int ChromeRows = ListRowsLayout.ChromeRows;

    /// <summary>The columns the dialog takes beyond its text: the left and right borders (see <see cref="ListRowsLayout.ChromeColumns"/>).</summary>
    public const int ChromeColumns = ListRowsLayout.ChromeColumns;

    /// <summary>
    /// The layout at a screen size. <paramref name="linesAt"/> gives how many lines the text has when it is wrapped to a width: the text is wrapped to
    /// the dialog's inner width first, and only when that is taller than the screen allows is it wrapped one column narrower for the scroll bar.
    /// </summary>
    /// <param name="screenWidth">The screen width in columns.</param>
    /// <param name="screenHeight">The screen height in rows.</param>
    /// <param name="linesAt">The number of lines of the text wrapped to a width.</param>
    public static HelpDialogLayout Compute(int screenWidth, int screenHeight, Func<int, int> linesAt)
    {
        ArgumentNullException.ThrowIfNull(linesAt);
        int screenW = Math.Max(1, screenWidth);
        int screenH = Math.Max(1, screenHeight);
        int width = Math.Min(screenW, MaxWidth);
        int textWidth = Math.Max(1, width - ChromeColumns);
        int lines = Math.Max(1, linesAt(textWidth));
        if (lines + ChromeRows <= screenH)
        {
            return new HelpDialogLayout(width, lines + ChromeRows, HasScrollBar: false, TextWidth: textWidth);
        }

        return new HelpDialogLayout(width, screenH, HasScrollBar: true, TextWidth: Math.Max(1, textWidth - ListRowsLayout.ScrollBarColumns));
    }
}

/// <summary>
/// A read-only help text in a centred dialog, titled with the path of the place it helps. The text is wrapped to the dialog and is not selectable: it
/// has no filter line and no highlight. When it is taller than the dialog, Up, Down, Page Up, Page Down, Home and End scroll it, with a vertical scroll
/// bar. Esc, Enter, F1, <c>?</c> and <c>q</c> close the dialog. The size is <see cref="HelpDialogLayout"/>'s, so no line is hidden under the border.
/// </summary>
internal sealed class HelpDialog : Dialog<bool>, IScopedDialog
{
    private readonly HelpView _text;

    private HelpDialog(string title, IReadOnlyList<string> lines, HelpDialogLayout layout)
    {
        Title = title;
        X = Pos.Center();
        Y = Pos.Center();
        Width = layout.DialogWidth;
        Height = layout.DialogHeight;

        _text = new HelpView(lines, layout.TextWidth)
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        Add(_text);
        _text.SetFocus();
        TabRing.Attach(this);
    }

    /// <summary>
    /// Shows the help in the scope of <paramref name="from"/> (its tab) and returns when it is closed. The text is wrapped by
    /// <paramref name="linesAt"/> to the width the dialog gives it, so the lines are the ones shown. The dialog is sized to the tab's area
    /// <paramref name="from"/> is laid out in (the screen when <paramref name="from"/> is null or has no area yet).
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that opens the help, such as the window. May be <c>null</c>.</param>
    /// <param name="title">The title, such as the path of the place.</param>
    /// <param name="linesAt">The lines of the text wrapped to a width (see <see cref="HelpContent.Lines"/> and <see cref="HelpContent.ValueLines"/>).</param>
    /// <exception cref="ArgumentNullException">A parameter is null.</exception>
    public static void Show(IApplication app, View? from, string title, Func<int, IReadOnlyList<string>> linesAt)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(linesAt);
        int areaWidth = from is { Viewport.Width: > 0 } ? from.Viewport.Width : app.Screen.Width;
        int areaHeight = from is { Viewport.Height: > 0 } ? from.Viewport.Height : app.Screen.Height;
        HelpDialogLayout layout = HelpDialogLayout.Compute(areaWidth, areaHeight, width => linesAt(width).Count);
        DialogScope.Show(app, from, new HelpDialog(title, linesAt(layout.TextWidth), layout), _ => { });
    }

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        // The text takes the scroll keys; the keys that close the dialog reach it here, as the text does not take them.
        if (key == Key.Esc || key == Key.Enter || key == Key.F1 || IsPlainChar(key, '?') || IsPlainChar(key, 'q'))
        {
            Result = true;
            RequestStop();
            return true;
        }

        return base.OnKeyDown(key);
    }

    // True for a plain key that types the character (no Ctrl or Alt).
    private static bool IsPlainChar(Key key, char ch) => !key.IsCtrl && !key.IsAlt && key.AsRune.Value == ch;

    /// <summary>
    /// The lines of the help, drawn from the top of the view and scrolled by the scroll keys. The view takes the focus; the keys it does not scroll with
    /// go on to the dialog. The vertical scroll bar shows only when the lines are taller than the view.
    /// </summary>
    private sealed class HelpView : View
    {
        private readonly IReadOnlyList<string> _lines;

        /// <summary>Creates the view over the lines, whose content is one row per line and <paramref name="textWidth"/> columns wide.</summary>
        /// <param name="lines">The lines.</param>
        /// <param name="textWidth">The width of the lines in columns.</param>
        public HelpView(IReadOnlyList<string> lines, int textWidth)
        {
            _lines = lines;
            CanFocus = true;
            ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar;
            SetContentSize(new System.Drawing.Size(textWidth, lines.Count));
        }

        /// <summary>Scrolls with the scroll keys; any other key is not taken here.</summary>
        /// <param name="key">The key.</param>
        /// <inheritdoc/>
        protected override bool OnKeyDown(Key key)
        {
            int page = Math.Max(1, Viewport.Height);
            if (key == Key.CursorUp)
            {
                ScrollTo(Viewport.Y - 1);
            }
            else if (key == Key.CursorDown)
            {
                ScrollTo(Viewport.Y + 1);
            }
            else if (key == Key.PageUp)
            {
                ScrollTo(Viewport.Y - page);
            }
            else if (key == Key.PageDown)
            {
                ScrollTo(Viewport.Y + page);
            }
            else if (key == Key.Home)
            {
                ScrollTo(0);
            }
            else if (key == Key.End)
            {
                ScrollTo(int.MaxValue);
            }
            else
            {
                return base.OnKeyDown(key);
            }

            return true;
        }

        /// <inheritdoc/>
        protected override bool OnDrawingContent(DrawContext? context)
        {
            int width = Viewport.Width;
            Attribute normal = GetAttributeForRole(VisualRole.Normal);
            SetAttribute(normal);
            for (int row = 0; row < Viewport.Height; row++)
            {
                int index = Viewport.Y + row;
                Move(0, row);
                AddStr(TextWidth.Fit(index < _lines.Count ? _lines[index] : string.Empty, width));
            }

            return true;
        }

        // Scrolls so that the given line is the top one, kept between the first line and the last line that can be at the top of the view.
        private void ScrollTo(int top)
        {
            int last = Math.Max(0, _lines.Count - Viewport.Height);
            int y = Math.Clamp(top, 0, last);
            if (y != Viewport.Y)
            {
                Viewport = Viewport with { Y = y };
                SetNeedsDraw();
            }
        }
    }
}
