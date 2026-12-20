using Logvu.Core.Config;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;

namespace Logvu.Tui;

/// <summary>
/// The question of <see cref="EnvScriptTrust"/> in a dialog, including the script and the scope of trust.
/// </summary>
internal static class TrustDialog
{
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

        Confirm.Choose(app, from, "Trust folder", Fields(question), ["_Trust and run", "_Cancel"], choice => answered(choice == 0));
    }

    /// <summary>The fields of the dialog, including the scope of the approval.</summary>
    internal static IReadOnlyList<DialogField> Fields(TrustQuestion question) =>
    [
        new("File", question.FileName, FieldKind.File),
        new("Folder", question.Folder, FieldKind.Folder),
        new("", "Opening this file runs the script.", FieldKind.Warning),
        new("", "Trust also covers subfolders and Termex language servers.", FieldKind.Warning),
        new("Command", question.Command)
    ];
}
