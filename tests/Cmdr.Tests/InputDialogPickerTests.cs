using System.Reflection;
using System.Runtime.ExceptionServices;
using Cmdr.Tui;
using Cmdr.Core.Session;
using Shared.Processes;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cmdr.Tests;

/// <summary>
/// The pick fields of the input dialog: the popup of the listed values (typing filters it, Down opens it, Up and Down move, Enter, Tab
/// and a click accept, leaving the cursor at the end of the value, Esc closes it), OK accepting only a listed value, a failed listing as
/// free text with its message, and a hidden input with no list.
/// </summary>
[Collection("Terminal GUI")]
public sealed class InputDialogPickerTests
{
    private static readonly InputRequest Scenario = new("scenario", false);
    private static readonly string[] Values = { "alpha", "beta", "Gamma-BETA" };

    [Fact]
    public void Typing_shows_the_matching_values_in_the_listed_order_and_highlights_the_first()
    {
        using var app = Application.Create();
        app.Init("ansi");
        using InputDialog dialog = Create(app, new[] { Scenario }, Choices(Listed(Values)));

        Fields(dialog)[0].Text = "BET";

        Assert.Equal(new[] { "beta", "Gamma-BETA" }, dialog.PopupValues);
        Assert.Equal("beta", dialog.PopupHighlighted);
    }

    [Fact]
    public void Down_on_an_empty_field_shows_the_whole_list_and_Up_and_Down_move_in_it()
    {
        using var app = Application.Create();
        app.Init("ansi");
        using InputDialog dialog = Create(app, new[] { Scenario }, Choices(Listed(Values)));
        TextField field = Fields(dialog)[0];

        Assert.True(field.NewKeyDownEvent(Key.CursorDown));
        Assert.Equal(Values, dialog.PopupValues);
        Assert.Equal("alpha", dialog.PopupHighlighted);

        field.NewKeyDownEvent(Key.CursorDown);
        Assert.Equal("beta", dialog.PopupHighlighted);
        field.NewKeyDownEvent(Key.CursorUp);
        Assert.Equal("alpha", dialog.PopupHighlighted);
        Assert.Equal(string.Empty, field.Text);
    }

    [Fact]
    public void Enter_in_the_popup_puts_the_highlighted_value_in_the_field_and_does_not_press_OK()
    {
        using var app = Application.Create();
        app.Init("ansi");
        using InputDialog dialog = Create(app, new[] { Scenario }, Choices(Listed(Values)));
        TextField field = Fields(dialog)[0];
        field.NewKeyDownEvent(Key.CursorDown);
        field.NewKeyDownEvent(Key.CursorDown);

        Assert.True(field.NewKeyDownEvent(Key.Enter));

        Assert.Equal("beta", field.Text);
        Assert.Equal(field.Text.Length, field.InsertionPoint);
        Assert.Empty(dialog.PopupValues);
        // OK would have accepted this value, so a result means that Enter pressed it.
        Assert.Null(dialog.Result);
    }

