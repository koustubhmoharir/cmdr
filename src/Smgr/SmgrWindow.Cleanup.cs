using System.Diagnostics;
using Cleanup.Core.Config;
using Cleanup.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Smgr;

public sealed partial class SmgrWindow
{
    // cleanup.json beside the settings file, which need not exist, or null without a settings file: the tab is then only there for a named file.
    internal string? DefaultCleanupConfig { get; }

    // The system that each check of the cleanup looks at, given the configuration file or null, and the clock of the tab.
    internal Func<string?, CleanupEnvironment> CleanupEnvironmentFor { get; init; } = configPath => CleanupEnvironment.ForThisSystem(configPath);
    internal Func<DateTime> CleanupClock { get; init; } = () => DateTime.UtcNow;

    // Finds and starts the termex that shows a folder.
    internal TermexLauncher Termex { get; set; } = TermexLauncher.ForThisSystem();

    /// <summary>Answers the question about unsaved changes on quit (0 save, 1 discard, 2 cancel), in place of the dialog. For tests.</summary>
    internal Func<IEditorSession, int?>? ClosePrompt { get; set; }

    internal void OpenCleanup() => Open(FixedTab.Cleanup);

    internal CleanupSession NewCleanup(string config)
    {
        CleanupSession? session = null;
        session = CleanupSessions.Open(this, config, path => ShowInTermex(path, session!.View, message => session!.ShowMessage(message, error: true)),
            CleanupEnvironmentFor, CleanupClock);
        return session;
    }

    /// <summary>
    /// Opens termex on the folder of a path in this terminal, for the tab of a view: the folder itself, or the folder that holds a file. What
    /// cannot be done is said through <paramref name="say"/>.
    /// </summary>
    internal void ShowInTermex(string path, View from, Action<string> say) =>
        // The terminal is released after the key or the click that asked for it has been dealt with.
        App.Invoke(() =>
        {
            if (_closing || _active?.Session.View != from) return;
            if (TermexLauncher.FolderOf(path) is not { } folder) say($"{TextWidth.Clean(path)} is gone, so it cannot be opened.");
            else if (Termex.Find() is not { } program) say("termex was not found, so the folder cannot be opened.");
            else Authenticate!(TermexLauncher.Start(program, folder), from);
        });
}
