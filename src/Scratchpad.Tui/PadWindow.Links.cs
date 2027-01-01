using Mdedit.Core.Render;
using Mdedit.Tui;
using Scratchpad.Core.Canvas;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Scratchpad.Tui;

/// <summary>
/// The links of the texts, followed as mdedit follows them: Ctrl+Enter (and Ctrl+J, where a terminal sends Ctrl+Enter as a line feed)
/// follows the link at the caret, or the only link of the item or cell, or offers the links of an item or cell as a menu; a Ctrl+click
/// follows the link under the pointer. A fragment goes to the anchor or heading of this file, a file goes to the host, and a URL is copied.
/// </summary>
internal sealed partial class PadWindow
{
    /// <summary>The key that a terminal sends for Ctrl+Enter when it sends a line feed (see <see cref="MainWindow.LineFeedKey"/>).</summary>
    internal static readonly Key LineFeedKey = Key.J.WithCtrl;

    /// <summary>The keys that follow the link at the caret: Ctrl+Enter, and its line feed.</summary>
    /// <param name="key">The key.</param>
    private static bool IsFollowKey(Key key) => key == Key.Enter.WithCtrl || key == LineFeedKey;

    /// <summary>Whether Follow link does something where the cursor is: on a link, or in an item or cell that has links.</summary>
    private bool FollowsLink => _editor.CaretLink() is not null || _editor.ItemOrCellLinks().Count > 0;

    /// <summary>The palette's and the menu's Follow link, which acts where <see cref="FollowsLink"/> is true.</summary>
    private PaletteCommand? FollowLinkCommand() => FollowsLink ? new PaletteCommand("Follow link", FollowAtCursor, "^Enter") : null;

    /// <summary>
    /// Follows the link at the caret. Without one, an item or cell with one link follows it, and with several a menu offers their URLs at
    /// the cursor. Elsewhere nothing happens.
    /// </summary>
    private void FollowAtCursor()
    {
        if (_editor.CaretLink() is { } url)
        {
            FollowUrl(url);
            return;
        }

        IReadOnlyList<string> links = _editor.ItemOrCellLinks();
        if (links.Count == 1)
        {
            FollowUrl(links[0]);
        }
        else if (links.Count > 1)
        {
            ShowLinkMenu(links);
        }
    }

    // The menu of the links of an item or cell: one entry for each URL, which is followed when it is chosen.
    private void ShowLinkMenu(IReadOnlyList<string> urls)
    {
        ClearMessage();
        System.Drawing.Point at = _view.CursorScreenPosition;
        CommandPalette.ShowContext(Ui, new System.Drawing.Rectangle(at, new System.Drawing.Size(1, 1)),
            urls.Select(url => new PaletteCommand(url, () => FollowUrl(url))).ToList());
    }

    /// <summary>
    /// Follows a link by its destination: a fragment to the heading or anchor of this file, a file to the host (which opens it, or goes
    /// to its fragment), and a URL is copied.
    /// </summary>
    /// <param name="url">The destination of the link, as the parser gives it.</param>
    internal void FollowUrl(string url)
    {
        switch (LinkTargets.Classify(url))
        {
            case LinkTarget.Anchor anchor:
                CommitCaption();
                _host.Navigate(CurrentPath, anchor.Fragment);
                break;
            case LinkTarget.File file:
                FollowFile(file.Path, file.Fragment);
                break;
            case LinkTarget.External external:
                CopyLink(external.Url);
                break;
        }
    }

    /// <summary>The full path of the pad's file.</summary>
    private string CurrentPath => Path.GetFullPath(_saver.Path);

    // Asks the host to open a file of a link, relative to the pad's folder. A link to this file without a fragment does nothing.
    private void FollowFile(string path, string? fragment)
    {
        string full = Path.GetFullPath(path, Path.GetDirectoryName(CurrentPath)!);
        bool same = string.Equals(full, CurrentPath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        if (same && fragment is null)
        {
            return;
        }

        CommitCaption();
        _host.Navigate(full, fragment);
    }

    /// <summary>
    /// Goes to a fragment of this file, as the host asks when a link to it is followed: the cursor goes where the fragment leads (see
    /// <see cref="PadEditor.GoToFragment"/>), and a fragment that nothing has is reported.
    /// </summary>
    /// <param name="fragment">The fragment, without its <c>#</c>.</param>
    internal void GoToFragment(string fragment)
    {
        CommitCaption();
        if (!_editor.GoToFragment(fragment))
        {
            ShowMessage(MainWindow.NoHeading(fragment), error: true);
            return;
        }

        _view.Follow(wholeBlock: _editor.Cursor is not TextCursor);
    }

    // Copies a URL through the terminal, as mdedit's Copy does, and says what was copied. An empty destination is reported.
    private void CopyLink(string url)
    {
        if (url.Length == 0)
        {
            ShowMessage(MainWindow.EmptyLink, error: true);
            return;
        }

        if (!Osc52.Fits(url))
        {
            ShowMessage(MainWindow.TooLargeToCopy, error: true);
            return;
        }

        WriteRaw(Osc52.Build(url));
        ShowMessage($"Copied link: {url}", error: false);
    }
}
