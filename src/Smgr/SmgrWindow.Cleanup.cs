using System.Diagnostics;
using Cleanup.Core.Config;
using Cleanup.Tui;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Smgr;

public sealed partial class SmgrWindow : IEditorHostFilePath
{
    private const string ListNotSaved = "The list of configs could not be saved.";

    // cleanup.json beside the settings file, which need not exist, or null without a settings file: the tab is then only there for a named file.
    internal string? DefaultCleanupConfig { get; }

    // The system that each check of the cleanup looks at, given the configuration file or null, and the clock of the tab.
    internal Func<string?, CleanupEnvironment> CleanupEnvironmentFor { get; init; } = configPath => CleanupEnvironment.ForThisSystem(configPath);
    internal Func<DateTime> CleanupClock { get; init; } = () => DateTime.UtcNow;

    // Finds and starts the termex that shows a folder.
    internal TermexLauncher Termex { get; set; } = TermexLauncher.ForThisSystem();

    /// <summary>Answers the question about unsaved changes on quit (0 save, 1 discard, 2 cancel), in place of the dialog. For tests.</summary>
    internal Func<IEditorSession, int?>? ClosePrompt { get; set; }

    /// <summary>Shows a menu of the cleanup tab beside a screen area. Replaced by tests.</summary>
    internal Action<System.Drawing.Rectangle, IReadOnlyList<PaletteCommand>[]> ShowMenu { get; set; }

    /// <summary>
    /// Asks for a config file in the scope of a view, starting in a folder, and gives the file or null when cancelled. Replaced by tests.
    /// </summary>
    internal Action<View, string?, Action<string?>> AskConfigFile { get; set; }

    /// <summary>Writes a raw sequence to the terminal, for a copy. Replaced by tests.</summary>
    internal Action<string> WriteRaw { get; set; }

    // Whether the user agreed to clean up elevated, which holds until smgr closes, whatever config is loaded.
    private readonly ElevationConsent _elevationConsent = new();

    internal void OpenCleanup() => Open(FixedTab.Cleanup);

    // The cleanup tab as smgr starts: with the file named on the command line, else the one loaded last, else the default. Null when there is none.
    internal CleanupSession? StartCleanup(string? named)
    {
        string? path = named, message = null;
        if (named != null)
        {
            if (!RememberConfig(named)) message = ListNotSaved;
        }
        else if (_settings.LastCleanupConfig is { } last)
        {
            // A last file that is missing stays the last one: its drive may be back next time.
            if (File.Exists(last)) path = last;
            else if (DefaultCleanupConfig != null) message = $"{TextWidth.Clean(last)} does not exist. Using the default config.";
        }

        if ((path ?? DefaultCleanupConfig) is not { } chosen) return null;
        CleanupSession session = NewCleanup(chosen);
        if (message != null) session.Tell(message);
        return session;
    }

    internal CleanupSession NewCleanup(string config)
    {
        CleanupSession? session = null;
        session = CleanupSessions.Open(this, config, path => ShowInTermex(path, session!.View, message => session!.ShowMessage(message, error: true)),
            CleanupEnvironmentFor, CleanupClock, _elevationConsent);
        // The palette of the tab also has the commands of the window.
        var show = session.Tab.ShowPalette;
        session.Tab.ShowPalette = commands => show([.. commands, .. RestartCommands()]);
        return session;
    }

    private bool IsDefaultConfig(string path) =>
        DefaultCleanupConfig is { } fallback && PathComparison.Comparer.Equals(path, Path.GetFullPath(fallback));

    private bool RememberConfig(string path) => _settings.SaveCleanupChoice(IsDefaultConfig(path) ? null : path);

    private string[] ListedConfigs() => _settings.CleanupConfigs.Where(path => !IsDefaultConfig(path)).ToArray();

    // The loaded config is named among the listed ones, also after it was removed from the list, so that the tab and the menu agree.
    private IReadOnlyDictionary<string, string> ConfigNames(string loaded) => CleanupConfigNames.Of(ListedConfigs().Append(loaded));

    private string CleanupLabel(CleanupSession session) =>
        IsDefaultConfig(session.Path) ? CleanupTitle : $"{CleanupTitle}: {TextWidth.Clean(ConfigNames(session.Path)[session.Path])}";

    // What the tab row shows of the label, in the room it has for a title.
    private string BarLabel(Tab tab) => tab.Session is CleanupSession session && !IsDefaultConfig(session.Path)
        ? $"Cleanup: {TextWidth.Clean(CleanupConfigNames.Short(ConfigNames(session.Path)[session.Path]))}" : tab.Label;

