using Cfgedit.Core;
using Cfgedit.Tui;
using Logvu.Core.Config;
using Logvu.Core.Store;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Logvu.Tui;

/// <summary>
/// Runs the Terminal.Gui application for a configured set, either directly or after the recent-configs picker. Ctrl+O in the main
/// window shows the picker again over the running set, and a config chosen there replaces the set in the same application. F4 edits
/// the config in cfgedit and, after a save, switches to the reloaded config with the active filter. The stores and the terminal are
/// released on every exit path.
/// </summary>
internal static class LogvuHost
{
    // The Open file hint of both pickers: Ctrl+O opens a config through a file dialog.
    private static readonly Hint OpenFileHint = KeyHints.Bound(Key.O.WithCtrl, "^O Open");

    // The Config hint of both pickers: F4 edits the selected config in cfgedit, and the picker stays.
    private static readonly Hint EditHint = KeyHints.Bound(Key.F4, "F4 Config");

    /// <summary>Added to the message of a config that does not load when its file exists: F4 is the way to fix it.</summary>
    internal const string EditConfigHint = " Press F4 to edit it.";

    // The key hints of the picker. Open file is listed because it is enabled.
    internal static readonly Hint PickerHints = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Open"),
        EditHint,
        KeyHints.Bound(Key.Delete, "Del Remove"),
        OpenFileHint,
        KeyHints.Plain("0-9 Select"),
        KeyHints.Concat(KeyHints.Bound(Key.Esc, "Esc"), KeyHints.Plain("/"), KeyHints.Bound(Key.Q.WithCtrl, "^Q"), KeyHints.Plain(" Quit")));

    // The key hints of the picker opened from the main window: Esc goes back to the set, Ctrl+Q quits logvu. Open file is enabled there too.
    internal static readonly Hint SetPickerHints = KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Open"),
        EditHint,
        KeyHints.Bound(Key.Delete, "Del Remove"),
        OpenFileHint,
        KeyHints.Plain("0-9 Select"),
        KeyHints.Bound(Key.Esc, "Esc Back"),
        KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit"));

    /// <summary>What a run of a set returns to the loop: the config to switch to, and the filter carried to it (null for none).</summary>
    internal sealed record SetSwitch(LogvuConfig Config, TimelineController.CarriedFilter? Filter);

    /// <summary>
    /// Runs the main window of a set until the user quits. Ctrl+O can switch to another set from <paramref name="recent"/>. The
    /// stores and the terminal are released before this returns.
    /// </summary>
    /// <param name="config">The configuration of the set to show first.</param>
    /// <param name="recent">The recent list that Ctrl+O picks from, or null when there is no store location.</param>
    /// <param name="trusted">The trusted folders that the scripts of the configs are checked against, or null when there is no store location.</param>
    /// <exception cref="ArgumentNullException"><paramref name="config"/> is <c>null</c>.</exception>
    public static void Run(LogvuConfig config, RecentFiles? recent, TrustedFolders? trusted)
    {
        ArgumentNullException.ThrowIfNull(config);

        IApplication app = Application.Create();
        try
        {
            app.Init();
            AppLook.Apply();
            EnvScriptTrust trust = TrustFor(app, trusted);
            RunSets(config, (next, filter) => RunSet(app, next, filter, recent, trust));
        }
        finally
        {
            app.Dispose();
        }
    }

    /// <summary>
    /// Shows the recent-configs picker, then the main window for the config chosen there. Returns without showing the main
    /// window when the user quits the picker. The terminal is restored before this returns.
    /// </summary>
    /// <param name="recent">The recent list, or null when there is no store location.</param>
    /// <param name="trusted">The trusted folders, or null when there is no store location.</param>
    public static void RunPicker(RecentFiles? recent, TrustedFolders? trusted)
    {
        IApplication app = Application.Create();
        try
        {
            app.Init();
            AppLook.Apply();

            EnvScriptTrust trust = TrustFor(app, trusted);
            LogvuConfig? config;
            using (var picker = CreatePicker(app, recent, "Recent configs", PickerHints, trust))
            {
                app.Run(picker);
                config = picker.Opened;
            }

            if (config is not null)
            {
                RunSets(config, (next, filter) => RunSet(app, next, filter, recent, trust));
            }
        }
        finally
        {
            app.Dispose();
        }
    }

    /// <summary>
    /// Runs sets one after another: <paramref name="runSet"/> runs the main window of a set, releases the set, and returns the switch to
    /// make, or <c>null</c> when the run ended without one. The loop ends with the first run that returns <c>null</c>. Each run gets the
    /// filter the previous switch carried (none for the first set).
    /// </summary>
    /// <param name="first">The configuration of the first set.</param>
    /// <param name="runSet">Runs one set with the carried filter and returns the switch chosen while it ran, or <c>null</c>.</param>
    internal static void RunSets(LogvuConfig first, Func<LogvuConfig, TimelineController.CarriedFilter?, SetSwitch?> runSet)
    {
        LogvuConfig config = first;
        TimelineController.CarriedFilter? filter = null;
        while (runSet(config, filter) is { } next)
        {
            config = next.Config;
            filter = next.Filter;
        }
    }

    /// <summary>
    /// <see cref="RunSets(LogvuConfig, Func{LogvuConfig, TimelineController.CarriedFilter?, SetSwitch?})"/> for runs that switch without a
    /// carried filter, as Ctrl+O does.
    /// </summary>
    /// <param name="first">The configuration of the first set.</param>
    /// <param name="runSet">Runs one set and returns the config chosen while it ran, or <c>null</c>.</param>
    internal static void RunSets(LogvuConfig first, Func<LogvuConfig, LogvuConfig?> runSet) =>
        RunSets(first, (config, _) => runSet(config) is { } next ? new SetSwitch(next, null) : null);

    /// <summary>
    /// Loads a config for a picker: the config, or the message to show when it does not load. A config with an <c>envScript</c> runs
    /// it under an <see cref="EnvScriptWaitDialog"/>, so the picker's window stays responsive and Esc or Cancel can stop the script.
    /// A cancel returns no value and no message, which leaves the picker as it is.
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
    /// The config for a file as the pickers, the editor's reload and a hosted session load it: <see cref="TryLoad(IApplication, string, EnvScriptTrust, Action{EnvScriptWaitDialog}?)"/>,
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
    /// The options logvu gives the hosted editor: the name "logvu", its schema, and the given check. The pickers and the timeline use the same
    /// options, so that they agree.
    /// </summary>
    internal static HostedEditorOptions EditOptions(LogvuConfigCheck check) => new("logvu", new Uri(LogvuConfig.SchemaUri), [check]);

    /// <summary>
    /// A recent-configs picker with F4 on an entry: the file opens in the hosted editor, and the picker stays. Loads the picked config as
    /// <see cref="LoadConfig"/> does. Used by the start picker and the set picker.
    /// </summary>
    /// <param name="app">The running application, for the picker and the error dialog.</param>
    /// <param name="recent">The recent list, or null when there is no store location.</param>
    /// <param name="title">The picker's title.</param>
    /// <param name="hints">The picker's key hints.</param>
    /// <param name="trust">Decides whether the scripts of the picked configs run.</param>
    /// <param name="editFile">The hosted editor, or null for <see cref="HostedEditor.Edit"/>. Tests pass their own.</param>
    /// <param name="showError">Shows an error (title, message), or null for an error dialog. Tests pass their own.</param>
    internal static RecentPicker<LogvuConfig> CreatePicker(
        IApplication app,
        RecentFiles? recent,
        string title,
        Hint hints,
        EnvScriptTrust trust,
        Func<IApplication, string, HostedEditorOptions, HostedEditResult>? editFile = null,
        Action<string, string>? showError = null)
    {
        ArgumentNullException.ThrowIfNull(app);

        // One check per picker, as the picker keeps one: F4 edits a file in cfgedit and comes back to the picker.
        var check = new LogvuConfigCheck();
        Func<IApplication, string, HostedEditorOptions, HostedEditResult> edit = editFile ?? HostedEditor.Edit;
        Action<string, string> error = showError ?? ((errorTitle, message) => MessageBox.ErrorQuery(app, errorTitle, message, "_OK"));
        return new RecentPicker<LogvuConfig>(
            app,
            recent,
            path => LoadConfig(app, path, trust),
            title,
            hints,
            openFile: true,
            action: new PickerAction(Key.F4, path => EditInCfgedit(app, check, path, edit, error)));
    }

    /// <summary>F4 on a picker entry: the file opens in the hosted editor. A missing file is an error box, and so is an editor failure.</summary>
    internal static void EditInCfgedit(
        IApplication app,
        LogvuConfigCheck check,
        string path,
        Func<IApplication, string, HostedEditorOptions, HostedEditResult> edit,
        Action<string, string> showError)
    {
        if (!File.Exists(path))
        {
            showError("Configuration", $"{path} does not exist.");
            return;
        }

        try
        {
            edit(app, path, EditOptions(check));
        }
        catch (CfgeditException ex)
        {
            showError("Configuration", ex.Message);
        }
    }

    // The store and the main window of a set, on an initialized application. The store is disposed before this returns. Returns the
    // switch chosen while the set ran (Ctrl+O, or F4 with the filter it carries), or null.
    private static SetSwitch? RunSet(IApplication app, LogvuConfig config, TimelineController.CarriedFilter? filter, RecentFiles? recent, EnvScriptTrust trust)
    {
        var store = new LogStore(config);
        try
        {
            return RunMain(app, store, config, filter, recent, trust);
        }
        finally
        {
            store.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    // The controller unsubscribes before it returns, so the store can be disposed after the application has stopped.
    private static SetSwitch? RunMain(IApplication app, LogStore store, LogvuConfig config, TimelineController.CarriedFilter? filter, RecentFiles? recent, EnvScriptTrust trust)
    {
        using var controller = new TimelineController(
            app,
            store,
            new LogStoreDetailSource(store),
            config,
            post: null,
            pickSet: () => ShowSetPicker(app, recent, trust),
            initialFilter: filter,
            reload: path => LoadConfig(app, path, trust));
        controller.Start();
        app.Run(controller.Window);
        return controller.SwitchTo is { } next ? new SetSwitch(next, controller.SwitchFilter) : null;
    }

    // The picker shown over a running set, on the same application. Esc returns without a choice; Ctrl+Q asks to quit.
    private static (TimelineController.PickOutcome Outcome, LogvuConfig? Config) ShowSetPicker(IApplication app, RecentFiles? recent, EnvScriptTrust trust)
    {
        using var picker = CreatePicker(app, recent, "Open log set", SetPickerHints, trust);
        app.Run(picker);

        if (picker.Opened is { } config)
        {
            return (TimelineController.PickOutcome.Chosen, config);
        }

        return (picker.QuitRequested ? TimelineController.PickOutcome.Quit : TimelineController.PickOutcome.Back, null);
    }
}
