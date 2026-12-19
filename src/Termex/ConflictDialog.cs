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
        var fields = InfoFields(conflict, CultureInfo.CurrentCulture, dateFormat);
        int preferred = Math.Clamp(fields.Max(f => TextWidth.Columns(f.Value) + (f.Label.Length > 0 ? 10 : 0)), ContentWidth, 86);
        Width = Dim.Func(_ => Math.Min(preferred + 2, SuperView?.Viewport.Width ?? App!.Screen.Width));
        Height = 12;

        int row = 0;
        foreach (DialogField field in fields)
        {
            Add(new FieldRow(10, field) { X = 0, Y = row, Width = Dim.Fill(), Height = 1 });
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

    /// <summary>Fields above the choices, with matching columns for the two items.</summary>
    internal static IReadOnlyList<DialogField> InfoFields(FileConflict conflict, CultureInfo culture, string? dateFormat)
    {
        ArgumentNullException.ThrowIfNull(conflict);
        ArgumentNullException.ThrowIfNull(culture);
        var runs = ModifiedText.Split(ModifiedText.Pattern(dateFormat, culture));
        string? sourceSize = conflict.SourceSize is { } sourceBytes ? ByteSize.Format(sourceBytes, culture) : null;
        string? targetSize = conflict.TargetSize is { } targetBytes ? ByteSize.Format(targetBytes, culture) : null;
        int sizeWidth = Math.Max(TextWidth.Columns(sourceSize ?? ""), TextWidth.Columns(targetSize ?? ""));
        var fields = new List<DialogField> { new("", conflict.Target, conflict.TargetIsFolder ? FieldKind.Folder : FieldKind.File) };
        void AddItem(string label, string? size, DateTime? modified)
        {
            if (size is null && modified is null) return;
            string date = modified is { } value ? ModifiedText.Format(value, runs, culture) : "";
            string text = sizeWidth > 0 && date.Length > 0
                ? TextWidth.Fit(size ?? "", sizeWidth) + "  " + date
                : size ?? date;
            fields.Add(new DialogField(label, text));
        }
        AddItem("New", sourceSize, conflict.SourceModified);
        AddItem("Existing", targetSize, conflict.TargetModified);
        if (!conflict.CanOverwrite)
            fields.Add(new DialogField("", conflict.IsFolderInvolved ? "A folder cannot be overwritten." : "Source and target are the same file.", FieldKind.Warning));
        return fields;
    }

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
