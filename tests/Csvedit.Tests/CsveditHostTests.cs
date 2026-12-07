using System.Text;
using Csvedit.Core.Document;
using Csvedit.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

/// <summary>
/// The open flow, through <see cref="CsveditHost.RunFlow"/> on a fake-driver application with a temporary layout store: a remembered layout opens
/// without a dialog, an accepted guess opens without one, a guess that is not accepted shows the Layout dialog (and OK remembers its choice, Cancel
/// exits from the command line or returns to the picker), Alt+L reopens the document in the same window with the cursor kept, and the frozen
/// columns are remembered and restored. Every dialog and window is answered by <see cref="ScriptedFlow"/>, which fails a test rather than hang.
/// </summary>
[Collection("Terminal GUI")]
public sealed class CsveditHostTests : IDisposable
{
    // The screen of the runs: the Layout dialog needs its rows and the window its grid.
    private const int Width = 72;
    private const int Height = 30;

    // A file that the guess does not accept: the title has one field, the table three.
    private const string Titled = "title\nid;name;amount\n1;Ann;10.5\n";

    // The reason the guess gives for Titled.
    private const string TitledReason = "Row 1 has 1 field, row 2 has 3 fields.";

    private readonly List<string> _folders = [];

    [Fact]
    public void A_remembered_layout_opens_without_a_dialog_with_its_choices_and_frozen_columns()
    {
        string path = WriteFile("data.csv", Titled);
        string store = StorePath();
        LayoutStore.Load(store).Remember(Path.GetFullPath(path), new StoredLayout(';', 1, true, 2, new Dictionary<int, int>()));
        int? frozen = null;
        int? skip = null;

        WithApp(app => Run(app, Opened(path), exitOnCancel: true, store, recent: null,
            WindowReady(app, "the window on the remembered layout", (_, window) =>
            {
                skip = window.Document.Layout.SkipLines;
                frozen = window.Model.Position.FrozenColumns;
                window.NewKeyDownEvent(Key.Q.WithCtrl);
            })));

        Assert.Equal(1, skip);
        Assert.Equal(2, frozen);
    }

    [Fact]
    public void An_accepted_guess_opens_without_a_dialog_and_nothing_is_remembered()
    {
        string path = WriteFile("data.csv", "id,name\n1,Ann\n");
        string store = StorePath();

        WithApp(app => Run(app, Opened(path), exitOnCancel: true, store, recent: null,
            WindowReady(app, "the window on the accepted guess", (_, window) => window.NewKeyDownEvent(Key.Q.WithCtrl))));

        Assert.False(File.Exists(store));
    }

    [Fact]
    public void A_guess_that_is_not_accepted_shows_the_dialog_with_its_reason_and_OK_opens_with_the_choice_and_remembers_it()
    {
        string path = WriteFile("data.csv", Titled);
        string store = StorePath();
        TerminalScreen? dialogScreen = null;
        string? messageLine = null;

        WithApp(app => Run(app, Opened(path), exitOnCancel: true, store, recent: null,
            DialogStep(app, "the Layout dialog with the reason", (_, dialog) =>
            {
                dialogScreen = TerminalHarness.Snapshot(app, dialog, Width, Height);
                dialog.SkipField.Text = "1";
                Press(dialog, "OK");
            }),
            WindowReady(app, "the window on the chosen layout", (_, window) =>
            {
                messageLine = TerminalHarness.Snapshot(app, window, Width, Height).Line(MainWindowLine);
                Assert.Equal(1, window.Document.Layout.SkipLines);
                Assert.Equal(';', window.Document.Layout.Delimiter);
                window.NewKeyDownEvent(Key.Q.WithCtrl);
            })));

        Assert.NotNull(dialogScreen);
        Assert.Equal(StatusColors.Error, dialogScreen.At(TitledReason).Foreground);
        Assert.DoesNotContain("Layout guessed", messageLine, StringComparison.Ordinal);
        var remembered = LayoutStore.Load(store).Find(Path.GetFullPath(path));
        Assert.NotNull(remembered);
        Assert.Equal((';', 1, true), (remembered.Delimiter, remembered.SkipLines, remembered.HasHeader));
    }

