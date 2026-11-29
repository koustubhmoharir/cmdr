using Cfgedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Cfgedit.Tests;

/// <summary>
/// The help dialog that F1 and <c>?</c> open (<see cref="HelpDialog"/>): the same dialog for both keys, the dialog's size and scrolling at 80 by 24
/// and 40 by 12 (no line hidden under the border), its close keys, and that <c>?</c> is text in an open field and in the search bar. The schemas are
/// written beside the documents in a temp folder, as the value helps' are.
/// </summary>
public sealed partial class EditingWindowTests
{
    // A property with 30 allowed values, each with a description: its help is taller than a 24-row screen, so it scrolls.
    private const string ManyValuesSchema = """
        { "type": "object", "properties": { "long": { "type": "string",
          "enum": ["v01", "v02", "v03", "v04", "v05", "v06", "v07", "v08", "v09", "v10", "v11", "v12", "v13", "v14", "v15",
                   "v16", "v17", "v18", "v19", "v20", "v21", "v22", "v23", "v24", "v25", "v26", "v27", "v28", "v29", "v30"],
          "enumDescriptions": ["Value 1.", "Value 2.", "Value 3.", "Value 4.", "Value 5.", "Value 6.", "Value 7.", "Value 8.", "Value 9.",
                   "Value 10.", "Value 11.", "Value 12.", "Value 13.", "Value 14.", "Value 15.", "Value 16.", "Value 17.", "Value 18.",
                   "Value 19.", "Value 20.", "Value 21.", "Value 22.", "Value 23.", "Value 24.", "Value 25.", "Value 26.", "Value 27.",
                   "Value 28.", "Value 29.", "Value 30."] } } }
        """;

    private const string ManyValuesDocument = """{ "long": "other" }""";

    // The bottom-right corner of the dialog's border, drawn on the row the dialog's last content row is above.
    private const char BottomRightCorner = '┛';

    // The keys that close the help dialog, by name (a Key cannot be an InlineData argument).
    private static Key KeyNamed(string name) => name switch
    {
        "Esc" => Key.Esc,
        "Enter" => Key.Enter,
        "F1" => Key.F1,
        "q" => new Key('q'),
        "?" => new Key('?'),
        _ => throw new ArgumentException(name, nameof(name)),
    };

