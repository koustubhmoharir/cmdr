using Processes.Core;

namespace Termex;

public sealed partial class Workspace
{
    private static bool ProcessesAvailable => OperatingSystem.IsLinux();
    internal IProcessSource ProcessSource { get; init; } = new LinuxProcesses();

    internal void OpenProcesses()
    {
        if (_closing || !ProcessesAvailable) return;
        if (_tabs.FirstOrDefault(t => t.Session is ProcessesSession) is { } tab) Select(tab);
        else OpenTool(new ProcessesSession(this));
    }

    // As a path is revealed for a tool's tab, but with the folder's content shown rather than the folder in its parent.
    internal void ShowFolder(string folder)
    {
        if (_browserShown) GoToBrowser(_browser, browser => browser.Active.List.Open(folder));
        else OpenTemporaryBrowser()?.Active.List.Open(folder);
    }
}
