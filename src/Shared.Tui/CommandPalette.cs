using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Shared.Tui;

/// <summary>A command of the palette: its name, the key that runs it, and the key's text as the hints show it.</summary>
/// <param name="Name">The command's name, such as <c>Find next</c>.</param>
/// <param name="Key">The key that runs the command. The palette raises it after it closes.</param>
/// <param name="KeyText">The key's text, such as <c>F3</c> or <c>⇧F3</c>.</param>
public sealed record PaletteCommand(string Name, Key Key, string KeyText)
{
    /// <summary>Optional label preview. Its colours survive focus and selection.</summary>
    public (Terminal.Gui.Drawing.Color Text, Terminal.Gui.Drawing.Color Background)? Preview { get; init; }

    /// <summary>Draws the row in the muted colour, for a command whose target is not there. It can still be chosen.</summary>
    public bool Faint { get; init; }

    /// <summary>Creates a command that invokes an action after the palette closes.</summary>
    public PaletteCommand(string name, Action execute, string keyText = "") : this(name, Key.Empty, keyText)
    {
        Execute = execute ?? throw new ArgumentNullException(nameof(execute));
    }

    /// <summary>The action to invoke instead of raising a key, if any.</summary>
    public Action? Execute { get; }

    /// <summary>
    /// Cuts the name to a width when the row is narrower than the name, instead of the cut at its end (see <see cref="TextWidth.Truncate"/>): the
    /// running job's path is cut in the middle (see <see cref="FilePaths.CutMiddle"/>). The filter still matches the whole name.
    /// </summary>
    public Func<string, int, string>? Cut { get; init; }

    /// <summary>
    /// The heading the palette lists the command under, such as <c>Item</c>, or null for none. The commands of a section are next to each other,
    /// and its heading is a dim row before the first of them that the filter leaves.
    /// </summary>
    public string? Section { get; init; }
}

/// <summary>
/// The command palette: Ctrl+P opens a <see cref="FilterListDialog"/> over the commands of the application. Typing filters them (see
/// <see cref="CommandPaletteRows"/>), Enter runs the selected command, and Esc or Ctrl+P closes it without running one.
/// </summary>
/// <remarks>
/// After the palette closes, it invokes the command's action or raises its key in the window that opened the palette.
/// </remarks>
public static class CommandPalette
{
    /// <summary>The key that opens the palette, and closes it while it is open.</summary>
    public static readonly Key OpenKey = Key.P.WithCtrl;

    /// <summary>The key hint of the palette, for the hints line: its text and the click that opens it.</summary>
    public static Hint Hint { get; } = KeyHints.Bound(OpenKey, "^P Commands");

    /// <summary>The width limit of the palette: the dialog is no wider than this, and no wider than the screen.</summary>
    internal const int MaxWidth = 60;

    /// <summary>
    /// Shows the palette over the commands. When a command is chosen, the palette closes and the command's key is raised, and the method returns
    /// true. Returns false when the palette was cancelled, or when there are no commands (no palette is shown then).
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="commands">The commands, in the order they are shown.</param>
    /// <param name="singleClickAccepts">Whether a single mouse click accepts a command.</param>
    /// <param name="dismissOutside">Whether an outside click cancels the palette.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public static bool Show(IApplication app, IReadOnlyList<PaletteCommand> commands, bool singleClickAccepts = false, bool dismissOutside = false)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(commands);
        if (commands.Count == 0)
        {
            return false;
        }