    // Ctrl+O of the cleanup tab, from its view and from the editor of its config, which asks the host to browse: the configs.
    internal void ShowCleanupConfigs()
    {
        if (_closing || _active is not { Session: CleanupSession session } tab) return;
        var choices = new List<PaletteCommand>();
        if (DefaultCleanupConfig is { } fallback)
        {
            choices.Add(FileListMenus.Choice("Default", "", IsDefaultConfig(session.Path), () => ChooseConfig(Path.GetFullPath(fallback))));
        }

        IReadOnlyList<PaletteCommand> listed = ConfigItems(session, ChooseConfig);
        choices.AddRange(listed);
        ShowMenu(TabAnchor(tab),
        [
            choices,
            [new PaletteCommand("Open config file…", OpenConfigFile)],
            listed.Count == 0 ? [] : [new PaletteCommand("Remove from list…", ShowRemoval)],
        ]);
    }

    // One item per listed config, with a dot at the loaded one. A config whose file is missing is faint.
    private IReadOnlyList<PaletteCommand> ConfigItems(CleanupSession session, Action<string> choose)
    {
        IReadOnlyDictionary<string, string> names = ConfigNames(session.Path);
        return ListedConfigs().Select(path => FileListMenus.Choice(TextWidth.Clean(names[path]), "",
            PathComparison.Comparer.Equals(path, session.Path), () => choose(path)) with { Faint = !File.Exists(path) }).ToArray();
    }

    private void ChooseConfig(string path)
    {
        if (_active?.Session is not CleanupSession session) return;
        if (!IsDefaultConfig(path) && !File.Exists(path)) session.Tell($"{TextWidth.Clean(path)} does not exist.");
        else if (!PathComparison.Comparer.Equals(path, session.Path)) SwitchCleanup(path);
    }

    private void OpenConfigFile()
    {
        if (_closing || _active?.Session is not CleanupSession session) return;
        string? folder = Path.GetDirectoryName(session.Path);
        while (folder != null && !Directory.Exists(folder)) folder = Path.GetDirectoryName(folder);
        AskConfigFile(session.View, folder, chosen =>
        {
            if (chosen != null) LoadChosen(Path.GetFullPath(chosen));
        });
    }

    private void LoadChosen(string path)
    {
        if (_closing || _active?.Session is not CleanupSession session) return;
        if (CleanupSessions.Refusal(path) is { } refusal)
        {
            Confirm.Error(App, session.View, CleanupTitle, TextWidth.Clean(refusal));
            return;
        }

        if (!PathComparison.Comparer.Equals(path, session.Path))
        {
            SwitchCleanup(path);
        }
        else if (!IsDefaultConfig(path))
        {
            // The loaded config may have been removed from the list.
            if (!RememberConfig(path)) session.Tell(ListNotSaved);
            Refresh();
        }
    }

    private void ShowRemoval()
    {
        if (_closing || _active is not { Session: CleanupSession session } tab) return;
        ShowMenu(TabAnchor(tab), [ConfigItems(session, RemoveConfig)]);
    }

    // Takes a config out of the list only. A loaded one stays loaded.
    private void RemoveConfig(string path)
    {
        if (_active?.Session is not CleanupSession session) return;
        if (!_settings.RemoveCleanupConfig(path)) session.Tell(ListNotSaved);
        Refresh();
    }

    // Loads another config in the cleanup tab, once nothing of the old one is in the way, as for a quit.
    private void SwitchCleanup(string path)
    {
        if (_closing || _active is not { Session: CleanupSession } tab) return;

        // Made first, so that a failure leaves the old one as it is, with nothing of it stopped.
        CleanupSession next;
        try
        {
            next = NewCleanup(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Confirm.Error(App, tab.Session.View, CleanupTitle, TextWidth.Clean(ex.Message));
            return;
        }

        Settle([tab], "Switch", () =>
        {
            bool saved = RememberConfig(path);
            Replace(tab, next);
            if (!saved) next.Tell(ListNotSaved);
        }, abandoned: next.Dispose);
    }

    // The file path menu of the config, which only its editor offers.
    void IEditorHostFilePath.ShowFilePathMenu()
    {
        if (_closing || _active is not { Session: CleanupSession { Editor.Session: { } editor } } tab) return;
        ShowMenu(TabAnchor(tab), [FilePathMenu.Commands(App, editor.Path, sequence => WriteRaw(sequence), (text, _) => ShowInfo(text))]);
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
