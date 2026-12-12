using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>Actions a workspace can handle while the browser is visible.</summary>
public enum FileBrowserAction { OpenWith, NewFile, RevealActiveFile, Recent, OpenShell, RunCommand, Quit }

/// <summary>A session-owned, full-screen browser. Its state is retained on accept and cancel.</summary>
public sealed class FileBrowser
{
    private readonly string _launchDirectory;
    private FileDialogBrowserState? _state;
    private string? _revealPath;

    private readonly string _title;

    /// <param name="launchDirectory">The folder the browser starts in.</param>
    /// <param name="title">
    /// The title of the browser. It has no frame, so the title is not drawn; it is the terminal title while the browser is shown. Without it
    /// the dialog fills in its own default title.
    /// </param>
    public FileBrowser(string launchDirectory, string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        _launchDirectory = Path.GetFullPath(launchDirectory);
        _title = title;
    }

    /// <summary>Called for workspace commands; the dialog remains open while the callback runs.</summary>
    public Action<FileBrowserAction, OpenDialog>? ActionRequested { get; set; }

    /// <summary>Return an explanation to veto a rename or delete, or null to permit it.</summary>
    public Func<string, string, string?>? FileOperationGuard { get; set; }

    public FileDialogBrowserState? State => _state;

    /// <summary>Select a file the next time the browser is shown.</summary>
    public void RevealOnNextShow(string path) => _revealPath = Path.GetFullPath(path);

    // The first show: the launch directory with the focus in the list, where the dialog on its own would start in the path box.
    private FileDialogBrowserState InitialState() =>
        new(_launchDirectory, _launchDirectory, Search: "", FilterIndex: 0, SortColumn: 0, SortAscending: true, Focus: "list",
            Folders: [], Back: [], Forward: [], Current: new FileDialogFolderView(_launchDirectory, null, 0, 0));

    /// <summary>Displays a fresh listing and returns the selected file, or null on cancellation.</summary>
    public string? Show(IApplication app, IReadOnlyList<IAllowedType> fileTypes)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(fileTypes);
        using var dialog = new OpenDialog
        {
            AllowedTypes = [.. fileTypes], OpenMode = OpenMode.File, AllowsMultipleSelection = false,
            MustExist = true, X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), Title = _title,
            FileOperationGuard = FileOperationGuard, BrowserFallbackDirectory = _launchDirectory,
        };
        OpenFileDialog.Setup(dialog);

        // The browser is the whole screen: no frame and a fixed position, so the content fills the screen.
        dialog.BorderStyle = LineStyle.None;
        dialog.Arrangement = ViewArrangement.Fixed;
        dialog.Style.KeyHints = "F10 Menu  ← Up  Alt+←/→ Back/Fwd  ^Q Quit";
        dialog.RestoreBrowserState(_state ?? InitialState());
        foreach (var (label, action) in new[] {
            ("Open with…", FileBrowserAction.OpenWith), ("New file…", FileBrowserAction.NewFile),
            ("Reveal active file", FileBrowserAction.RevealActiveFile), ("Recent files", FileBrowserAction.Recent),
            ("Open shell here", FileBrowserAction.OpenShell), ("Run command…", FileBrowserAction.RunCommand),
            ("Quit", FileBrowserAction.Quit) })
            dialog.BrowserMenuItems.Add(() => new MenuItem(label, string.Empty, () => ActionRequested?.Invoke(action, dialog)));
        dialog.BrowserMenuItems.Add(() => new MenuItem("Refresh", string.Empty, dialog.RefreshBrowser));
        if (_revealPath is { } reveal)
        {
            dialog.InitialRevealPath = reveal;
            _revealPath = null;
        }
        dialog.KeyDown += (_, key) =>
        {
            if (key == Key.F10) { dialog.ShowBrowserMenu(); key.Handled = true; }
            else if (key == Key.Q.WithCtrl) { ActionRequested?.Invoke(FileBrowserAction.Quit, dialog); key.Handled = true; }
        };
        try { app.Run(dialog); return dialog.FilePaths.FirstOrDefault(); }
        finally { _state = dialog.CaptureBrowserState(); }
    }
}
