using Logvu.Core.Config;
using Shared.Tui;
using Terminal.Gui.App;

namespace Logvu.Tui;

/// <summary>
/// The question of <see cref="EnvScriptTrust"/> in a dialog: the file's name, the script's command line and the folder to trust. Each text is
/// cut in the middle to a width that fits a narrow terminal, so that a long path does not stretch the dialog.
/// </summary>
internal static class TrustDialog
{
    /// <summary>The most columns of a path or a command line the dialog shows.</summary>
    internal const int TextColumns = 60;

    /// <summary>Asks the question. Trust and run is the default; Cancel and Esc decline.</summary>
    /// <returns>True when the user trusts the folder.</returns>
    public static bool Ask(IApplication app, TrustQuestion question)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(question);

        string message = Message(question);
        return Confirm.Choose(app, "Trust folder", message, "_Trust and run", "_Cancel") == 0;
    }

    /// <summary>The text of the dialog, as the three lines of the question.</summary>
    internal static string Message(TrustQuestion question) =>
        $"{FilePaths.CutMiddle(question.FileName, TextColumns)} runs a script when it is opened:\n"
        + $"{FilePaths.CutMiddle(question.Command, TextColumns)}\n\n"
        + $"Trust {FilePaths.CutMiddle(question.Folder, TextColumns)} and run it?";
}
