using Mdedit.Core.Render;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Mdedit.Tui;

/// <summary>
/// The links of the window, in view mode and read mode: the message line shows the link under the caret, Tab and Shift+Tab move between links, Ctrl+Enter
/// (or Ctrl+J) and a Ctrl+click follow one, and Alt+Left and Alt+Right go back and forward. Enter edits the text in view mode, so it does not follow
/// there; read mode has its own keys (see <c>MainWindow.ReadMode.cs</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Following.</b> An anchor goes to the heading of the same file: the host navigates to it, and the tab's session goes to the heading (see
/// <see cref="NavigateFragment"/>). A URL is copied with OSC 52, as Copy is, and mdedit opens nothing itself. A file link asks the host to navigate
/// to the file, which opens it in a tab; the host asks about unsaved changes of the tab that is left.
/// </para>
/// <para>
/// <b>Back and forward.</b> Alt+Left and Alt+Right are the host's: the window asks it for the history in the given direction (see
/// <see cref="IEditorHost.History"/>), and the host moves between the places that its tabs left.
/// </para>
/// </remarks>
internal sealed partial class MainWindow
{
    /// <summary>The message after Tab or Shift+Tab wraps from the last link to the first.</summary>
    internal const string WrappedToFirstLink = "Wrapped to the first link";

    /// <summary>The message after Shift+Tab wraps from the first link to the last.</summary>
    internal const string WrappedToLastLink = "Wrapped to the last link";

    /// <summary>The message after Tab or Shift+Tab in a document with no link.</summary>
    internal const string NoLinks = "No links";

    /// <summary>The message after Ctrl+Enter or Ctrl+click on a link with no destination.</summary>
    internal const string EmptyLink = "Empty link";

    /// <summary>The arrow before the URL of the caret's link on the message line.</summary>
    internal const string LinkArrow = "→ ";

    /// <summary>The message for a link's fragment that names no heading of the document.</summary>
    internal static string NoHeading(string fragment) => $"No heading #{fragment}";

    /// <summary>The message line's left part: the link's URL while the caret is on a link, else the heading path.</summary>
    internal string LeftStatus() => _view.CaretLink is { } link ? LinkArrow + link.Url : HeadingPath();

    /// <summary>
    /// The window's link keys in view mode and read mode: Tab and Shift+Tab (with the message of a wrap), Ctrl+Enter and Ctrl+J on a link, and Alt+Left
    /// and Alt+Right (back and forward, which the host does). Returns false for a key it does not bind. The view has already taken the keys it moves
    /// the caret with, and in a table the table keys come first (so Alt+Right moves the column there in view mode).
    /// </summary>
    private bool HandleLinkKey(Key key)
    {
        if (key == Key.Tab)
        {
            ShowLinkMove(_view.MoveToLink(forward: true), forward: true);
            return true;
        }

        if (key == Key.Tab.WithShift)
        {
            ShowLinkMove(_view.MoveToLink(forward: false), forward: false);
            return true;
        }

        if (IsFollowKey(key) && _view.CaretLink is { } link)
        {
            FollowLink(link);
            return true;
        }

        if (key == Key.CursorLeft.WithAlt)
        {
            _host.History(false);
            return true;
        }

        if (key == Key.CursorRight.WithAlt)
        {
            _host.History(true);
            return true;
        }

        return false;
    }

    /// <summary>
    /// The key that line feed sends: many terminals send Ctrl+Enter as a line feed (Ctrl+J), so it follows a link as Ctrl+Enter does.
    /// </summary>
    internal static readonly Key LineFeedKey = Key.J.WithCtrl;

    /// <summary>The keys that follow the link at the caret: Ctrl+Enter, and the line feed of Ctrl+Enter (see <see cref="LineFeedKey"/>). Enter edits the text.</summary>
    /// <param name="key">The key.</param>
    private static bool IsFollowKey(Key key) => key == Key.Enter.WithCtrl || key == LineFeedKey;

    /// <summary>Shows the message of a Tab or Shift+Tab that wrapped or found no link. A move that did not wrap shows the link's URL, as the status does.</summary>
    private void ShowLinkMove(LinkMove move, bool forward)
    {
        switch (move)
        {
            case LinkMove.NoLinks:
                ShowMessage(NoLinks, error: true);
                break;
            case LinkMove.Wrapped:
                ShowMessage(forward ? WrappedToFirstLink : WrappedToLastLink, error: false);
                break;
        }
    }

    /// <summary>
    /// Follows a link by its destination: an anchor, a file (or a URL, which is copied). Nothing happens in edit mode, where links are text.
    /// </summary>
    /// <param name="link">The link.</param>
    private void FollowLink(LinkInfo link)
    {
        if (_editing)
        {
            return;
        }

        switch (LinkTargets.Classify(link.Url))
        {
            case LinkTarget.Anchor anchor:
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

    /// <summary>
    /// Asks the host to open a file of a link: the host navigates to it, and a link to the same file goes to its heading when there is one.
    /// </summary>
    /// <param name="path">The path of the link, relative to this file's folder unless it is absolute.</param>
    /// <param name="fragment">The fragment of the link (the heading to go to), or null.</param>
    private void FollowFile(string path, string? fragment)
    {
        string full = Path.GetFullPath(path, Path.GetDirectoryName(CurrentPath)!);
        if (string.Equals(full, CurrentPath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            if (fragment is not null) _host.Navigate(full, fragment);
        }
        else _host.Navigate(full, fragment);
    }

    /// <summary>
    /// The place the window is in now: its caret and its top line, as a function that puts the window back there. The host keeps it for the
    /// history of the tab it leaves, so that Alt+Left and Alt+Right return to it.
    /// </summary>
    internal Action CaptureSessionPosition()
    {
        int caret = _editing ? _editor.CaretOffset : _view.CursorOffset;
        int top = _view.TopOffset;
        return () => PlaceStart(caret, top);
    }
    internal void NavigateFragment(string fragment)
    {
        if (_editing && _renderedVersion != _editor.Version)
        {
            RenderBuffer();
        }

        if (HeadingAnchors.Find(HeadingAnchors.Of(_view.Document), fragment) is { } start)
        {
            PlaceStart(start, start);
        }
        else
        {
            ShowMessage(NoHeading(fragment), error: true);
        }
    }

    /// <summary>
    /// Ctrl+Enter on a link, or a Ctrl+click: the link is copied when it is a URL. Copying is done as Copy is: OSC 52 when the text fits, else the
    /// message says it is too large. An empty destination is reported.
    /// </summary>
    /// <param name="url">The URL of the link.</param>
    private void CopyLink(string url)
    {
        if (url.Length == 0)
        {
            ShowMessage(EmptyLink, error: true);
            return;
        }

        if (!Osc52.Fits(url))
        {
            ShowMessage(TooLargeToCopy, error: true);
            return;
        }

        WriteRaw(Osc52.Build(url));
        ShowMessage($"Copied link: {url}", error: false);
    }

    /// <summary>The full path of the file the window shows.</summary>
    private string CurrentPath => Path.GetFullPath(_opened.Path);

    /// <summary>
    // Puts the caret at an offset and the top line at another: the view in view mode, the editor's caret in edit mode.
    private void PlaceStart(int caret, int top)
    {
        if (_editing)
        {
            _editor.PlaceCaret(caret, null);
        }
        else
        {
            _view.GoTo(caret, top);
        }
    }
}
