using Shared.Tui.Files;

namespace Termex;

/// <summary>The typed path of the active pane: opening what it names.</summary>
internal sealed partial class BrowserView
{
    // Enter in the path: an existing folder is shown in the list, an existing file is opened, and anything else is reported and left as typed.
    private void OpenTypedPath()
    {
        BrowserPane pane = _active;
        string typed = pane.PathBox.Text.Trim();
        string? resolved = TypedPath.Resolve(typed, Folder);
        if (resolved is not null && Directory.Exists(resolved))
        {
            pane.List.Open(resolved);
            pane.List.SetFocus();
            return;
        }

        if (resolved is not null && File.Exists(resolved))
        {
            // The list has the focus when the user comes back from the document.
            pane.List.SetFocus();
            _host.OpenFile(resolved);
            return;
        }

        _host.ShowInfo($"{typed} does not exist.");
    }
}
