using Cfgedit.Core;
using Cfgedit.Tui;
using Logvu.Core.Config;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Logvu.Tui;

/// <summary>
/// Loads the configs of logvu for its editor and its timeline: a config with an <c>envScript</c> runs the script under a wait dialog, and the
/// folder of the script is trusted, or asked about, first. The trusted folders and the options of the hosted editor are given here too.
/// </summary>
internal static class LogvuHost
{
    /// <summary>Added to the message of a config that does not load when its file exists: F4 is the way to fix it.</summary>
    internal const string EditConfigHint = " Press F4 to edit it.";

    /// <summary>
    /// Loads a config, and calls <paramref name="done"/> with the config, or with the message to show when it does not load. A config with an
    /// <c>envScript</c> runs it under an <see cref="EnvScriptWaitDialog"/>, so the window stays responsive and Esc or Cancel can stop the script.
    /// A cancel gives no value and no message. The wait dialog and the notice about an unsaved trust are shown in the tab of
    /// <paramref name="from"/>; with no tab (<c>null</c>), they run application-modally and <paramref name="done"/> is called before this returns.
    /// </summary>
    /// <param name="app">The running application, which the dialogs run on.</param>
    /// <param name="from">The view of the tab that loads the config, or <c>null</c>.</param>
    /// <param name="path">The config file to load.</param>
    /// <param name="trust">Decides whether the config's script may run, asking the user when its folder is not trusted.</param>
    /// <param name="done">Receives the config, or the message of the error, or nothing when the load was cancelled or the script is not trusted.</param>
    /// <param name="onShown">Called with the wait dialog before it is shown, when there is one. A test seam.</param>
    /// <param name="notify">Shows (title, message) and calls the closed callback when a trust could not be saved. An error box by default. A test seam.</param>
    /// <remarks>A script that the user does not trust is not run and gives no value and no message, as a cancelled script does.</remarks>
    internal static void TryLoad(
        IApplication app,
        View? from,
        string path,
        EnvScriptTrust trust,
        Action<(LogvuConfig? Value, string? Error)> done,
        Action<EnvScriptWaitDialog>? onShown = null,
        Action<string, string, Action>? notify = null)
    {
        ArgumentNullException.ThrowIfNull(done);

        LogvuConfigFile file;
        try
        {
            file = LogvuConfigFile.Read(path);
        }
        catch (LogvuConfigException ex)
        {
            done((null, ex.Message));
            return;
        }

        if (!file.HasEnvScript)
        {
            // Completes at once without a script, so waiting for it blocks for no time.
            done(ResolveNow(file));
            return;
        }

        // The decision comes to Decided, once: at once, or when the question is answered. An IOException before the question is asked (the
        // folder cannot be found) is the load's error; one after the decision is not, so it propagates.
        bool decided = false;
        void Decided(TrustDecision decision)
        {
            decided = true;
            if (decision == TrustDecision.Declined)
            {
                done((null, null));
                return;
            }

            if (decision == TrustDecision.RunUnsaved)
            {
                Action<string, string, Action> show = notify ?? ((title, message, closed) => Confirm.Error(app, from, title, message, closed));
                show("Trust folder", UnsavedTrustMessage, () => ResolveWithWait(app, from, file, onShown, done));
                return;
            }

            ResolveWithWait(app, from, file, onShown, done);
        }

        try
        {
            trust.Permit(file, Decided);
        }
        catch (IOException ex) when (!decided)
        {
            done((null, ex.Message));
        }
    }

    /// <summary>What the user is told when a trust cannot be saved: the script runs this time, and the folder is asked about again.</summary>
    internal const string UnsavedTrustMessage =
        "The trust could not be saved, so the script runs this time only. logvu will ask again the next time this folder is opened.";

    // Resolves a config without a script, which completes at once: the config, or the message of the error.
    private static (LogvuConfig? Value, string? Error) ResolveNow(LogvuConfigFile file)
    {
        try
        {
            return (file.ResolveAsync(CancellationToken.None).GetAwaiter().GetResult(), null);
        }
        catch (LogvuConfigException ex)
        {
            return (null, ex.Message);
        }
    }