        return Run(app, commands, new CommandPaletteDialog(app, commands, singleClickAccepts), dismissOutside);
    }

    /// <summary>Shows grouped commands beside a screen cell or header.</summary>
    public static bool ShowContext(IApplication app, System.Drawing.Rectangle anchor, params IReadOnlyList<PaletteCommand>[] groups)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(groups);
        var commands = groups.SelectMany(group => group).ToArray();
        if (commands.Length == 0) return false;
        return Run(app, commands, new CommandPaletteDialog(app, groups, anchor), dismissOutside: true);
    }

    /// <summary>
    /// Shows the palette from a window with a search bar. While the bar's field has the focus, the focus first goes to the content the search
    /// acts on, so the commands are the content's and the chosen key reaches it instead of typing into the field; when the palette is
    /// cancelled the focus goes back to the field, with its caret where it was. The commands are made after that focus change.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="searchBar">The window's search bar.</param>
    /// <param name="focusContent">Gives the focus to the content the search acts on.</param>
    /// <param name="commands">Makes the commands of the focused content, in the order they are shown.</param>
    /// <param name="dismissOutside">Whether an outside click cancels the palette.</param>
    /// <returns>True when a command was chosen and its key raised.</returns>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public static bool Show(IApplication app, SearchBar searchBar, Action focusContent, Func<IReadOnlyList<PaletteCommand>> commands, bool dismissOutside = false)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(searchBar);
        ArgumentNullException.ThrowIfNull(focusContent);
        ArgumentNullException.ThrowIfNull(commands);

        bool fromField = searchBar.HasFieldFocus;
        if (fromField)
        {
            focusContent();
        }

        bool chosen = Show(app, commands(), dismissOutside: dismissOutside);
        if (!chosen && fromField)
        {
            searchBar.FocusField(selectAll: false);
        }

        return chosen;
    }

    // Dispose the modal before dispatching the command to the original window.
    private static bool Run(IApplication app, IReadOnlyList<PaletteCommand> commands, CommandPaletteDialog dialog, bool dismissOutside = false)
    {
        int? chosen;
        using (dialog)
        {
            bool outsidePress = false;
            void OnMouse(object? sender, Mouse mouse)
            {
                if (app.TopRunnableView != dialog) return;
                bool outside = !dialog.FrameToScreen().Contains(mouse.ScreenPosition);
                if (mouse.IsPressed) outsidePress = outside;
                if (outside && mouse.IsSingleDoubleOrTripleClicked)
                {
                    mouse.Handled = true;
                    app.RequestStop(dialog);
                }
                else if (outsidePress && (mouse.IsPressed || mouse.IsReleased))
                {
                    mouse.Handled = true;
                }
            }

            if (dismissOutside) app.Mouse.MouseEvent += OnMouse;
            try { app.Run(dialog); }
            finally { if (dismissOutside) app.Mouse.MouseEvent -= OnMouse; }
            chosen = dialog.Result;
        }
        if (chosen is not int index) return false;
        if (commands[index].Execute is { } execute) execute();
        else app.Keyboard.RaiseKeyDownEvent(commands[index].Key);
        return true;
    }
}

/// <summary>
/// The palette's dialog (it has no title): the commands as rows, labelled with their key text on the right (see <see cref="CommandPaletteRows"/>). Ctrl+P cancels it
/// as well as Esc.
/// </summary>
public sealed class CommandPaletteDialog : FilterListDialog
{
    /// <summary>Creates the dialog over the commands. It is not shown until it is run.</summary>
    /// <param name="app">The application.</param>
    /// <param name="commands">The commands, in the order they are shown. Must not be empty.</param>
    /// <param name="singleClickAccepts">Whether a single mouse click accepts a command.</param>
    internal CommandPaletteDialog(IApplication app, IReadOnlyList<PaletteCommand> commands, bool singleClickAccepts = false)
        : base(
            app,
            string.Empty,
            CommandPalette.MaxWidth,
            commands.Count + Sections(commands),
            0,
            (filter, width) => CommandPaletteRows.Rows(commands, filter, width),
            singleClickAccepts,
            grouped: Sections(commands) > 0)
    {
        KeepTerminalTitle();
    }

    internal CommandPaletteDialog(IApplication app, IReadOnlyList<PaletteCommand>[] groups, System.Drawing.Rectangle anchor)
        : base(app, string.Empty, CommandPalette.MaxWidth, groups.Sum(g => g.Count) + Math.Max(0, groups.Count(g => g.Count > 0) - 1),
            0, (filter, width) => CommandPaletteRows.GroupedRows(groups, filter, width), singleClickAccepts: true, grouped: true)
    {
        KeepTerminalTitle();
        int contentWidth = groups.SelectMany(group => group)
            .Max(command => TextWidth.Columns(command.Name) + CommandPaletteRows.MinGap + TextWidth.Columns(command.KeyText));
        WidthLimit = contentWidth + SidePadding + GetAdornmentsThickness().Horizontal;
        AnchorTo(anchor);
    }

    // The number of heading rows of the whole list.
    private static int Sections(IReadOnlyList<PaletteCommand> commands) =>
        commands.Select(command => command.Section).Where(section => section is not null).Distinct().Count();

    // The dialog has no title, and an empty one must not replace the terminal's title (the application's window title stays).
    private void KeepTerminalTitle() => Border.Settings &= ~BorderSettings.TerminalTitle;

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == CommandPalette.OpenKey)
        {
            Cancel();
            return true;
        }

        return base.OnKeyDown(key);
    }
}
