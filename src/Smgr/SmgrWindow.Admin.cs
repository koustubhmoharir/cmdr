using System.Diagnostics;
using Cleanup.Tui;
using Services.Core;
using Shared.Tui;

namespace Smgr;

public sealed partial class SmgrWindow
{
    private const string RestartVerb = "Restart";

    /// <summary>Whether this smgr runs with the rights of an administrator, so that nothing is elevated for it.</summary>
    internal bool Elevated { get; init; } = Environment.IsPrivilegedProcess;

    // Starts the elevated smgr of Windows.
    internal AdminStart Admin { get; init; } = AdminStart.ForThisSystem();

    /// <summary>What to run with sudo once the window has ended, or null.</summary>
    internal AdminTarget? RestartWithSudo { get; private set; }

    private string AppName => !Elevated ? AppTitle
        : ProcessesOnWindows ? $"{AppTitle} [administrator]" : $"{AppTitle} [root]";

    // The command of every tab's palette that starts smgr again with the rights. Nothing when it has them.
    internal IEnumerable<PaletteCommand> RestartCommands() => Elevated
        ? []
        : [new(ProcessesOnWindows ? "Restart as administrator" : "Restart with sudo", Restart)];

    // The elevated smgr opens on what is shown now. A log is of the services.
    private AdminTarget Target()
    {
        if (_active?.Session is not CleanupSession cleanup) return new(_active?.Fixed ?? FixedTab.Services, null);

        // A config that the command line would refuse is left out: the elevated smgr would end with that alone.
        string? config = !IsDefaultConfig(cleanup.Path) && CleanupSessions.Refusal(cleanup.Path) == null ? cleanup.Path : null;
        return new(FixedTab.Cleanup, config);
    }

    private void Restart()
    {
        if (_active?.Session.View is not { } view) return;

        // The terminal is released after the key that asked for this has been dealt with.
        App.Invoke(() =>
        {
            if (_closing || _active?.Session.View != view) return;
            AdminTarget target = Target();
            if (ProcessesOnWindows)
            {
                Settle(_tabs.ToArray(), RestartVerb, () =>
                {
                    if (Admin.StartElevated(target) is { } failure) ShowInfo(TextWidth.Clean(failure));
                    else App.RequestStop(this);
                });
                return;
            }

            // The password is asked for while everything is still here, so that a cancelled prompt loses nothing.
            var validate = new ProcessStartInfo(LinuxCommands.Sudo) { UseShellExecute = false };
            validate.ArgumentList.Add("-v");
            if (Authenticate!(validate, view) != 0)
            {
                ShowInfo("Cannot restart with sudo · Authentication cancelled or unavailable.");
                return;
            }

            Settle(_tabs.ToArray(), RestartVerb, () =>
            {
                RestartWithSudo = target;
                App.RequestStop(this);
            });
        });
    }
}
