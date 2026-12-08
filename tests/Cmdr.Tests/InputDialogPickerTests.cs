using System.Reflection;
using Cmdr.Tui;
using Cmdr.Core.Session;
using Shared.Processes;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cmdr.Tests;

/// <summary>
/// The pick fields of the input dialog: the popup of the listed values (typing filters it, Down opens it, Up and Down move, Enter and Tab accept,
/// Esc closes it), OK accepting only a listed value, a failed listing as free text with its message, and a hidden input with no list.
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
        Assert.Empty(dialog.PopupValues);
        // OK would have accepted this value, so a result means that Enter pressed it.
        Assert.Null(dialog.Result);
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
