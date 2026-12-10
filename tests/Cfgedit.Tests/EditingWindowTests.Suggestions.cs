using System.Text;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Cfgedit.Tests;

/// <summary>
/// The dialogs of the schema lists, as drawn and as driven: the property list (rows, the dim deprecated row, Enter and Esc), the choice menu
/// with its separator (the arrow keys step over it, Enter on it does nothing), and the Add dialog opened with a key and a kind chosen. Each
/// dialog is opened by its own call under a <see cref="DialogWatch"/>, so the tests need no schema.
/// </summary>
public sealed partial class EditingWindowTests
{
    private const int DialogWidth = 60;
    private const int DialogHeight = 14;

    [Fact]
    public void The_property_list_shows_its_rows_with_the_deprecated_one_dim_and_enter_picks_the_row()
    {
        IReadOnlyList<ListRow> rows = SuggestionRows.Properties(PropertySuggestions());
        TerminalScreen? shown = null;
        TerminalScreen? onPort = null;
        TerminalScreen? atEnd = null;
        int? chosen;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(DialogWidth, DialogHeight);
        using (var watch = new DialogWatch(
                   app,
                   "the property list",
                   view => view is ListRowsDialog,
                   view =>
                   {
                       shown = TerminalHarness.Snapshot(app, view, DialogWidth, DialogHeight);
                       ((ListRowsDialog)view).List.SelectedItem = 1;
                       onPort = TerminalHarness.Snapshot(app, view, DialogWidth, DialogHeight);
                       view.NewKeyDownEvent(Key.End);
                       atEnd = TerminalHarness.Snapshot(app, view, DialogWidth, DialogHeight);
                       ((ListRowsDialog)view).List.SelectedItem = 1;
                       view.NewKeyDownEvent(Key.Enter);
                   },
                   null))
        {
            chosen = ListRowsDialog.Ask(app, "$.servers[0]", rows);
            watch.Finish();
        }

        Assert.Equal(1, chosen);
        Assert.NotNull(shown);
        Assert.NotNull(onPort);
        Assert.NotNull(atEnd);
        Assert.Contains("$.servers[0]", Drawn(shown), StringComparison.Ordinal);

        // The names are the rows; the description of the highlighted row (name first) is in the pane, and port's is there once port is highlighted.
        Assert.Contains("port  *", onPort.Text(onPort.RowOf("port  *")), StringComparison.Ordinal);
        Assert.Contains("The name.", Drawn(shown), StringComparison.Ordinal);
        Assert.Contains("Port of the server.", Drawn(onPort), StringComparison.Ordinal);

        // Twelve rows high with a pane, the list shows three rows: End scrolls the last row ("Other key…") into view.
        Assert.Contains("Other key…", Drawn(atEnd), StringComparison.Ordinal);
        Assert.False(StyleOf(shown, "name").HasFlag(TextStyle.Faint));
        Assert.True(StyleOf(shown, "old").HasFlag(TextStyle.Faint));
    }

    [Fact]
    public void Esc_closes_the_property_list_and_chooses_nothing()
    {
        IReadOnlyList<ListRow> rows = SuggestionRows.Properties(PropertySuggestions());
        int? chosen;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(DialogWidth, DialogHeight);
        using (var watch = new DialogWatch(app, "the property list", view => view is ListRowsDialog, view => view.NewKeyDownEvent(Key.Esc), null))
        {
            chosen = ListRowsDialog.Ask(app, "$", rows);
            watch.Finish();
        }

        Assert.Null(chosen);
    }

