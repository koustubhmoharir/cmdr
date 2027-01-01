using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

/// <summary>
/// The modal window shown while the work of built-in tabs stops, before they close. It closes by itself when the work has ended. Its one button
/// leaves without waiting; Esc and Enter do nothing, so that a second Enter on the question before it does not leave.
/// </summary>
internal sealed class StoppingWorkDialog : Dialog<bool>
{
    private const int MaxWidth = 70;

    private StoppingWorkDialog(IApplication app, string text)
    {
        Title = "Stopping";
        Width = Dim.Func(_ => Math.Min(MaxWidth, app.Screen.Width));

        var label = LiteralLabel.Literal(new Label { X = 1, Y = 0, Width = Dim.Fill(1) });
        label.TextFormatter.WordWrap = true;
        label.Text = text;
        int rows = text.Split('\n').Sum(line => line.Length == 0 ? 1 : TextWidth.Wrap(line, MaxWidth - 4).Count());
        label.Height = Dim.Func(_ => Math.Max(1, Math.Min(rows, app.Screen.Height - 4)));
        Height = Dim.Func(_ => Math.Min(rows + 4, app.Screen.Height));
        Add(label);

        var leave = new Button { Text = "_Leave without waiting" };
        leave.Accepting += (_, e) =>
        {
            e.Handled = true;
            app.RequestStop(this);
        };
        leave.KeyDown += (_, key) => key.Handled = key.Handled || key == Key.Enter;
        AddButton(leave);
        TabRing.Attach(this);
    }

    /// <summary>Shows the window until the work has ended or the user leaves. Nothing is shown when it has ended already.</summary>
    /// <param name="app">The running application.</param>
    /// <param name="text">What is being done, and what leaving means.</param>
    /// <param name="work">The work that stops. It never faults.</param>
    public static void Wait(IApplication app, string text, Task work)
    {
        if (work.IsCompleted)
        {
            return;
        }

        using var dialog = new StoppingWorkDialog(app, text);
        bool closed = false;

        // The continuation runs on a pool thread, so the close is queued for the loop even when the work ends before the window runs.
        _ = work.ContinueWith(
            _ => app.Invoke(() =>
            {
                if (!closed)
                {
                    app.RequestStop(dialog);
                }
            }),
            TaskScheduler.Default);
        app.Run(dialog);
        closed = true;
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key) => key == Key.Esc || key == Key.Enter || base.OnKeyDown(key);
}
