using Shared.Tui;

namespace Mdedit.Tui;

/// <summary>
/// The command palette of the window: Ctrl+P opens it in every mode (see <see cref="CommandPalette"/>). The commands it lists are those of the
/// current mode and state (see <see cref="MdeditHints.ViewCommands"/>, <see cref="MdeditHints.ReadCommands"/> and
/// <see cref="MdeditHints.EditCommands"/>), and the one chosen runs as its key does, once the palette has closed.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>
    /// The commands the palette lists now: those of edit mode, those of read mode, or those of view mode, for the caret's link and table cell. Each
    /// mode's list takes its labels from its keys (see <see cref="MdeditHints.ReadCommands"/>).
    /// </summary>
    private IReadOnlyList<PaletteCommand> PaletteCommands()
    {
        var commands = ModeCommands().ToList();
        AddReferenceCommands(commands);
        if (!_reading && IsAsciidoc) commands.Add(new("Text color…", ShowTextColors, "Alt+B"));
        if (!_editing) commands.Add(new("Word wrap", SourceEditor.WrapKey, "Alt+W"));
        if (!_editing && !_reading && _syntax.CanEditView && _view.TableCellAtCaret() is null && !_view.CursorOnFoldedHead)
        {
            commands.Add(new("Edit block source", () => EditLocalSource()));
            if (_view.CaretLink is not null) commands.Add(new("Edit link", () => OpenFragment(link: true)));
        }
        commands.Add(new("Reading width", ChooseReadingWidth));
        return commands;
    }

    private static readonly int?[] Widths = [80, 100, 120, null];

    private sealed class WidthDialog(Terminal.Gui.App.IApplication app, int? current)
        : FilterListDialog(app, "Reading width", 32, Widths.Length, Array.IndexOf(Widths, current),
            (filter, _) => Widths.Select((width, index) => new FilterRow(index,
                width.HasValue ? $"{width} columns" : "Unlimited"))
                .Where(row => row.Label.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList());

    private void ChooseReadingWidth()
    {
        var settings = ReadingPreferences.For(_host.App);
        DialogScope.Show(Ui, this, new WidthDialog(Ui, settings.ReadingWidth), dialog =>
        {
            if (dialog.Result is not int index) return;
            settings.ReadingWidth = Widths[index];
            ApplyReadingPreferences();
        });
    }

    private void ToggleWrap()
    {
        ReadingPreferences.For(_host.App).ToggleWrap();
        ApplyReadingPreferences();
    }

    private void ApplyReadingPreferences()
    {
        var settings = ReadingPreferences.For(_host.App);
        if (_editor.Wrap != settings.Wrap) _editor.Wrap = settings.Wrap;
        _view.SetReadingWidth(settings.ReadingWidth, settings.Wrap);
    }

    private IReadOnlyList<PaletteCommand> ModeCommands()
    {
        if (_editing)
        {
            return MdeditHints.EditCommands(_syntax, CopyFilePath);
        }

        bool onLink = _view.CaretLink is not null;
        bool inTable = _view.TableCellAtCaret() is not null;
        return _reading
            ? MdeditHints.ReadCommands(onLink, inTable, _syntax, CopyFilePath)
            : MdeditHints.ViewCommands(onLink, inTable, _syntax, CopyFilePath);
    }

    /// <summary>
    /// Ctrl+P: shows the palette over the window, and runs the command chosen. While the search field has the focus, the focus first goes
    /// to the document, so the commands are the document's and the chosen key does not type into the field; cancelling gives the focus back
    /// to the field (see <see cref="CommandPalette.Show(Terminal.Gui.App.IApplication, SearchBar, Action, Func{IReadOnlyList{PaletteCommand}})"/>).
    /// </summary>
    private void ShowPalette() => CommandPalette.Show(Ui, _search.Bar, ((ISearchHost)this).FocusDocument, PaletteCommands);

    // The palette's Copy file path…: the host shows its menu for the shown document.
    private void CopyFilePath() => (_host as IEditorHostFilePath)?.ShowFilePathMenu();
}