    [Fact]
    public void The_arrow_keys_step_over_the_separator_and_enter_on_it_chooses_nothing()
    {
        var observed = new List<int?>();
        TerminalScreen? shown = null;
        int? chosen;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(DialogWidth, DialogHeight);
        using (var watch = new DialogWatch(
                   app,
                   "the type menu",
                   view => view is ChoiceDialog,
                   view =>
                   {
                       var menu = (ChoiceDialog)view;
                       shown = TerminalHarness.Snapshot(app, view, DialogWidth, DialogHeight);
                       view.NewKeyDownEvent(Key.CursorDown);
                       observed.Add(menu.List.SelectedItem);
                       view.NewKeyDownEvent(Key.CursorDown);
                       observed.Add(menu.List.SelectedItem);
                       view.NewKeyDownEvent(Key.CursorUp);
                       observed.Add(menu.List.SelectedItem);
                       view.NewKeyDownEvent(Key.CursorUp);
                       view.NewKeyDownEvent(Key.CursorUp);
                       observed.Add(menu.List.SelectedItem);

                       // Enter on the separator is not a choice: the menu stays open, and Esc then closes it.
                       menu.List.SelectedItem = 2;
                       view.NewKeyDownEvent(Key.Enter);
                       observed.Add(app.TopRunnableView is ChoiceDialog ? 1 : 0);
                       view.NewKeyDownEvent(Key.Esc);
                   },
                   null))
        {
            chosen = ChoiceDialog.Ask(app, "Type of $.size", ["string", "object", "placeholder", "number", "array"], 0, separator: 2);
            watch.Finish();
        }

        Assert.Equal([1, 3, 1, 0, 1], observed.Select(index => index ?? -1).ToArray());
        Assert.Null(chosen);
        Assert.NotNull(shown);
        Assert.Contains(new string('─', 10), shown.Text(shown.RowOf("────────")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_click_on_the_separator_leaves_the_selection_where_it_was_and_a_click_on_a_kind_selects_it()
    {
        var observed = new List<int?>();
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(DialogWidth, DialogHeight);
        using (var watch = new DialogWatch(
                   app,
                   "the type menu",
                   view => view is ChoiceDialog,
                   view =>
                   {
                       Terminal.Gui.Views.ListView list = ((ChoiceDialog)view).List;
                       list.SelectedItem = 1;
                       list.NewMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, Position = new(1, 2) });
                       observed.Add(list.SelectedItem);
                       list.NewMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, Position = new(1, 3) });
                       observed.Add(list.SelectedItem);
                       view.NewKeyDownEvent(Key.Esc);
                   },
                   null))
        {
            ChoiceDialog.Ask(app, "Type of $.size", ["string", "object", "placeholder", "number", "array"], 0, separator: 2);
            watch.Finish();
        }

