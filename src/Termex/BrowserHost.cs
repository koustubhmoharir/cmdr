using Shared.Core;
using Shared.Tui;

namespace Termex;

/// <summary>The programs the browser can start in the host terminal.</summary>
internal enum TerminalAction { OpenShell, RunCommand }

/// <summary>The workspace services the browser tab uses. The workspace owns tabs, documents and prompts that span them.</summary>
internal interface IBrowserHost
{
    /// <summary>Opens a file in its editor and selects its tab. Returns false when it could not be opened.</summary>
    bool OpenFile(string path);

    /// <summary>Opens a file in an editor the user chooses. Returns false when nothing was opened.</summary>
    bool OpenWith(string path);

    /// <summary>Returns the reason an operation on the path is refused (an open document or its parent), or null to allow it.</summary>
    string? GuardFileOperation(string operation, string path);

    /// <summary>Starts a program in the host terminal, in the directory.</summary>
    void RunTerminalAction(TerminalAction action, string directory);

    /// <summary>Shows a message on the last row until the next key or click.</summary>
    void ShowInfo(string text);

    /// <summary>Shows an error the user must dismiss.</summary>
    void ShowError(string message);

    /// <summary>Leaves the browser for the document that was active last, or the last tab.</summary>
    void LeaveBrowser();

    /// <summary>The commands that copy the path, as the context menus of tabs show them.</summary>
    IReadOnlyList<PaletteCommand> CopyPathItems(string path);

    /// <summary>Called when the folder shown changed, so that the tab label can follow.</summary>
    void BrowserChanged();

    /// <summary>
    /// Starts a copy, move or delete in the background. Returns false, after telling the user, when another job is running, and then nothing is
    /// started. The guards of the paths are the caller's.
    /// </summary>
    bool StartFileJob(FileJobRequest request);
}
