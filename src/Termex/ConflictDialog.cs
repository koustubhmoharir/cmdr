using System.Globalization;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>
/// The question of a conflict: the target that is taken, the size and the date of both, and the choices as a list of buttons, one to a row. The first
/// choice is selected. Enter or a click picks one; Esc leaves the question unanswered. The buttons have no letter keys, so a letter typed by accident
/// picks nothing.
/// </summary>
internal sealed class ConflictDialog : Dialog<ConflictAnswer?>, IScopedDialog
{
    /// <summary>The width of the dialog's content, inside its frame.</summary>
    internal const int ContentWidth = 38;

    private readonly List<Button> _buttons = [];

    private ConflictDialog(FileConflict conflict, string? dateFormat)
    {
        Title = "Already exists";
        Width = ContentWidth + 2;
        Height = 12;

        int row = 0;
        foreach (string line in InfoLines(conflict, CultureInfo.CurrentCulture, dateFormat))
        {
            Add(new Label { X = 0, Y = row, Width = Dim.Fill(), Height = 1, Text = line });
            row++;
        }

        foreach ((string label, ConflictAnswer answer) in Choices(conflict))
        {
            var button = new Button { X = 0, Y = row, Width = Dim.Fill(), Text = label };
            button.Accepting += (_, e) =>
            {
                e.Handled = true;
                Result = answer;
                RequestStop();
            };
            _buttons.Add(button);
            Add(button);
            row++;
        }

        Initialized += (_, _) => _buttons[0].SetFocus();
        TabRing.Attach(this);
    }

    /// <summary>
    /// Shows the question in the scope of <paramref name="from"/> (see <see cref="DialogScope.Show{TDialog}"/>) and gives the answer to
    /// <paramref name="done"/> when it closes, or null when it is left unanswered.
    /// </summary>
    /// <param name="app">The application the dialog runs in.</param>
    /// <param name="from">The view that asks, such as the browser. May be <c>null</c> (application-modal).</param>
    /// <param name="conflict">The conflict.</param>
    /// <param name="dateFormat">The date format of the modified times (see <see cref="ModifiedText"/>), or null for Automatic.</param>
    /// <param name="done">Receives the answer, or null when the question is left unanswered.</param>
    internal static void Ask(IApplication app, View? from, FileConflict conflict, string? dateFormat, Action<ConflictAnswer?> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(conflict);
        ArgumentNullException.ThrowIfNull(done);
        var dialog = new ConflictDialog(conflict, dateFormat);
        DialogScope.Show(app, from, dialog, closed => done(closed.Result));
    }

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }

    /// <summary>
    /// The choices of a conflict, in the order shown, with the answer each one gives. The overwrite choices are left out where the target cannot be
    /// overwritten. Pure.
    /// </summary>
    internal static IReadOnlyList<(string Label, ConflictAnswer Answer)> Choices(FileConflict conflict)
    {
        ArgumentNullException.ThrowIfNull(conflict);
        var choices = new List<(string, ConflictAnswer)>
        {
            ("Skip", new ConflictAnswer(ConflictChoice.Skip, false)),
        };
        if (conflict.CanOverwrite) choices.Add(("Overwrite", new ConflictAnswer(ConflictChoice.Overwrite, false)));
        choices.Add(("Keep both", new ConflictAnswer(ConflictChoice.KeepBoth, false)));
        choices.Add(("Skip all", new ConflictAnswer(ConflictChoice.Skip, true)));
        if (conflict.CanOverwrite) choices.Add(("Overwrite all", new ConflictAnswer(ConflictChoice.Overwrite, true)));
        choices.Add(("Keep both all", new ConflictAnswer(ConflictChoice.KeepBoth, true)));
        choices.Add(("Cancel", new ConflictAnswer(ConflictChoice.Cancel, false)));
        return choices;
    }

    /// <summary>
    /// The lines above the choices: the target path cut to fit, the new and the existing item's size and date when they are known, and why the target
    /// cannot be overwritten. The dates are in the date format (see <see cref="ModifiedText.Pattern"/>). Each line fits the content width. Pure apart from
    /// the culture.
    /// </summary>
    /// <param name="dateFormat">The date format, which must be usable (see <see cref="ModifiedText.Problem"/>), or null for Automatic.</param>
    internal static IReadOnlyList<string> InfoLines(FileConflict conflict, CultureInfo culture, string? dateFormat)
    {
        ArgumentNullException.ThrowIfNull(conflict);
        ArgumentNullException.ThrowIfNull(culture);
        IReadOnlyList<ModifiedRun> runs = ModifiedText.Split(ModifiedText.Pattern(dateFormat, culture));
        var lines = new List<string> { FilePaths.CutMiddle(conflict.Target, ContentWidth) };
        if (Describe(conflict.SourceSize, conflict.SourceModified, runs, culture) is { } source) lines.Add(Fit($"New: {source}"));
        if (Describe(conflict.TargetSize, conflict.TargetModified, runs, culture) is { } target) lines.Add(Fit($"Existing: {target}"));
        if (!conflict.CanOverwrite)
        {
            lines.Add(Fit(conflict.IsFolderInvolved ? "A folder cannot be overwritten." : "The target is the source, so it cannot be overwritten."));
        }

        return lines;
    }

    // The size and the date of an item, each when it is known: a folder and a link have no size, and an unreadable path has no date.
    private static string? Describe(long? size, DateTime? modified, IReadOnlyList<ModifiedRun> runs, CultureInfo culture)
    {
        var parts = new List<string>();
        if (size is { } bytes) parts.Add(ByteSize.Format(bytes, culture));
        if (modified is { } date) parts.Add(ModifiedText.Format(date, runs, culture));
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    private static string Fit(string text) => TextWidth.Truncate(text, ContentWidth);

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            RequestStop();
            return true;
        }

        if (key == Key.CursorDown || key == Key.CursorUp)
        {
            int index = _buttons.FindIndex(button => button.HasFocus);
            int next = Math.Clamp(index + (key == Key.CursorDown ? 1 : -1), 0, _buttons.Count - 1);
            _buttons[next].SetFocus();
            return true;
        }

        return base.OnKeyDown(key);
    }
}
