using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;

namespace Termex;

/// <summary>The programs the browser can start in the host terminal.</summary>
internal enum TerminalAction { OpenShell, RunCommand }

/// <summary>
/// Somewhere a temporary browser can copy its entries to with Alt+C. The workspace gives it, so that the browser does not know what is behind it.
/// </summary>
/// <param name="Name">What it is, as the hint and the menus name it: <c>Copy into {Name}</c>.</param>
/// <param name="Copy">Takes the full paths of the entries. False, after telling the user why, when nothing is copied.</param>
internal sealed record BrowserCopyTarget(string Name, Func<IReadOnlyList<string>, bool> Copy);

/// <summary>The workspace services the browser tab uses. The workspace owns tabs, documents and prompts that span them.</summary>
internal interface IBrowserHost
{
    /// <summary>Opens a file in its editor and selects its tab. Returns false when it could not be opened.</summary>
    bool OpenFile(string path);

    /// <summary>
    /// Opens a file as <see cref="OpenFile"/> does, then goes to a match of the query at a line and a column of it when its editor can (see
    /// <see cref="ILineNavigation"/>). Returns false when it could not be opened.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="query">The query of the search that found the match.</param>
    /// <param name="line">The line of the match, counted from 1.</param>
    /// <param name="column">The column of the match, counted from 0 in UTF-16 units.</param>
    bool OpenFileAt(string path, SearchQuery query, int line, int column);

    /// <summary>Creates and opens a scratchpad with the name the user gave.</summary>
    bool OpenNewScratchpad(string path);

    /// <summary>
    /// Opens a file in an editor the user chooses, from a menu beside the anchor, or from a centred one when there is no anchor. Returns false when
    /// nothing was opened.
    /// </summary>
    /// <param name="path">The file, or a link to a folder when <paramref name="goToTarget"/> is given.</param>
    /// <param name="anchor">Where the menu opens.</param>
    /// <param name="goToTarget">Goes to the target of a link: the menu then lists it after the editors. Null for a path that is not a link.</param>
    /// <param name="run">Runs the file: the menu then lists Run command… after the editors. Null for none.</param>
    bool OpenWith(string path, System.Drawing.Rectangle? anchor, Action? goToTarget = null, Action? run = null);

    /// <summary>The formats of the browser's columns, as the settings give them.</summary>
    FileListFormats Formats { get; }

    /// <summary>Keeps the formats the user chose, in the settings. Tells the user when they could not be saved.</summary>
    void SetFormats(FileListFormats formats);

    /// <summary>Returns the reason an operation on the path is refused (an open document or its parent), or null to allow it.</summary>
    string? GuardFileOperation(string operation, string path);

    /// <summary>Opens a shell or runs a command, in the directory. <paramref name="file"/> is what Run command starts with, or null.</summary>
    void RunTerminalAction(TerminalAction action, string directory, string? file = null);

    /// <summary>Shows a message on the last row until the next key or click.</summary>
    void ShowInfo(string text);

    /// <summary>
    /// Shows an error the user must dismiss, over the tab of <paramref name="browser"/>, the browser that reports it. <paramref name="closed"/> runs once it
    /// is dismissed.
    /// </summary>
    void ShowError(BrowserView browser, string message, Action? closed = null);

    /// <summary>
    /// Moves a temporary browser intact to the first tab. For a permanent browser, opens a new first tab
    /// with the folder, cursor entry, sort and file type of <paramref name="source"/> (see <see cref="BrowserView.TakeStateFrom"/>).
    /// </summary>
    void NewBrowserTab(BrowserView source);

    /// <summary>Dismisses the temporary browser above a document.</summary>
    void LeaveBrowser();

    /// <summary>The commands that copy the path, as the context menus of tabs show them.</summary>
    IReadOnlyList<PaletteCommand> CopyPathItems(string path);

    /// <summary>Called when the folder shown changed, so that the tab label can follow.</summary>
    void BrowserChanged();

    /// <summary>Called after adding or removing a browser pane.</summary>
    void SplitChanged() { }

    /// <summary>The recent files of the name find, grouped relative to a folder (see <see cref="RecentSession"/>). Its collapsed rows are shared by the panes.</summary>
    /// <param name="folder">The folder the groups are relative to.</param>
    RecentSession RecentFiles(string folder);

    /// <summary>Tells the host that a file or folder was renamed, so that the recent files follow it. Nothing is changed when there is no recent list.</summary>
    void Renamed(string oldPath, string newPath);

    /// <summary>
    /// Starts a copy, move or delete in the background, for <paramref name="browser"/>, the browser that started it: its questions and report are shown
    /// in that browser's tab. Returns false, after telling the user, when another job is running, and then nothing is started. The guards of the paths
    /// are the caller's.
    /// </summary>
    bool StartFileJob(BrowserView browser, FileJobRequest request);
}
