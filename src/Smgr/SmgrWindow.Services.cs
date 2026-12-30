using System.Diagnostics;
using Services.Core;

namespace Smgr;

public sealed partial class SmgrWindow
{
    internal IServiceManager ServiceManager { get; init; } = OperatingSystem.IsWindows()
        ? new WindowsServices(ServiceElevation.RunAsync) : new Systemd();
    internal Func<string, IServiceEvents> EventReader { get; init; } = unit => new WindowsEvents(unit);
    internal Func<ServiceScope, string, bool, ProcessStartInfo> JournalCommand { get; init; } = LinuxCommands.Journal;
    internal SudoMode Sudo { get; set; }

    internal void OpenServices()
    {
        if (_closing) return;
        Start();
        Select(_tabs.First(t => t.Session is ServicesSession));
    }

    internal void OpenJournal(ServiceScope scope, string unit, bool sudo)
    {
        if (_closing) return;
        bool windows = ServiceManager.IsWindows;
        if (windows && (sudo || scope != ServiceScope.System)) return;
        var comparison = windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        Start();
        var existing = _tabs.FirstOrDefault(t => t.Session is JournalTab j && j.Scope == scope && j.Unit.Equals(unit, comparison));
        if (existing?.Session is JournalTab journal)
        {
            if (Select(existing)) journal.Reopen(sudo);
            return;
        }

        Tab tab = Add(new JournalTab(this, scope, unit, sudo, windows ? EventReader(unit) : null));
        if (Select(tab)) return;
        tab.Session.Changed -= Refresh;
        _tabs.Remove(tab);
        _area.Remove(tab.Session.View);
        tab.Session.Dispose();
    }
}