    [Fact]
    public void Question_mark_opens_the_same_help_as_F1_on_a_property()
    {
        OpenedFile file = OpenValues(ValueDocument);
        var f1Titles = new List<string>();
        var f1Drawn = new List<string>();
        var questionTitles = new List<string>();
        var questionDrawn = new List<string>();

        // One window for each key, so that each starts on the port with the same state.
        RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var help = new DialogWatch(app, "the help", view => view is HelpDialog, view => Record(app, view, f1Titles, f1Drawn), null);
                GoTo(w, PortRow);
                Keys(w, Key.F1);
                help.Finish();
            });
        RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var help = new DialogWatch(app, "the help", view => view is HelpDialog, view => Record(app, view, questionTitles, questionDrawn), null);
                GoTo(w, PortRow);
                Keys(w, new Key('?'));
                help.Finish();
            });

        Assert.Equal(["$.port"], f1Titles);
        Assert.Equal(f1Titles, questionTitles);
        Assert.Equal(f1Drawn, questionDrawn);
        Assert.Contains("Type: integer", questionDrawn[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Question_mark_on_an_allowed_value_with_a_description_shows_the_value_help()
    {
        OpenedFile file = OpenValues(ValueDocument);
        var drawn = new List<string>();

        RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var help = new DialogWatch(app, "the help", view => view is HelpDialog, view => Record(app, view, [], drawn), null);
                GoTo(w, ModeRow);
                Keys(w, new Key('?'));
                help.Finish();
            });

        Assert.Single(drawn);
        Assert.Contains("Careful.", drawn[0], StringComparison.Ordinal);
        Assert.DoesNotContain("Allowed values:", drawn[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Question_mark_typed_into_an_open_value_field_is_text_and_opens_no_help()
    {
        OpenedFile file = OpenValues(ValueDocument);

        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (_, w) =>
            {
                GoTo(w, NameRow);
                Keys(w, Key.Enter);
            },
            (app, w) =>
            {
                // The field keeps the ? as text: a help dialog that opened would be found by the watch, and fails the test.
                using var help = new DialogWatch(app, "the help", view => view is HelpDialog, view => view.NewKeyDownEvent(Key.Esc), null);
                EraseField(w, 1);
                Type(w, "x?");
                help.Finish(expectOpened: false);
            },
            (_, w) => Keys(w, Key.Enter));

        Assert.Equal(ValueDocument.Replace("\"name\": \"x\"", "\"name\": \"x?\"", StringComparison.Ordinal), ValueText(session));
    }

    [Fact]
    public void Question_mark_typed_into_the_search_bar_is_the_query_and_opens_no_help()
    {
        OpenedFile file = OpenValues(ValueDocument);

        // The search bar takes the key as its text, so the window never sees it and no help opens: the bar shows the query.
        Session session = RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (_, w) => Keys(w, new Key('/')),
            (_, w) => Type(w, "a?"));

        Assert.StartsWith("Find: a?", session.Screens[^1].Text(BarRow), StringComparison.Ordinal);
    }

    [Fact]
    public void The_help_dialog_at_80_by_24_scrolls_with_the_keys_and_keeps_its_last_line_above_the_border()
    {
        OpenedFile file = OpenSchema(ManyValuesDocument, (ValueSchemaName, ManyValuesSchema));
        TerminalScreen? top = null;
        TerminalScreen? pagedDown = null;
        TerminalScreen? atEnd = null;
        TerminalScreen? backAtStart = null;

        RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                using var help = new DialogWatch(
                    app,
                    "the help",
                    view => view is HelpDialog,
                    view =>
                    {
                        top = TerminalHarness.Snapshot(app, view, 80, 24);
                        view.NewKeyDownEvent(Key.PageDown);
                        pagedDown = TerminalHarness.Snapshot(app, view, 80, 24);
                        view.NewKeyDownEvent(Key.End);
                        atEnd = TerminalHarness.Snapshot(app, view, 80, 24);
                        view.NewKeyDownEvent(Key.Home);
                        backAtStart = TerminalHarness.Snapshot(app, view, 80, 24);
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                GoTo(w, 1);
                Keys(w, Key.F1);
                help.Finish();
            });

        Assert.NotNull(top);
        Assert.NotNull(pagedDown);
        Assert.NotNull(atEnd);
        Assert.NotNull(backAtStart);

        // The dialog fills the screen: the top border on row 0, twenty-one content rows, the bottom border on row 22 and the shadow row 23.
        Assert.Contains("Type: string", top.Text(1), StringComparison.Ordinal);
        Assert.Contains("Allowed values:", Lines(top), StringComparison.Ordinal);
        Assert.Contains(BottomRightCorner, top.Text(22));
        Assert.Contains("Type: string", backAtStart.Text(1), StringComparison.Ordinal);

        // A page down scrolls by the content's height, so the first line shown is no longer the type.
        Assert.DoesNotContain("Type: string", pagedDown.Text(1), StringComparison.Ordinal);
        Assert.Contains(BottomRightCorner, pagedDown.Text(22));

        // At the end, the last line of the help is the last content row, directly above the border: nothing is hidden under it.
        Assert.False(string.IsNullOrWhiteSpace(atEnd.Text(21)), Lines(atEnd));
        Assert.Contains(BottomRightCorner, atEnd.Text(22));
        Assert.Contains("Schema:", Lines(atEnd), StringComparison.Ordinal);
    }

    [Fact]
    public void The_help_dialog_at_40_by_12_leaves_the_last_line_visible_above_the_dialog_border()
    {
        OpenedFile file = OpenValues(ValueDocument);
        TerminalScreen? shown = null;

        RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            40,
            12,
            (app, w) =>
            {
                using var help = new DialogWatch(
                    app,
                    "the help",
                    view => view is HelpDialog,
                    view =>
                    {
                        view.NewKeyDownEvent(Key.End);
                        shown = TerminalHarness.Snapshot(app, view, 40, 12);
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                GoTo(w, PortRow);
                Keys(w, Key.F1);
                help.Finish();
            });

        Assert.NotNull(shown);
        string drawn = Lines(shown);

        // Scrolled to its end, the last content row (row 9) holds the end of the help, and the bottom border is on row 10 with the shadow on row 11.
        Assert.Equal(12, shown.Cells.Count);
        Assert.Contains(BottomRightCorner, shown.Text(10));
        Assert.False(string.IsNullOrWhiteSpace(shown.Text(9)), drawn);
        Assert.Contains("port", shown.Text(9), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Esc")]
    [InlineData("Enter")]
    [InlineData("F1")]
    [InlineData("?")]
    [InlineData("q")]
    public void The_help_dialog_closes_with_Esc_Enter_F1_question_mark_and_q(string closeKey)
    {
        OpenedFile file = OpenValues(ValueDocument);

        RunValues(
            file,
            ValueSession(file),
            new PendingTimers().Schedule,
            80,
            24,
            (app, w) =>
            {
                // The watch closes a dialog that the key leaves open after its time and fails the test, so each key must close it.
                using var help = new DialogWatch(
                    app,
                    "the help",
                    view => view is HelpDialog,
                    view => view.NewKeyDownEvent(KeyNamed(closeKey)),
                    null);
                GoTo(w, PortRow);
                Keys(w, Key.F1);
                help.Finish();
            });
    }

    // The help's title and text as drawn, for a watch that records them; the dialog then closes with Esc.
    private static void Record(IApplication app, View view, List<string> titles, List<string> drawn)
    {
        if (view is HelpDialog dialog)
        {
            titles.Add(dialog.Title);
        }

        drawn.Add(Lines(TerminalHarness.Snapshot(app, view, 80, 24)));
        view.NewKeyDownEvent(Key.Esc);
    }
}
