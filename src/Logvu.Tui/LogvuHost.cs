using Cfgedit.Core;
using Cfgedit.Tui;
using Logvu.Core.Config;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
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
    /// Loads a config: the config, or the message to show when it does not load. A config with an <c>envScript</c> runs
    /// it under an <see cref="EnvScriptWaitDialog"/>, so the window stays responsive and Esc or Cancel can stop the script.
    /// A cancel returns no value and no message.
    /// </summary>
    /// <param name="app">The running application, which the wait dialog runs on.</param>
    /// <param name="path">The config file to load.</param>
    /// <param name="trust">Decides whether the config's script may run, asking the user when its folder is not trusted.</param>
    /// <param name="onShown">Called with the wait dialog before it runs, when there is one. A test seam.</param>
    /// <param name="notify">Shows (title, message) when a trust could not be saved. An error box by default. A test seam.</param>
    /// <remarks>A script that the user does not trust is not run and gives no value and no message, as a cancelled script does.</remarks>
    internal static (LogvuConfig? Value, string? Error) TryLoad(
        IApplication app,
        string path,
        EnvScriptTrust trust,
        Action<EnvScriptWaitDialog>? onShown = null,
        Action<string, string>? notify = null)
    {
        LogvuConfigFile file;
        try
        {
            file = LogvuConfigFile.Read(path);
        }
        catch (LogvuConfigException ex)
        {
            return (null, ex.Message);
        }

        if (!file.HasEnvScript)
        {
            // Completes at once without a script, so waiting for it blocks for no time.
            return ResolveNow(file);
        }

        TrustDecision decision;
        try
        {
            decision = trust.Permit(file);
        }
        catch (IOException ex)
        {
            return (null, ex.Message);
        }

        if (decision == TrustDecision.Declined)
        {
            return (null, null);
        }

        if (decision == TrustDecision.RunUnsaved)
        {
            (notify ?? ((title, message) => MessageBox.ErrorQuery(app, title, message, "_OK")))("Trust folder", UnsavedTrustMessage);
        }

        return ResolveWithWait(app, file, onShown);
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
    private static (LogvuConfig? Value, string? Error) ResolveWithWait(IApplication app, LogvuConfigFile file, Action<EnvScriptWaitDialog>? onShown)
    {
        using var cancel = new CancellationTokenSource();
        Task<LogvuConfig> resolving = file.ResolveAsync(cancel.Token);

        using var dialog = new EnvScriptWaitDialog(app, Path.GetFileName(file.ConfigPath), cancel);
        // The task ends on a thread-pool thread. Invoke queues the close for the UI thread, which runs it in the dialog's loop, even
        // when the script has already ended by the time the dialog runs.
        _ = resolving.ContinueWith(_ => app.Invoke(() => dialog.Finish()), TaskScheduler.Default);
        onShown?.Invoke(dialog);
        app.Run(dialog);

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
    /// The config for a file as the timeline's reload loads it: <see cref="TryLoad(IApplication, string, EnvScriptTrust, Action{EnvScriptWaitDialog}?)"/>,
    /// and when the file exists and does not load, its message says that F4 edits it.
    /// </summary>
    internal static (LogvuConfig? Value, string? Error) LoadConfig(IApplication app, string path, EnvScriptTrust trust)
    {
        (LogvuConfig? value, string? error) = TryLoad(app, path, trust);
        return error is not null && File.Exists(path) ? (null, error + EditConfigHint) : (value, error);
    }

    /// <summary>
    /// The trust of the scripts over the trusted folders (null: nothing is trusted, and every script asks). The question is asked with
    /// <paramref name="ask"/> in <paramref name="app"/>, by <see cref="TrustDialog.Ask"/> by default.
    /// </summary>
    internal static EnvScriptTrust TrustFor(IApplication app, TrustedFolders? folders, Func<IApplication, TrustQuestion, bool>? ask = null)
    {
        Func<IApplication, TrustQuestion, bool> question = ask ?? TrustDialog.Ask;
        return new EnvScriptTrust(folders, q => question(app, q));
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