    [Fact]
    public void A_click_on_a_row_of_the_popup_puts_the_value_in_the_field_like_Enter_and_does_not_press_OK()
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 40);
        using InputDialog dialog = Create(app, new[] { Scenario }, Choices(Listed(Values)));
        ExceptionDispatchInfo? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                TextField field = Fields(dialog)[0];
                field.SetFocus();
                field.NewKeyDownEvent(Key.CursorDown);
                app.LayoutAndDraw();

                // The second row of the popup, through the application's mouse routing: a press, then the click on release.
                ListView popup = Popup(dialog);
                System.Drawing.Rectangle screen = popup.FrameToScreen();
                var position = new System.Drawing.Point(screen.X + 1, screen.Y + 1 - popup.Viewport.Y);
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = position });
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = position });
                app.LayoutAndDraw();

                Assert.Equal("beta", field.Text);
                Assert.Equal(field.Text.Length, field.InsertionPoint);
                Assert.Empty(dialog.PopupValues);
                Assert.True(field.HasFocus);
                // OK would have accepted this value, so a result means that the click pressed it.
                Assert.Null(dialog.Result);
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                app.RequestStop(dialog);
            }

            return false;
        });
        app.Run(dialog);
        failure?.Throw();
    }

    [Fact]
    public void Tab_in_the_popup_puts_the_highlighted_value_in_the_field()
    {
        using var app = Application.Create();
        app.Init("ansi");
        using InputDialog dialog = Create(app, new[] { Scenario }, Choices(Listed(Values)));
        TextField field = Fields(dialog)[0];
        field.Text = "a";

        Assert.True(field.NewKeyDownEvent(Key.Tab));

        Assert.Equal("alpha", field.Text);
        Assert.Equal(field.Text.Length, field.InsertionPoint);
        Assert.Empty(dialog.PopupValues);
    }

    [Fact]
    public void Esc_closes_the_popup_and_is_taken_only_while_it_is_open()
    {
        using var app = Application.Create();
        app.Init("ansi");
        using InputDialog dialog = Create(app, new[] { Scenario }, Choices(Listed(Values)));
        TextField field = Fields(dialog)[0];
        field.Text = "gam";
        Assert.Single(dialog.PopupValues);

        Assert.True(field.NewKeyDownEvent(Key.Esc));

        Assert.Empty(dialog.PopupValues);
        Assert.Equal("gam", field.Text);
    }

    [Fact]
    public void OK_accepts_a_listed_value_and_refuses_another_one_with_a_message()
    {
        using var app = Application.Create();
        app.Init("ansi");
        using InputDialog dialog = Create(app, new[] { Scenario }, Choices(Listed(Values)));
        TextField field = Fields(dialog)[0];

        field.Text = "delta";
        Assert.False(TryAcceptAnswering(app, dialog, out bool messageShown));
        Assert.True(messageShown);
        Assert.Null(dialog.Result);

        field.Text = "beta";
        Assert.True(TryAccept(dialog));
        Assert.Equal("beta", dialog.Result!["scenario"]);
    }

    [Fact]
    public void An_empty_pick_field_is_refused_unless_the_input_allows_empty()
    {
        using var app = Application.Create();
        app.Init("ansi");
        using (InputDialog required = Create(app, new[] { Scenario }, Choices(Listed(Values))))
        {
            Assert.False(TryAcceptAnswering(app, required, out bool messageShown));
            Assert.True(messageShown);
        }

        using InputDialog optional = Create(app, new[] { new InputRequest("scenario", true) }, Choices(Listed(Values)));
        Assert.True(TryAccept(optional));
        Assert.Equal(string.Empty, optional.Result!["scenario"]);
    }

    [Fact]
    public void A_failed_listing_is_free_text_and_its_message_is_shown_under_the_fields()
    {
        using var app = Application.Create();
        app.Init("ansi");
        using InputDialog dialog = Create(app, new[] { Scenario }, Choices(Failed("listing failed: exited with code 3 (boom)")));
        TextField field = Fields(dialog)[0];

        field.Text = "anything";

        Assert.Empty(dialog.PopupValues);
        Label note = Form(dialog).SubViews.OfType<Label>().Single(label => label.Text.StartsWith("scenario: ", StringComparison.Ordinal));
        Assert.Equal("scenario: listing failed: exited with code 3 (boom)", note.Text);
        Assert.True(TryAccept(dialog));
        Assert.Equal("anything", dialog.Result!["scenario"]);
    }

    [Fact]
    public void A_hidden_input_with_choices_is_masked_free_text_and_shows_no_list()
    {
        using var app = Application.Create();
        app.Init("ansi");
        var hidden = new InputRequest("TOKEN", false, Hidden: true);
        using InputDialog dialog = Create(app, new[] { hidden }, Choices(Listed(Values), "TOKEN"));
        TextField field = Fields(dialog)[0];

        field.Text = "s";
        field.NewKeyDownEvent(Key.CursorDown);

        Assert.True(field.Secret);
        Assert.Empty(dialog.PopupValues);
    }

    [Fact]
    public void A_pick_field_of_20_values_makes_the_dialog_8_rows_taller_and_the_popup_8_rows_below_the_field()
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 40);
        using InputDialog dialog = Create(app, new[] { Scenario }, Choices(Listed(Twenty())));
        dialog.Layout();

        // One field row, the six rows of the frame, and the 8 rows the popup needs.
        Assert.Equal(15, dialog.Frame.Height);

        Fields(dialog)[0].NewKeyDownEvent(Key.CursorDown);

        ListView popup = Popup(dialog);
        Assert.True(popup.Visible);
        Assert.Equal(8, popup.Frame.Height);
        Assert.Equal(1, popup.Frame.Y);
    }

    [Fact]
    public void A_pick_field_of_3_values_makes_the_dialog_3_rows_taller_and_the_popup_3_rows_tall()
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 40);
        using InputDialog dialog = Create(app, new[] { Scenario }, Choices(Listed(Values)));
        dialog.Layout();

        Assert.Equal(10, dialog.Frame.Height);

        Fields(dialog)[0].NewKeyDownEvent(Key.CursorDown);

        Assert.Equal(3, Popup(dialog).Frame.Height);
    }

    [Fact]
    public void The_popup_highlight_is_drawn_in_the_focus_blue_and_differs_from_the_normal_colors()
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 40);
        using InputDialog dialog = Create(app, new[] { Scenario }, Choices(Listed(Values)));

        Scheme scheme = Popup(dialog).GetScheme();

        Assert.Equal(new Color(0x26, 0x4F, 0x78), scheme.Active.Background);
        Assert.Equal(new Color(0xFF, 0xFF, 0xFF), scheme.Active.Foreground);
        Assert.NotEqual(scheme.Normal.Background, scheme.Active.Background);
    }

    [Fact]
    public void Down_past_the_8_visible_rows_scrolls_the_popup_so_the_highlighted_value_stays_visible()
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 40);
        using InputDialog dialog = Create(app, new[] { Scenario }, Choices(Listed(Twenty())));
        dialog.Layout();
        TextField field = Fields(dialog)[0];

        // The first Down opens the popup on the first value; ten more move the highlight to the 11th.
        field.NewKeyDownEvent(Key.CursorDown);
        for (int i = 0; i < 10; i++)
        {
            field.NewKeyDownEvent(Key.CursorDown);
        }

        ListView popup = Popup(dialog);
        Assert.Equal(Twenty()[10], dialog.PopupHighlighted);
        Assert.Equal(8, popup.Viewport.Height);
        Assert.True(popup.Viewport.Y <= 10 && 10 < popup.Viewport.Y + popup.Viewport.Height);
    }

    [Fact]
    public void The_popup_is_placed_above_the_field_when_there_is_more_room_there()
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 12);
        var requests = new List<InputRequest>();
        for (int i = 0; i < 6; i++)
        {
            requests.Add(new InputRequest($"input{i}", false));
        }

        requests.Add(Scenario);
        using InputDialog dialog = Create(app, requests, Choices(Listed(Twenty())));
        dialog.Layout();

        // The last field is row 6, with 6 rows above it and 1 or 0 below: the popup takes the 6 rows above, and ends on the row above it.
        TextField field = Fields(dialog)[6];
        field.NewKeyDownEvent(Key.CursorDown);

        ListView popup = Popup(dialog);
        Assert.True(popup.Visible);
        Assert.Equal(6, popup.Frame.Height);
        Assert.Equal(6, popup.Frame.Y + popup.Frame.Height);
    }

    [Fact]
    public void The_matching_parts_of_a_value_are_drawn_bold_and_underlined_and_the_rest_is_not()
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(30, 3);
        string[] values = { "beta", "Gamma-BETA" };
        var list = new ListView { X = 0, Y = 0, Width = 20, Height = 2, CanFocus = false, Source = new ChoiceListSource(values, "BET") };
        list.SelectedItem = 0;
        var window = new Window { X = 0, Y = 0, Width = 30, Height = 3, BorderStyle = LineStyle.None };
        window.Add(list);

        string[] rows = Array.Empty<string>();
        var styles = new TextStyle[2][];
        app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
        {
            list.SetNeedsDraw();
            app.LayoutAndDraw();
            var driver = app.Driver!;
            for (int r = 0; r < 2; r++)
            {
                var text = new System.Text.StringBuilder();
                styles[r] = new TextStyle[20];
                for (int c = 0; c < 20; c++)
                {
                    Cell cell = driver.Contents![r, c];
                    text.Append(cell.Grapheme);
                    styles[r][c] = cell.Attribute?.Style ?? TextStyle.None;
                }

                rows = rows.Append(text.ToString().TrimEnd()).ToArray();
            }

            app.RequestStop(window);
            return false;
        });
        app.Run(window);

        Assert.Equal(new[] { "beta", "Gamma-BETA" }, rows);

        // Each row's plain style is the style of a column that does not match; a matched column is that style with bold and underline.
        // "beta": the first three columns match. "Gamma-BETA": columns 6 to 8 match.
        AssertMarked(styles[0], 0, 3, 20);
        AssertMarked(styles[1], 6, 9, 20);
    }

    /// <summary>The columns from <paramref name="from"/> to <paramref name="to"/> are the plain style with bold and underline, the others the plain style.</summary>
    private static void AssertMarked(TextStyle[] row, int from, int to, int width)
    {
        const TextStyle Mark = TextStyle.Bold | TextStyle.Underline;
        TextStyle plain = row[width - 1];
        for (int c = 0; c < width; c++)
        {
            TextStyle expected = c >= from && c < to ? plain | Mark : plain;
            Assert.True(expected == row[c], $"column {c}: expected {expected}, drawn {row[c]}");
        }
    }

    [Fact]
    public void The_match_ranges_are_every_case_insensitive_occurrence_and_none_for_empty_text()
    {
        Assert.Equal(new[] { (6, 3) }, ChoiceListSource.MatchRanges("Gamma-BETA", "bet"));
        Assert.Equal(new[] { (0, 2), (2, 2) }, ChoiceListSource.MatchRanges("aaaa", "aa"));
        Assert.Empty(ChoiceListSource.MatchRanges("beta", string.Empty));
        Assert.Empty(ChoiceListSource.MatchRanges("beta", "delta"));
    }

    private static string[] Twenty() => Enumerable.Range(1, 20).Select(i => $"value{i:00}").ToArray();

    private static ListView Popup(InputDialog dialog) => (ListView)Member(dialog, "_popup");

    private static InputDialog Create(
        IApplication app,
        IReadOnlyList<InputRequest> requests,
        IReadOnlyDictionary<string, InputChoicesOutcome> choices)
    {
        ConstructorInfo constructor = typeof(InputDialog).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        return (InputDialog)constructor.Invoke(new object?[] { app, "test", requests, choices });
    }

    /// <summary>The outcomes by input name: one for the scenario input, or for the name given.</summary>
    private static Dictionary<string, InputChoicesOutcome> Choices(InputChoicesOutcome outcome, string name = "scenario") =>
        new(StringComparer.Ordinal) { [name] = outcome };

    // The outcomes are built as the session builds them (the constructors are internal to Cmdr.Core).
    private static InputChoicesOutcome Listed(params string[] values) =>
        (InputChoicesOutcome)Factory("Listed", new object[] { values });

    private static InputChoicesOutcome Failed(string failure) => (InputChoicesOutcome)Factory("Failed", new object[] { failure });

    private static object Factory(string name, object[] arguments) =>
        typeof(InputChoicesOutcome).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, arguments)!;

    private static TextField[] Fields(InputDialog dialog) => (TextField[])Member(dialog, "_fields");

    private static View Form(InputDialog dialog) => (View)Member(dialog, "_form");

    private static object Member(InputDialog dialog, string name) =>
        typeof(InputDialog).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(dialog)!;

    /// <summary>OK's own validation, as the button runs it (see <c>InputDialog.TryAccept</c>). A valid set of values returns true, with the result set.</summary>
    private static bool TryAccept(InputDialog dialog) =>
        (bool)typeof(InputDialog).GetMethod("TryAccept", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(dialog, null)!;

    /// <summary>
    /// <see cref="TryAccept"/> with an error message box expected: a timer answers the message box, and <paramref name="messageShown"/> says
    /// whether one was shown.
    /// </summary>
    private static bool TryAcceptAnswering(IApplication app, InputDialog dialog, out bool messageShown)
    {
        bool shown = false;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is Dialog box && !ReferenceEquals(box, dialog))
            {
                shown = true;
                box.Buttons.First().InvokeCommand(Command.Accept);
                return false;
            }

            return true;
        });
        bool accepted = TryAccept(dialog);
        messageShown = shown;
        return accepted;
    }
}
