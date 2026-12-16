using Logvu.Core.Filter;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Logvu.Tui;

/// <summary>
/// The result of the filter editor: the filter to apply, or <c>null</c> when the editor was left empty, which means no filter. A cancelled
/// editor gives no result at all.
/// </summary>
/// <param name="Filter">The filter, or <c>null</c> for no filter.</param>
internal sealed record FilterEdit(EventFilter? Filter);

/// <summary>
/// The filter editor: the minimum level, the file name, the text with its options, the time interval and the field predicates,
/// all ANDed. It is pre-filled from the active filter. <b>Apply</b> validates the fields and gives the filter; an invalid field shows a
/// message that names it, and the editor stays open. <b>Clear</b> empties the fields and stays open, so the user may still cancel. <b>Cancel</b>
/// and Esc end without a result.
/// </summary>
/// <remarks>
/// The buttons are <b>Clear</b>, <b>Cancel</b> and <b>Apply</b>. Terminal.Gui makes the last button the default, and Enter must mean Apply, the
/// action the user started the editor for.
/// </remarks>
internal sealed class FilterDialog : Dialog<FilterEdit>, IScopedDialog
{
    // The level row is about 60 columns wide, so the editor takes the full width of an 80-column terminal.
    private const int DialogWidth = 80;
    private const int LabelWidth = 17;
    private const int FieldWidth = 56;
    private const int PredicateRows = 4;

    // The rows of the content, from the top: a row per field, the text options on their own row, and two hint rows. The dialog's
    // button area is below them, so the content height is the number of rows the form needs.
    private const int ContentRows = 12;
    private const int ButtonAreaRows = 5;

    private readonly IApplication _app;
    private readonly TimeZoneInfo _zone;
    private readonly Func<DateTimeOffset> _clock;
    private readonly OptionSelector _level;
    private readonly TextField _file;
    private readonly TextField _text;
    private readonly CheckBox _caseSensitive;
    private readonly CheckBox _regex;
    private readonly CheckBox _wholeWord;
    private readonly TextField _from;
    private readonly TextField _to;
    private readonly TextArea _predicates;

    /// <summary>Creates the editor, pre-filled from the active filter. Its fields are shown when it runs.</summary>
    /// <param name="app">The application, for the message boxes and the screen size.</param>
    /// <param name="active">The active filter, or <c>null</c> for an empty editor.</param>
    /// <param name="zone">The zone the times are typed in and shown in.</param>
    /// <param name="clock">The current instant, for a time of today. The system clock by default.</param>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="active"/> and <paramref name="clock"/> is <c>null</c>.</exception>
    internal FilterDialog(IApplication app, EventFilter? active, TimeZoneInfo zone, Func<DateTimeOffset>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(zone);
        _app = app;
        _zone = zone;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        Title = $"Filter ({zone.Id})";
        Width = Math.Min(DialogWidth, app.Screen.Width);
        Height = Math.Min(ContentRows + ButtonAreaRows, app.Screen.Height);

        FilterInput input = FilterForm.InputOf(active, zone);

        // Row 0: the minimum level, one row of options changed with the arrow keys. Typing does not change it, and it is one Tab stop.
        _level = new OptionSelector
        {
            X = LabelWidth,
            Y = 0,
            Orientation = Terminal.Gui.ViewBase.Orientation.Horizontal,
            Labels = FilterForm.LevelChoices.Select(choice => choice.Label).ToList(),
            Value = FilterForm.LevelIndex(input.MinLevel),
        };

        // The options are reached with the arrow keys, so the selector is the only Tab stop of the row. Moving the focus to an option
        // chooses it: the arrow keys change the level, and no other key does.
        CheckBox[] options = _level.SubViews.OfType<CheckBox>().ToArray();
        for (int index = 0; index < options.Length; index++)
        {
            int chosen = index;
            options[index].TabStop = TabBehavior.NoStop;
            options[index].HasFocusChanged += (_, _) =>
            {
                if (options[chosen].HasFocus)
                {
                    _level.Value = chosen;
                }
            };
        }

        _file = Field(LabelWidth, 1, input.File);
        _text = Field(LabelWidth, 2, input.Text);

        // Row 3: the three text options, each a check box.
        _caseSensitive = Check("Case-sensitive", LabelWidth, 3, input.CaseSensitive);
        _regex = Check("Regex", LabelWidth + 21, 3, input.Regex);
        _wholeWord = Check("Whole word", LabelWidth + 33, 3, input.WholeWord);

        _from = Field(LabelWidth, 4, input.From);
        _to = Field(LabelWidth, 5, input.To);

        // Rows 6 to 9: the predicates, one per line.
        _predicates = new TextArea
        {
            X = LabelWidth,
            Y = 6,
            Width = FieldWidth,
            Height = PredicateRows,
            Text = input.Predicates,
        };

        // The controls are added in the order of the form, top to bottom and left to right: that is the Tab order.
        View[] root =
        {
            Caption("Minimum level", 0, 0), _level,
            Caption(FilterForm.FieldLabels.File, 0, 1), _file,
            Caption(FilterForm.FieldLabels.Text, 0, 2), _text,
            _caseSensitive, _regex, _wholeWord,
            Caption(FilterForm.FieldLabels.From, 0, 4), _from,
            Caption(FilterForm.FieldLabels.To, 0, 5), _to,
            Caption(FilterForm.FieldLabels.Predicates, 0, 6), _predicates,
            Caption("Times: yyyy-MM-dd HH:mm[:ss], or HH:mm[:ss] for today.", 0, 10),
            Caption("Fields: path equals|prefix|suffix|contains value, one per line.", 0, 11),
        };
        Add(root);

        // Focusing the selector chooses the option it focuses, so the pre-filled level is set after the focus has moved.
        _level.SetFocus();
        _level.Value = FilterForm.LevelIndex(input.MinLevel);

        // Buttons in the order Clear, Cancel, Apply. Clear and Cancel handle their own accept, so it does not reach OnAccepting, which is Apply.
        var clear = new Button { Text = "_Clear" };
        var cancel = new Button { Text = "_Cancel" };
        var apply = new Button { Text = "_Apply" };
        clear.Accepting += (_, e) =>
        {
            e.Handled = true;
            Clear();
        };
        cancel.Accepting += (_, e) =>
        {
            e.Handled = true;
            RequestStop();
        };
        AddButton(clear);
        AddButton(cancel);
        AddButton(apply);

        // Terminal.Gui makes the last button added the default; Enter must mean Apply.
        apply.IsDefault = true;
        clear.IsDefault = false;
        cancel.IsDefault = false;
        TabRing.Attach(this);
    }

