using Logvu.Core.Config;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;

namespace Logvu.Tui;

/// <summary>
/// The question of <see cref="EnvScriptTrust"/> in a dialog: the file's name, the script's command line and the folder to trust. Each text is
/// cut in the middle to a width that fits a narrow terminal, so that a long path does not stretch the dialog.
/// </summary>
internal static class TrustDialog
{
    /// <summary>The most columns of a path or a command line the dialog shows.</summary>
    internal const int TextColumns = 60;

    /// <summary>
    /// Asks the question, and calls <paramref name="answered"/> with true when the user trusts the folder. Trust and run is the default; Cancel and
    /// Esc decline. The question is hosted in the tab of <paramref name="from"/>, so the other tabs stay usable while it is open. With no view
    /// (the tab is not open yet), it runs application-modally, and <paramref name="answered"/> is called before this returns.
    /// </summary>
    public static void Ask(IApplication app, View? from, TrustQuestion question, Action<bool> answered)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(answered);

        string message = Message(question);
        Confirm.Choose(app, from, "Trust folder", message, ["_Trust and run", "_Cancel"], choice => answered(choice == 0));
    }

    /// <summary>The text of the dialog, including the scope of the approval.</summary>
    internal static string Message(TrustQuestion question) =>
        $"{FilePaths.CutMiddle(question.FileName, TextColumns)} runs a script when it is opened:\n"
        + $"{FilePaths.CutMiddle(question.Command, TextColumns)}\n\n"
        + $"Trust {FilePaths.CutMiddle(question.Folder, TextColumns)} and run it?\n"
        + "Trust also covers subfolders and Termex language servers.";
}