    // Runs the script of a config under the wait dialog. The dialog closes on the UI thread once the script's task has ended, and it
    // only stops then, so the task is complete when the dialog returns. A cancel gives no value and no message, even when the script
    // had already finished, because the user asked for it.
    private static void ResolveWithWait(
        IApplication app,
        View? from,
        LogvuConfigFile file,
        Action<EnvScriptWaitDialog>? onShown,
        Action<(LogvuConfig? Value, string? Error)> done)
    {
        var cancel = new CancellationTokenSource();
        Task<LogvuConfig> resolving = file.ResolveAsync(cancel.Token);

        var dialog = new EnvScriptWaitDialog(app, Path.GetFileName(file.ConfigPath), cancel);

        // The task ends on a thread-pool thread. Invoke queues the close for the UI thread, which runs it in the dialog's loop, even
        // when the script has already ended by the time the dialog runs.
        _ = resolving.ContinueWith(_ => app.Invoke(() => dialog.Finish()), TaskScheduler.Default);
        onShown?.Invoke(dialog);
        DialogScope.Show(app, from, dialog, _ =>
        {
            (LogvuConfig? value, string? error) = Outcome(resolving, cancel);
            if (resolving.IsCompleted)
            {
                cancel.Dispose();
            }

            done((value, error));
        });
    }

    // The outcome of the script's task once the wait has closed: the config, or the message of the error. A cancel gives nothing. The wait closes
    // only when the task has ended, or when the tab ends the wait early: then the script is cancelled and the load gives nothing.
    private static (LogvuConfig? Value, string? Error) Outcome(Task<LogvuConfig> resolving, CancellationTokenSource cancel)
    {
        if (!resolving.IsCompleted)
        {
            cancel.Cancel();
            return (null, null);
        }

        if (cancel.IsCancellationRequested)
        {
            return (null, null);
        }

        try
        {
            return (resolving.GetAwaiter().GetResult(), null);
        }
        catch (LogvuConfigException ex)
        {
            return (null, ex.Message);
        }
        catch (OperationCanceledException)
        {
            return (null, null);
        }
    }

    /// <summary>
    /// The config for a file as the timeline's reload loads it: <see cref="TryLoad"/>, and when the file exists and does not load, its message says
    /// that F4 edits it. <paramref name="done"/> receives the result, as <c>TryLoad</c> does.
    /// </summary>
    internal static void LoadConfig(IApplication app, View? from, string path, EnvScriptTrust trust, Action<(LogvuConfig? Value, string? Error)> done)
    {
        ArgumentNullException.ThrowIfNull(done);
        TryLoad(app, from, path, trust, result =>
        {
            done(result.Error is not null && File.Exists(path) ? ((LogvuConfig?)null, result.Error + EditConfigHint) : result);
        });
    }

    /// <summary>
    /// The trust of the scripts over the trusted folders (null: nothing is trusted, and every script asks). The question is asked with
    /// <paramref name="ask"/> in <paramref name="app"/>, in the tab of <paramref name="from"/> (application-modally for none), by
    /// <see cref="TrustDialog.Ask"/> by default.
    /// </summary>
    internal static EnvScriptTrust TrustFor(
        IApplication app,
        View? from,
        TrustedFolders? folders,
        Action<IApplication, View?, TrustQuestion, Action<bool>>? ask = null)
    {
        Action<IApplication, View?, TrustQuestion, Action<bool>> question = ask ?? TrustDialog.Ask;
        return new EnvScriptTrust(folders, (q, answered) => question(app, from, q, answered));
    }

    /// <summary>The trusted folders of logvu in the user's profile, or null when there is no store location.</summary>
    internal static TrustedFolders? DefaultTrustedFolders() =>
        TrustedFolders.DefaultStorePathFor("logvu") is { } store ? new TrustedFolders(store) : null;

    /// <summary>
    /// The options logvu gives the editor of its config in a tab: the name "logvu", its schema, the given check, the back place "logs", and the
    /// file's label.
    /// </summary>
    internal static TabConfigEditorOptions EditOptions(LogvuConfigCheck check, string fileLabel) =>
        new("logvu", new Uri(LogvuConfig.SchemaUri), [check], "logs", fileLabel);
}
