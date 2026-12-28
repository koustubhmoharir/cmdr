using Shared.Core;
using Shared.Tui;
using Termex.Lsp;

namespace Termex;

internal sealed partial class LanguageController
{
    private readonly Dictionary<CodeDocument, CancellationTokenSource> _installing = [];

    internal bool CancelInstall(CodeDocument doc)
    {
        if (!_installing.TryGetValue(doc, out var cancellation)) return false;
        cancellation.Cancel();
        return true;
    }

    private void OfferInstall(CodeDocument doc, ServerInstall plan, Action retry)
    {
        if (!doc.Active) return;
        if (_installing.Count != 0)
        {
            doc.Cancel();
            doc.Message("A language server installation is already running.");
            return;
        }

        var command = string.Join(" ", new[] { plan.Executable }.Concat(plan.Arguments)
            .Select(part => part.Contains(' ') ? $"\"{part}\"" : part));
        DialogField[] fields =
        [
            new("", "Download and install for your user account?", FieldKind.Heading),
            new("Destination", plan.DirectoryPath, FieldKind.Folder),
            new("Command", command),
            new("", ""),
            new("", "The package manager runs outside the project."),
            new("", "No administrator privileges will be requested.")
        ];
        Confirm.Choose(workspace.App, doc.Editor.View, "Install language server", fields, ["Cancel", "Install"], choice =>
        {
            if (choice != 1 || !doc.Active || _disposed) { doc.Cancel(); return; }
            if (_installing.Count != 0) { doc.Cancel(); doc.Message("Another installation is running."); return; }
            var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            _installing.Add(doc, cancellation);
            doc.Message("Installing language server… Esc cancels.");
            var task = Install(doc, plan, cancellation, retry);
            _stopping.Add(task);
        });
    }

    // Run by sudo, termex installs as the user whose folder the server goes to. Null when termex is not root, or the folder is root's own.
    internal static InstallUser? UserOf(ServerInstall plan) =>
        OperatingSystem.IsLinux() && FolderUser.Of(plan.DirectoryPath) is { } user
            ? new InstallUser(user.Name, user.Home, user.MakeFolder, user.GiveFolder)
            : null;

    private async Task Install(CodeDocument doc, ServerInstall plan, CancellationTokenSource cancellation, Action retry)
    {
        int interaction = doc.Interaction;
        Exception? failure = null;
        try { await Task.Run(() => plan.RunAsync(cancellation.Token, UserOf(plan))).ConfigureAwait(false); }
        catch (Exception ex) { failure = ex; }
        Post(() =>
        {
            _installing.Remove(doc);
            cancellation.Dispose();
            if (!_documents.Contains(doc)) return;
            if (failure != null)
            {
                doc.Cancel();
                if (failure is OperationCanceledException) doc.Message("Installation cancelled or timed out.");
                else if (doc.Active && DialogScope.Of(doc.Editor.View)?.HasOpenDialog != true)
                    Confirm.Choose(workspace.App, doc.Editor.View, "Installation failed",
                        failure.Message[..Math.Min(failure.Message.Length, 700)], ["Close"], _ => { });
                else doc.Message(failure.Message, true);
                return;
            }

            doc.Message("Language server installed.");
            // After a tab change or further editing, leave startup to the next explicit command.
            if (doc.Interaction == interaction && doc.Active && doc.Editor.Editor.Area.HasFocus && workspace.App.TopRunnableView == workspace
                && DialogScope.Of(doc.Editor.View)?.HasOpenDialog != true)
                retry();
        });
    }
}