    [Fact]
    public void Cancel_of_the_layout_from_the_command_line_exits_without_a_window_and_remembers_nothing()
    {
        string path = WriteFile("data.csv", Titled);
        string store = StorePath();

        WithApp(app => Run(app, Opened(path), exitOnCancel: true, store, recent: null,
            DialogStep(app, "the Layout dialog", (_, dialog) => Press(dialog, "Cancel"))));

        Assert.False(File.Exists(store));
    }

    [Fact]
    public void Cancel_of_a_file_from_the_picker_returns_to_the_picker_and_Esc_there_ends_the_run()
    {
        string path = WriteFile("data.csv", Titled);
        string store = StorePath();
        RecentFiles recent = RecentFiles.Load(Path.Combine(FolderOf(path), "recent.json"));
        recent.Add(path);

        WithApp(app => Run(app, file: null, exitOnCancel: false, store, recent,
            new ScriptedFlow.Step("the picker", view => view is RecentPicker<OpenedCsv>, _ => app.Keyboard.RaiseKeyDownEvent(Key.Enter)),
            DialogStep(app, "the Layout dialog", (_, dialog) => Press(dialog, "Cancel")),
            new ScriptedFlow.Step("the picker again", view => view is RecentPicker<OpenedCsv>, _ => app.Keyboard.RaiseKeyDownEvent(Key.Esc))));

        Assert.False(File.Exists(store));
    }

    [Fact]
    public void Alt_L_reopens_the_document_in_the_same_window_with_the_chosen_delimiter_and_keeps_the_cursor()
    {
        string path = WriteFile("data.csv", "id;name\n1;Ann\n2;Bob\n3;Cy\n");
        string store = StorePath();
        int? row = null;
        string? header = null;
        int? columns = null;
        char? delimiter = null;

        WithApp(app => Run(app, Opened(path), exitOnCancel: true, store, recent: null,
            WindowReady(app, "the window before Alt+L", (_, window) =>
            {
                window.NewKeyDownEvent(Key.CursorDown);
                window.NewKeyDownEvent(Key.CursorDown);
                window.NewKeyDownEvent(MainWindow.LayoutKey);
            }),
            DialogStep(app, "the Layout dialog from Alt+L", (_, dialog) =>
            {
                dialog.DelimiterChoice.Value = 0;
                Press(dialog, "OK");
            }),
            WindowReady(app, "the window on the new layout", (_, window) =>
            {
                row = window.Model.Position.Row;
                columns = window.Model.Layout.ColumnCount;
                delimiter = window.Document.Layout.Delimiter;
                header = TerminalHarness.Snapshot(app, window, Width, Height).Line(1);
                window.NewKeyDownEvent(Key.Q.WithCtrl);
            })));

        Assert.Equal(2, row);
        Assert.Equal(1, columns);
        Assert.Equal(',', delimiter);
        Assert.Contains("id;name", header, StringComparison.Ordinal);
        var remembered = LayoutStore.Load(store).Find(Path.GetFullPath(path));
        Assert.Equal(',', remembered?.Delimiter);
    }

    [Fact]
    public void Alt_L_cancelled_changes_nothing_and_remembers_nothing()
    {
        string path = WriteFile("data.csv", "id;name\n1;Ann\n");
        string store = StorePath();
        int? columns = null;

        WithApp(app => Run(app, Opened(path), exitOnCancel: true, store, recent: null,
            WindowReady(app, "the window before Alt+L", (_, window) => window.NewKeyDownEvent(MainWindow.LayoutKey)),
            DialogStep(app, "the Layout dialog, cancelled", (_, dialog) =>
            {
                dialog.DelimiterChoice.Value = 0;
                Press(dialog, "Cancel");
            }),
            WindowReady(app, "the window after the cancel", (_, window) =>
            {
                columns = window.Model.Layout.ColumnCount;
                window.NewKeyDownEvent(Key.Q.WithCtrl);
            })));

        Assert.Equal(2, columns);
        Assert.False(File.Exists(store));
    }