    /// <summary>
    /// Shows the editor pre-filled from the active filter, in the tab of <paramref name="from"/>. <paramref name="done"/> receives what was
    /// applied: a result with the filter (or <c>null</c> for no filter), or <c>null</c> when the editor was cancelled.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that opens the editor, such as the timeline. May be <c>null</c>: then it runs application-modally.</param>
    /// <param name="active">The active filter, or <c>null</c>.</param>
    /// <param name="zone">The zone the times are in.</param>
    /// <param name="done">Receives the result when the editor closes.</param>
    public static void Ask(IApplication app, View? from, EventFilter? active, TimeZoneInfo zone, Action<FilterEdit?> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(done);
        DialogScope.Show(app, from, new FilterDialog(app, active, zone), dialog => done(dialog.Result));
    }

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }

    /// <summary>The input as the fields hold it now.</summary>
    internal FilterInput Input() => new(
        FilterForm.LevelAt(_level.Value),
        _file.Text,
        _from.Text,
        _to.Text,
        _text.Text,
        _caseSensitive.Value == CheckState.Checked,
        _wholeWord.Value == CheckState.Checked,
        _regex.Value == CheckState.Checked,
        _predicates.Text);

    /// <summary>
    /// Validates the fields and builds the edit. Returns <c>true</c> with the edit when they are valid; otherwise <c>false</c> with the message
    /// that names the field that is wrong. Nothing is changed by a call.
    /// </summary>
    /// <param name="edit">The edit when valid, otherwise <c>null</c>.</param>
    /// <param name="error">The message when invalid, otherwise <c>null</c>.</param>
    internal bool TryRead(out FilterEdit? edit, out string? error)
    {
        try
        {
            FilterSpec spec = FilterForm.Build(Input(), _zone, _clock());
            var filter = new EventFilter(spec);
            edit = new FilterEdit(filter.IsEmpty ? null : filter);
            error = null;
            return true;
        }
        catch (FilterInputException ex)
        {
            error = $"{ex.Field}: {ex.Message}";
        }
        catch (ArgumentException ex)
        {
            error = $"Filter: {ex.Message}";
        }

        edit = null;
        return false;
    }

    /// <summary>Empties every field: the level is any, the text options are off, and the file name, times and predicates are blank.</summary>
    internal void Clear()
    {
        _level.Value = FilterForm.LevelIndex(null);
        _file.Text = string.Empty;
        _text.Text = string.Empty;
        _caseSensitive.Value = CheckState.UnChecked;
        _regex.Value = CheckState.UnChecked;
        _wholeWord.Value = CheckState.UnChecked;
        _from.Text = string.Empty;
        _to.Text = string.Empty;
        _predicates.Text = string.Empty;
    }

    /// <summary>Apply, or Enter in a field: validate, and close with the edit only when the fields are valid.</summary>
    protected override bool OnAccepting(CommandEventArgs args)
    {
        args.Handled = true;
        if (TryRead(out FilterEdit? edit, out string? error))
        {
            Result = edit;
            RequestStop();
        }
        else
        {
            // The message stacks over the editor, in its tab, and the focus returns to the field that is wrong when it closes.
            Confirm.Error(_app, this, "Filter", error!);
        }

        return true;
    }

    private static Label Caption(string text, int x, int y) => new() { Text = text, X = x, Y = y };

    private static TextField Field(int x, int y, string text) => new()
    {
        X = x,
        Y = y,
        Width = FieldWidth,
        Text = text,
    };

    private static CheckBox Check(string text, int x, int y, bool value) => new()
    {
        X = x,
        Y = y,
        Text = text,
        Value = value ? CheckState.Checked : CheckState.UnChecked,
    };
}
