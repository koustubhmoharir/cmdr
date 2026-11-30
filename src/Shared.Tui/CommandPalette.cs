using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Shared.Tui;

/// <summary>A command of the palette: its name, the key that runs it, and the key's text as the hints show it.</summary>
/// <param name="Name">The command's name, such as <c>Find next</c>.</param>
/// <param name="Key">The key that runs the command. The palette raises it after it closes.</param>
/// <param name="KeyText">The key's text, such as <c>F3</c> or <c>⇧F3</c>.</param>
public sealed record PaletteCommand(string Name, Key Key, string KeyText);

/// <summary>
/// The command palette: Ctrl+F1 opens a <see cref="FilterListDialog"/> over the commands of the application. Typing filters them (see
/// <see cref="CommandPaletteRows"/>), Enter runs the selected command, and Esc or Ctrl+F1 closes it without running one.
/// </summary>
/// <remarks>
/// A command is run by raising its key once the palette has closed, so the key reaches the window that was in front of the palette, as a key
/// press from the terminal does.
/// </remarks>
public static class CommandPalette
{
    /// <summary>The key that opens the palette, and closes it while it is open.</summary>
    public static readonly Key OpenKey = Key.F1.WithCtrl;

    /// <summary>The key hint of the palette, for the hints line: its text and the click that opens it.</summary>
    public static Hint Hint { get; } = KeyHints.Bound(OpenKey, "^F1 Commands");

    /// <summary>The width limit of the palette: the dialog is no wider than this, and no wider than the screen.</summary>
    internal const int MaxWidth = 60;

    /// <summary>
    /// Shows the palette over the commands. When a command is chosen, the palette closes and the command's key is raised, and the method returns
    /// true. Returns false when the palette was cancelled, or when there are no commands (no palette is shown then).
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="commands">The commands, in the order they are shown.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public static bool Show(IApplication app, IReadOnlyList<PaletteCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(commands);
        if (commands.Count == 0)
        {
            return false;
        }

        int? chosen = Choose(app, commands);
        if (chosen is not int index)
        {
            return false;
        }

        // The palette is closed by now (its dialog was disposed in Choose), so the key goes to the window behind it.
        app.Keyboard.RaiseKeyDownEvent(commands[index].Key);
        return true;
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
    /// <returns>True when a command was chosen and its key raised.</returns>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public static bool Show(IApplication app, SearchBar searchBar, Action focusContent, Func<IReadOnlyList<PaletteCommand>> commands)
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

        bool chosen = Show(app, commands());
        if (!chosen && fromField)
        {
            searchBar.FocusField(selectAll: false);
        }

        return chosen;
    }

    // Runs the palette and returns the index of the command chosen, or null when it was cancelled. The dialog is disposed before this returns.
    private static int? Choose(IApplication app, IReadOnlyList<PaletteCommand> commands)
    {
        using var dialog = new CommandPaletteDialog(app, commands);
        app.Run(dialog);
        return dialog.Result;
    }
}

/// <summary>
/// The palette's dialog: the commands as rows, labelled with their key text on the right (see <see cref="CommandPaletteRows"/>). Ctrl+F1 cancels it
/// as well as Esc.
/// </summary>
internal sealed class CommandPaletteDialog : FilterListDialog
{
    /// <summary>Creates the dialog over the commands. It is not shown until it is run.</summary>
    /// <param name="app">The application.</param>
    /// <param name="commands">The commands, in the order they are shown. Must not be empty.</param>
    internal CommandPaletteDialog(IApplication app, IReadOnlyList<PaletteCommand> commands)
        : base(
            app,
            "Commands",
            CommandPalette.MaxWidth,
            commands.Count,
            0,
            (filter, width) => CommandPaletteRows.Rows(commands, filter, width))
    {
    }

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