    [Fact]
    public void The_frozen_columns_are_remembered_and_restored_on_the_next_open()
    {
        string path = WriteFile("data.csv", "id;name;amount\n1;Ann;10.5\n");
        string store = StorePath();

        WithApp(app => Run(app, Opened(path), exitOnCancel: true, store, recent: null,
            WindowReady(app, "the window that freezes", (_, window) =>
            {
                window.NewKeyDownEvent(Key.CursorRight);
                window.NewKeyDownEvent(MainWindow.FreezeKey);
                window.NewKeyDownEvent(Key.Q.WithCtrl);
            })));
        Assert.Equal(2, LayoutStore.Load(store).Find(Path.GetFullPath(path))?.FrozenColumns);

        int? frozen = null;
        WithApp(app => Run(app, Opened(path), exitOnCancel: true, store, recent: null,
            WindowReady(app, "the window that restores the frozen columns", (_, window) =>
            {
                frozen = window.Model.Position.FrozenColumns;
                window.NewKeyDownEvent(Key.Q.WithCtrl);
            })));

        Assert.Equal(2, frozen);
    }

    [Fact]
    public void A_remembered_frozen_count_larger_than_the_columns_is_clamped_to_them()
    {
        string path = WriteFile("data.csv", "id;name;amount\n1;Ann;10.5\n");
        string store = StorePath();
        LayoutStore.Load(store).Remember(Path.GetFullPath(path), new StoredLayout(';', 0, true, 9, new Dictionary<int, int>()));
        int? frozen = null;

        WithApp(app => Run(app, Opened(path), exitOnCancel: true, store, recent: null,
            WindowReady(app, "the window with the clamped frozen columns", (_, window) =>
            {
                frozen = window.Model.Position.FrozenColumns;
                window.NewKeyDownEvent(Key.Q.WithCtrl);
            })));

        Assert.Equal(3, frozen);
    }

    // The row of the message line in the window of the run (the window is 72 by 30 with the title on row 0).
    private const int MainWindowLine = 28;

    // Runs the open flow with the store at the path (a temporary one) and a fresh application around it.
    private static void Run(IApplication app, OpenedCsv? file, bool exitOnCancel, string store, RecentFiles? recent, params ScriptedFlow.Step[] steps)
    {
        using var flow = new ScriptedFlow(app, steps);
        CsveditHost.RunFlow(app, file, exitOnCancel, recent, new LayoutMemory(LayoutStore.Load(store)));
        flow.Finish();
    }

    // A window step: waits until the window's document has its index complete, so that its rows and columns are the file's.
    private static ScriptedFlow.Step WindowReady(IApplication app, string name, Action<IApplication, MainWindow> act) =>
        new(name, view => view is MainWindow { Document.Index.Complete: true }, view => act(app, (MainWindow)view));

    // A Layout dialog step: the action runs with the dialog open.
    private static ScriptedFlow.Step DialogStep(IApplication app, string name, Action<IApplication, LayoutDialog> act) =>
        new(name, view => view is LayoutDialog, view => act(app, (LayoutDialog)view));

    // Presses a button of the dialog, as a click or Enter on it does.
    private static void Press(LayoutDialog dialog, string label) =>
        dialog.Buttons.Single(button => button.Text == label).InvokeCommand(Command.Accept);

    // Runs the body in a fresh application on the fake driver, at the size of the runs.
    private static void WithApp(Action<IApplication> body)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);
        body(app);
    }

    private static OpenedCsv Opened(string path)
    {
        (OpenedCsv? file, string? error) = CsveditHost.TryLoad(path);
        Assert.Null(error);
        return file!;
    }

    private string StorePath()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"csvedit-host-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        return Path.Combine(dir, "layouts.json");
    }

    private string WriteFile(string name, string text)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"csvedit-host-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    private static string FolderOf(string path) => Path.GetDirectoryName(path)!;

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (string dir in _folders)
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
