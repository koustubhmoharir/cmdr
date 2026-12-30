using System.Diagnostics;
using Shared.Tui;

namespace Smgr;

internal enum SudoMode { Ask, Auto, Off }

// A tab whose requests may need sudo, or UAC on Windows.
internal abstract class ElevatingSession(SmgrWindow window) : ToolSession
{
    protected SmgrWindow Host => window;

    // How administrator access is asked for, which the question names.
    protected virtual bool ElevatesByUac => Host.ServiceManager.IsWindows;

    protected void OfferElevation(string operation, Action<bool> answer)
    {
        // With the rights of an administrator there is nothing more to ask for.
        if (Host.Elevated || Host.Sudo == SudoMode.Off || Host.Active != this) { answer(false); return; }
        if (Host.Sudo == SudoMode.Auto) { answer(true); return; }
        Confirm.Choose(Host.App, View, "Additional privileges required",
            ElevatesByUac
                ? $"{operation} as administrator?\nWindows may prompt for each action. Auto allows future requests until smgr closes."
                : $"{operation} using sudo?\nSudo may prompt in the terminal. Auto also allows future sudo requests until smgr closes.",
            ["_Cancel", "_Once", "_Auto"], choice =>
            {
                if (Disposed) return;
                if (choice == 2) Host.Sudo = SudoMode.Auto;
                answer(choice is 1 or 2);
            });
    }

    // The sudo or UAC setting, which all tabs of the window share.
    protected void ChooseSudoMode(Action<SudoMode?> chosen)
    {
        bool windows = ElevatesByUac;
        Confirm.Choose(Host.App, View, windows ? "UAC" : "Sudo",
            windows ? "Ask before requesting administrator access, request it automatically when required, or turn it off. Windows may prompt each time."
                : "Ask before using sudo, try it automatically when required, or turn it off for new requests. Existing log readers continue.",
            ["_Ask", "_Auto", "_Off"], choice =>
            {
                if (choice.HasValue) Host.Sudo = (SudoMode)choice.Value;
                chosen((SudoMode?)choice);
            });
    }

    protected int? Prompt(ProcessStartInfo command) =>
        !Disposed && Host.Active == this && Host.Sudo != SudoMode.Off ? Host.Authenticate?.Invoke(command, View) : null;
}
