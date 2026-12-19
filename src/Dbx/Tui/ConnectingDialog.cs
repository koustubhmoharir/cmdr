using Dbx.Core;
using Dbx.Core.Connections;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

/// <summary>
/// What a connection attempt ended with: the test result, or the error message, or neither when the user cancelled.
/// </summary>
/// <param name="Result">The result of a successful test, or <c>null</c>.</param>
/// <param name="Error">The message of a failed test, or <c>null</c>. Never holds a secret.</param>
internal sealed record ConnectingOutcome(ConnectionTestResult? Result, string? Error)
{
    /// <summary>The outcome of a cancelled attempt: no result and no error.</summary>
    public static ConnectingOutcome Cancelled { get; } = new(null, null);

    /// <summary>Whether the attempt was cancelled (by the user, or by the dialog closing before the attempt ended).</summary>
    public bool IsCancelled => Result is null && Error is null;
}

/// <summary>
/// The modal window shown while a connection is tested or opened: <c>Connecting to &lt;name&gt;…</c> with Cancel, which Esc also presses. It stays
/// until the attempt has ended; the cancel is then reported as cancelled, even when the attempt had just succeeded, because the user asked for
/// it. <see cref="Run"/> is the way to use it: it starts the work on a background task and closes the window on the UI thread when the task ends.
/// </summary>
internal sealed class ConnectingDialog : Dialog<ConnectingOutcome>
{
    // The width of the window in columns, and the most it takes; the window is narrower on a narrow screen.
    private const int MaxWidth = 60;

    private readonly IApplication _app;
    private readonly CancellationTokenSource _cancel;
    private readonly Label _text;
    private bool _cancelRequested;

    // Set by Run once the window has returned: an attempt that ends after that changes nothing.
    private bool _closed;

    /// <summary>Creates the window. It is shown when it is run.</summary>
    /// <param name="app">The running application. The window stops it.</param>
    /// <param name="connectionName">The name of the connection, shown in the text.</param>
    /// <param name="cancel">Cancelled by Cancel and Esc; the attempt stops when it sees the cancel.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public ConnectingDialog(IApplication app, string connectionName, CancellationTokenSource cancel)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(connectionName);
        ArgumentNullException.ThrowIfNull(cancel);
        _app = app;
        _cancel = cancel;

        Title = "Connect";
        Width = Dim.Func(_ => Math.Min(MaxWidth, app.Screen.Width));
        Height = Dim.Func(_ => Math.Min(6, app.Screen.Height));

        _text = LiteralLabel.Literal(new Label { X = 1, Y = 0, Width = Dim.Fill(1), Height = 2 });
        _text.TextFormatter.WordWrap = true;
        _text.Text = $"Connecting to {connectionName}…";
        Add(_text);

        var cancelButton = new Button { Text = "_Cancel" };
        cancelButton.Accepting += (_, e) =>
        {
            e.Handled = true;
            RequestCancel();
        };
        AddButton(cancelButton);
        DefaultButtonIndex = 0;
        TabRing.Attach(this);
    }

    /// <summary>True once the attempt has ended and the window has been closed by <see cref="Finish"/>.</summary>
    public bool Finished { get; private set; }

    /// <summary>The outcome. Cancelled until the attempt has ended.</summary>
    public ConnectingOutcome Outcome { get; private set; } = ConnectingOutcome.Cancelled;

    /// <summary>The text shown, as it is now.</summary>
    internal string ShownText => _text.Text;

    /// <summary>
    /// Runs an attempt in a window: <paramref name="work"/> runs on a background task, and the window closes on the UI thread when it has
    /// ended. Returns when the window has closed.
    /// </summary>
    /// <param name="app">The running application.</param>
    /// <param name="connectionName">The name of the connection, shown in the window.</param>
    /// <param name="work">The attempt, given the token that Cancel sets.</param>
    /// <returns>The outcome of the attempt.</returns>
    public static ConnectingOutcome Run(IApplication app, string connectionName, Func<CancellationToken, Task<ConnectionTestResult>> work)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(work);
        var cancel = new CancellationTokenSource();
        using var dialog = new ConnectingDialog(app, connectionName, cancel);
        Task<ConnectionTestResult> attempt = Task.Run(() => work(cancel.Token), cancel.Token);

        // The attempt ends on a thread-pool thread. Invoke queues the close for the UI thread, which runs it in the window's loop, even when
        // the attempt has ended before the window runs.
        _ = attempt.ContinueWith(_ => app.Invoke(() => dialog.Finish(attempt)), TaskScheduler.Default);
        app.Run(dialog);
        dialog._closed = true;

        // A window closed before its attempt ended cancels the attempt, and a result that comes later is dropped: nobody reads it.
        if (!attempt.IsCompleted)
        {
            cancel.Cancel();
        }

        return dialog.Outcome;
    }

    /// <summary>Cancels the attempt and says so. A second cancel does nothing. Call on the UI thread.</summary>
    public void RequestCancel()
    {
        if (Finished || _cancelRequested)
        {
            return;
        }

        _cancelRequested = true;
        _cancel.Cancel();
        _text.Text = "Cancelling…";
    }

    /// <summary>
    /// Closes the window with the outcome of the attempt that has ended. A cancel requested before the end makes the outcome cancelled. A call
    /// after the window has closed does nothing, so a late result is dropped. Call on the UI thread.
    /// </summary>
    /// <param name="attempt">The attempt, which has ended.</param>
    public void Finish(Task<ConnectionTestResult> attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (Finished || _closed)
        {
            return;
        }

        Finished = true;
        Outcome = _cancelRequested ? ConnectingOutcome.Cancelled : OutcomeOf(attempt);
        Result = Outcome;
        _app.RequestStop(this);
    }

    /// <summary>
    /// Esc cancels as Cancel does. It is handled here, so that the dialog's own Esc does not close the window before the attempt has ended.
    /// </summary>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            RequestCancel();
            return true;
        }

        return base.OnKeyDown(key);
    }

    /// <summary>The text of a result, as the dialogs show it: the data source, the database, the server version and the time of the test.</summary>
    /// <param name="result">The result.</param>
    public static string Describe(ConnectionTestResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        string seconds = result.Elapsed.TotalSeconds.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        return $"Connected to {result.DataSource}/{result.Database}: {result.ServerVersion} ({seconds} s)";
    }

    // The outcome of a finished attempt. A DbxException's message is the one the user reads; any other exception shows only its type name.
    private static ConnectingOutcome OutcomeOf(Task<ConnectionTestResult> attempt)
    {
        try
        {
            return new ConnectingOutcome(attempt.GetAwaiter().GetResult(), null);
        }
        catch (OperationCanceledException)
        {
            return ConnectingOutcome.Cancelled;
        }
        catch (DbxException ex)
        {
            return new ConnectingOutcome(null, ex.Message);
        }
        catch (Exception ex)
        {
            return new ConnectingOutcome(null, $"unexpected error: {ex.GetType().Name}");
        }
    }
}
