using System.Globalization;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>
/// The problems of a finished job: the first messages, one to a row, and how many more there are. Esc or OK closes it.
/// </summary>
internal sealed class ProblemsDialog : Dialog<bool>, IScopedDialog
{
    /// <summary>The most messages listed. The rest are counted.</summary>
    internal const int MaxListed = 8;

    // The messages are long, since they name a path and a reason, so the dialog takes the width they need and the screen has.
    private const int MinContentWidth = 24;
    private const int MaxContentWidth = 110;

    private ProblemsDialog(IApplication app, string title, IReadOnlyList<FileJobError> errors)
    {
        Title = title;
        int width = Math.Clamp(app.Screen.Width - 4, MinContentWidth, MaxContentWidth);
        string[] lines = Lines(errors, width);
        Width = Math.Clamp(lines.Append(title).Max(TextWidth.Columns), MinContentWidth, width) + 2;
        for (int row = 0; row < lines.Length; row++)
        {
            Add(new Label { X = 0, Y = row, Width = Dim.Fill(), Height = 1, Text = lines[row] });
        }

        Height = lines.Length + 4;
        var ok = new Button { Text = "_OK" };
        ok.Accepting += (_, e) =>
        {
            e.Handled = true;
            Result = true;
            RequestStop();
        };
        AddButton(ok);
        ok.SetFocus();
        TabRing.Attach(this);
    }

    /// <summary>
    /// Shows the problems in the scope of <paramref name="from"/> (see <see cref="DialogScope.Show{TDialog}"/>) and calls <paramref name="closed"/>
    /// when the user closes them.
    /// </summary>
    /// <param name="app">The application the dialog runs in.</param>
    /// <param name="from">The view that shows them, such as the browser. May be <c>null</c> (application-modal).</param>
    /// <param name="title">The title, such as "Copy problems".</param>
    /// <param name="errors">The problems. Nothing is shown for none.</param>
    /// <param name="closed">Runs when the dialog closes.</param>
    internal static void Show(IApplication app, View? from, string title, IReadOnlyList<FileJobError> errors, Action closed)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(closed);
        var dialog = new ProblemsDialog(app, title, errors);
        DialogScope.Show(app, from, dialog, _ => closed());
    }

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }

    /// <summary>The lines shown: the first messages, cut to fit, and "and N more" when some are left out. Pure.</summary>
    internal static string[] Lines(IReadOnlyList<FileJobError> errors, int width)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var lines = errors.Take(MaxListed).Select(error => FilePaths.CutMiddle(error.Message, width)).ToList();
        if (errors.Count > MaxListed)
        {
            lines.Add($"and {(errors.Count - MaxListed).ToString("N0", CultureInfo.InvariantCulture)} more");
        }

        return lines.ToArray();
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            RequestStop();
            return true;
        }

        return base.OnKeyDown(key);
    }
}
