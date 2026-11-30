using Shared.Tui;

namespace Mdedit.Tui;

/// <summary>
/// The command palette of the window: Ctrl+F1 opens it in both modes (see <see cref="CommandPalette"/>). The commands it lists are those of the
/// current mode and state (see <see cref="MdeditHints.ViewCommands"/> and <see cref="MdeditHints.EditCommands"/>), and the one chosen runs as its
/// key does, once the palette has closed.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>The commands the palette lists now: those of edit mode, or those of view mode for the caret's link, table cell and back stack.</summary>
    private IReadOnlyList<PaletteCommand> PaletteCommands() => _editing
        ? MdeditHints.EditCommands()
        : MdeditHints.ViewCommands(onLink: _view.CaretLink is not null, inTable: _view.TableCellAtCaret() is not null, canGoBack: _back.Peek() is not null);

    /// <summary>
    /// Ctrl+F1: shows the palette over the window, and runs the command chosen. While the search field has the focus, the focus first goes
    /// to the document, so the commands are the document's and the chosen key does not type into the field; cancelling gives the focus back
    /// to the field (see <see cref="CommandPalette.Show(Terminal.Gui.App.IApplication, SearchBar, Action, Func{IReadOnlyList{PaletteCommand}})"/>).
    /// </summary>
    private void ShowPalette() => CommandPalette.Show(Ui, _search.Bar, ((ISearchHost)this).FocusDocument, PaletteCommands);
}
