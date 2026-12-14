using Shared.Tui;
using Terminal.Gui.App;

namespace Cmdr.Tui;

/// <summary>
/// The questions that cmdr's editor factory asks in the application it is hosted in.
/// </summary>
internal static class TuiHost
{
    /// <summary>Asks whether to create a config file that does not exist. Yes (the default) means create it, in edit mode.</summary>
    public static bool AskCreate(IApplication app, string path) =>
        Confirm.Ask(app, "New config", $"{path} does not exist. Create it?");
}