        Assert.Equal([1, 3], observed.Select(index => index ?? -1).ToArray());
    }

    [Fact]
    public void Home_End_and_PageDown_never_select_the_separator()
    {
        var observed = new List<int>();
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(DialogWidth, DialogHeight);
        using (var watch = new DialogWatch(
                   app,
                   "the type menu",
                   view => view is ChoiceDialog,
                   view =>
                   {
                       Terminal.Gui.Views.ListView list = ((ChoiceDialog)view).List;
                       list.SelectedItem = 0;
                       view.NewKeyDownEvent(Key.PageDown);
                       observed.Add(list.SelectedItem ?? -1);
                       view.NewKeyDownEvent(Key.End);
                       observed.Add(list.SelectedItem ?? -1);
                       view.NewKeyDownEvent(Key.Home);
                       observed.Add(list.SelectedItem ?? -1);
                       view.NewKeyDownEvent(Key.Esc);
                   },
                   null))
        {
            ChoiceDialog.Ask(app, "Type of $.size", ["string", "object", "placeholder", "number", "array"], 0, separator: 2);
            watch.Finish();
        }

        Assert.All(observed, index => Assert.NotEqual(2, index));
        Assert.Equal(0, observed[^1]);
    }

    [Fact]
    public void Enter_on_a_menu_row_after_the_separator_chooses_that_kind()
    {
        int? chosen;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(DialogWidth, DialogHeight);
        using (var watch = new DialogWatch(
                   app,
                   "the type menu",
                   view => view is ChoiceDialog,
                   view =>
                   {
                       ((ChoiceDialog)view).List.SelectedItem = 3;
                       view.NewKeyDownEvent(Key.Enter);
                   },
                   null))
        {
            chosen = ChoiceDialog.Ask(app, "Type of $.size", ["string", "object", "placeholder", "number", "array"], 0, separator: 2);
            watch.Finish();
        }

        Assert.Equal(3, chosen);
    }

    [Fact]
    public void The_add_dialog_opens_with_the_key_filled_in_and_the_kind_chosen()
    {
        ConfigDocument document = ConfigDocument.Load(Encoding.UTF8.GetBytes("{}"), null, Formats.FromName("json")!);
        DocNode parent = document.Resolve(NodePath.Empty.Append(new ItemStep(0)))!;
        AddRequest? applied = null;
        string? shownName = null;
        AddKind? shownKind = null;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(DialogWidth, DialogHeight);
        using (var watch = new DialogWatch(
                   app,
                   "the add dialog",
                   view => view is AddDialog,
                   view =>
                   {
                       var dialog = (AddDialog)view;
                       shownName = dialog.NameField.Text;
                       shownKind = dialog.Kind;
                       view.NewKeyDownEvent(Key.Enter);
                   },
                   null))
        {
            AddDialog.Ask(app, "Add to $", [AddKind.String, AddKind.Number, AddKind.Object], parent, request =>
            {
                applied = request;
                return null;
            }, name: "port", initial: AddKind.Number);
            watch.Finish();
        }

        Assert.Equal("port", shownName);
        Assert.Equal(AddKind.Number, shownKind);
        Assert.Equal(new AddRequest(AddKind.Number, "port", string.Empty), applied);
    }

    // The kind of the Add dialog is a drop-down: Down or a click opens the kinds, Down, Up, Enter, Tab or a click on a row picks one, and Esc
    // closes the list before it cancels the dialog. Left, Right and Space do nothing to it.
    [Fact]
    public void Down_on_the_kind_opens_the_list_of_kinds_with_the_current_one_highlighted()
    {
        var shown = new List<string>();
        bool open = false;
        string? highlighted = null;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(DialogWidth, DialogHeight);
        using (var watch = new DialogWatch(
                   app,
                   "the add dialog",
                   view => view is AddDialog,
                   view =>
                   {
                       var dialog = (AddDialog)view;
                       dialog.KindView.SetFocus();
                       view.NewKeyDownEvent(Key.CursorDown);
                       open = dialog.KindPicker.IsOpen;
                       shown.AddRange(dialog.KindPicker.Shown);
                       highlighted = dialog.KindPicker.Highlighted;
                   },
                   "Cancel"))
        {
            AddDialog.Ask(app, "Add to $", [AddKind.String, AddKind.Number, AddKind.Object], AddParent(), _ => null, initial: AddKind.Number);
            watch.Finish();
        }

        Assert.True(open);
        Assert.Equal(new[] { "string", "number", "object" }, shown);
        Assert.Equal("number", highlighted);
    }

    [Fact]
    public void Down_Down_and_Enter_on_the_kind_picks_the_next_kind_closes_the_list_and_keeps_the_dialog_open()
    {
        AddRequest? applied = null;
        bool openAfterEnter = true;
        bool stillOpenAfterEnter = false;
        AddKind? kind = null;
        bool nameShown = true;
        bool textShown = false;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(DialogWidth, DialogHeight);
        bool result;
        using (var watch = new DialogWatch(
                   app,
                   "the add dialog",
                   view => view is AddDialog,
                   view =>
                   {
                       var dialog = (AddDialog)view;
                       dialog.KindView.SetFocus();
                       view.NewKeyDownEvent(Key.CursorDown);
                       view.NewKeyDownEvent(Key.CursorDown);
                       view.NewKeyDownEvent(Key.Enter);
                       openAfterEnter = dialog.KindPicker.IsOpen;
                       stillOpenAfterEnter = ReferenceEquals(app.TopRunnableView, dialog);
                       kind = dialog.Kind;
                       nameShown = dialog.NameField.Visible;
                       textShown = dialog.TextField.Visible;
                   },
                   "Cancel"))
        {
            // A line comment takes no key and a text, so the rows follow it. The dialog is cancelled by its button, so OK never applied.
            result = AddDialog.Ask(app, "Add to $", [AddKind.String, AddKind.LineComment, AddKind.Object], AddParent(), request =>
            {
                applied = request;
                return null;
            }, initial: AddKind.String);
            watch.Finish();
        }

        Assert.False(openAfterEnter);
        Assert.True(stillOpenAfterEnter);
        Assert.Equal(AddKind.LineComment, kind);
        Assert.False(nameShown);
        Assert.True(textShown);
        Assert.False(result);
        Assert.Null(applied);
    }

    [Fact]
    public void Esc_with_the_kind_list_open_closes_only_the_list_and_a_second_Esc_cancels_the_dialog()
    {
        bool openBefore = false;
        bool openAfterFirstEsc = true;
        bool stillOpenAfterFirstEsc = false;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(DialogWidth, DialogHeight);
        bool result;
        using (var watch = new DialogWatch(
                   app,
                   "the add dialog",
                   view => view is AddDialog,
                   view =>
                   {
                       var dialog = (AddDialog)view;
                       dialog.KindView.SetFocus();
                       view.NewKeyDownEvent(Key.CursorDown);
                       openBefore = dialog.KindPicker.IsOpen;
                       view.NewKeyDownEvent(Key.Esc);
                       openAfterFirstEsc = dialog.KindPicker.IsOpen;
                       stillOpenAfterFirstEsc = ReferenceEquals(app.TopRunnableView, dialog);
                       view.NewKeyDownEvent(Key.Esc);
                   },
                   null))
        {
            result = AddDialog.Ask(app, "Add to $", [AddKind.String, AddKind.Number], AddParent(), _ => null);
            watch.Finish();
        }

        Assert.True(openBefore);
        Assert.False(openAfterFirstEsc);
        Assert.True(stillOpenAfterFirstEsc);
        Assert.False(result);
    }

    [Fact]
    public void Left_Right_and_Space_on_the_kind_do_not_change_it()
    {
        var kinds = new List<AddKind>();
        bool opened = false;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(DialogWidth, DialogHeight);
        using (var watch = new DialogWatch(
                   app,
                   "the add dialog",
                   view => view is AddDialog,
                   view =>
                   {
                       var dialog = (AddDialog)view;
                       dialog.KindView.SetFocus();
                       foreach (Key key in new[] { Key.CursorRight, Key.CursorLeft, Key.Space })
                       {
                           view.NewKeyDownEvent(key);
                           kinds.Add(dialog.Kind);
                       }

                       opened = dialog.KindPicker.IsOpen;
                   },
                   "Cancel"))
        {
            AddDialog.Ask(app, "Add to $", [AddKind.String, AddKind.Number, AddKind.Object], AddParent(), _ => null);
            watch.Finish();
        }

        Assert.Equal(new[] { AddKind.String, AddKind.String, AddKind.String }, kinds);
        Assert.False(opened);
    }

    [Fact]
    public void A_click_on_the_kind_opens_the_list_and_a_click_on_a_row_picks_that_kind()
    {
        bool openAfterClick = false;
        var shownAfterClick = new List<string>();
        bool openAfterRowClick = true;
        AddKind? kind = null;
        bool stillOpen = false;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(DialogWidth, DialogHeight);
        bool result;
        using (var watch = new DialogWatch(
                   app,
                   "the add dialog",
                   view => view is AddDialog,
                   view =>
                   {
                       var dialog = (AddDialog)view;
                       app.LayoutAndDraw();
                       System.Drawing.Rectangle anchor = dialog.KindView.FrameToScreen();
                       Click(app, new System.Drawing.Point(anchor.X + 1, anchor.Y));
                       app.LayoutAndDraw();
                       openAfterClick = dialog.KindPicker.IsOpen;
                       shownAfterClick.AddRange(dialog.KindPicker.Shown);

                       // The second row of the list, "number", through the application's mouse routing.
                       Terminal.Gui.Views.ListView popup = dialog.GetSubViews().OfType<Terminal.Gui.Views.ListView>().Single();
                       System.Drawing.Rectangle screen = popup.FrameToScreen();
                       Click(app, new System.Drawing.Point(screen.X + 1, screen.Y + 1 - popup.Viewport.Y));
                       app.LayoutAndDraw();
                       openAfterRowClick = dialog.KindPicker.IsOpen;
                       kind = dialog.Kind;
                       stillOpen = ReferenceEquals(app.TopRunnableView, dialog);
                   },
                   "Cancel"))
        {
            result = AddDialog.Ask(app, "Add to $", [AddKind.String, AddKind.Number, AddKind.Object], AddParent(), _ => null);
            watch.Finish();
        }

        Assert.True(openAfterClick);
        Assert.Equal(new[] { "string", "number", "object" }, shownAfterClick);
        Assert.False(openAfterRowClick);
        Assert.Equal(AddKind.Number, kind);
        Assert.True(stillOpen);
        Assert.False(result);
    }

    private static DocNode AddParent()
    {
        ConfigDocument document = ConfigDocument.Load(Encoding.UTF8.GetBytes("{}"), null, Formats.FromName("json")!);
        return document.Resolve(NodePath.Empty.Append(new ItemStep(0)))!;
    }

    // A press and then a click at the screen position, as the terminal sends them.
    private static void Click(IApplication app, System.Drawing.Point position)
    {
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = position });
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = position });
    }

    // Three properties: one plain, one required, one deprecated; the object allows other names.
    private static ChildSuggestions PropertySuggestions() =>
        new(
            [
                new Suggestion("name", new SchemaHelp { Description = "The name." }, Required: false),
                new Suggestion("port", new SchemaHelp { Description = "Port of the server.", Required = true }, Required: true),
                new Suggestion("old", new SchemaHelp { Description = "x", Deprecated = "use name" }, Required: false),
            ],
            [],
            OtherNames: true,
            null,
            []);

    // The style of the first cell of the row that holds the text (the row's first character).
    private static TextStyle StyleOf(TerminalScreen screen, string text)
    {
        int row = screen.RowOf(text);
        int column = screen.Text(row).IndexOf(text, StringComparison.Ordinal);
        return screen.Cells[row][column].Attribute.Style;
    }
}
