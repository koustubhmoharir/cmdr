using System.Diagnostics;
using Services.Core;
using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Termex;

internal enum SudoMode { Ask, Auto, Off }

public sealed partial class Workspace
{
    private static bool ServicesAvailable => OperatingSystem.IsLinux() || OperatingSystem.IsWindows();
    internal IServiceManager ServiceManager { get; init; } = OperatingSystem.IsWindows()
        ? new WindowsServices(ServiceElevation.RunAsync) : new Systemd();
    internal Func<string, IServiceEvents> EventReader { get; init; } = unit => new WindowsEvents(unit);
    internal Func<ServiceScope, string, bool, ProcessStartInfo> JournalCommand { get; init; } = LinuxCommands.Journal;
    internal Func<ProcessStartInfo, View, int?>? Authenticate { get; set; }
    internal SudoMode Sudo { get; set; }

    internal void OpenServices()
    {
        if (_closing || !ServicesAvailable) return;
        if (_tabs.FirstOrDefault(t => t.Session is ServicesSession) is { } tab) Select(tab);
        else OpenTool(new ServicesSession(this));
    }

    internal void OpenJournal(ServiceScope scope, string unit, bool sudo)
    {
        if (_closing) return;
        bool windows = ServiceManager.IsWindows;
        if (windows && (sudo || scope != ServiceScope.System)) return;
        var comparison = windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var existing = _tabs.FirstOrDefault(t => t.Session is JournalTab j && j.Scope == scope && j.Unit.Equals(unit, comparison));
        if (existing?.Session is JournalTab journal)
        {
            if (Select(existing)) journal.Reopen(sudo);
        }
        else OpenTool(new JournalTab(this, scope, unit, sudo, windows ? EventReader(unit) : null));
    }

    // Opens a tab that owns no file. In the background it is only added, and the tab that is shown keeps the focus.
    private void OpenTool(ToolSession session, bool background = false)
    {
        var tab = new Tab(session, null, "");
        View view = session.View;
        view.Width = Dim.Fill();
        view.Height = Dim.Fill();
        view.Visible = false;
        DialogScope.Mark(view);
        _tabs.Add(tab);
        _area.Add(view);
        session.Changed += Refresh;
        if (background)
        {
            Refresh();
            return;
        }

        if (Select(tab)) return;
        session.Changed -= Refresh;
        _tabs.Remove(tab);
        _area.Remove(view);
        session.Dispose();
    }
}

// These tabs own no file. Path supplies a display label only.
internal abstract class ToolSession(Workspace workspace) : IEditorSession
{
    protected Workspace Host => workspace;
    protected bool Disposed { get; private set; }
    public abstract View View { get; }
    public abstract string Path { get; }
    public event Action? Changed;
    protected void Relabel() => Changed?.Invoke();
    public bool IsDirty => false;
    public bool IsBusy => false;
    public long Revision => 0;
    public string? LossWarning => null;
    public bool PrepareToLeave() => true;
    public virtual void Activate() { }
    public virtual void Deactivate() { }
    public void Save(Action<bool> completed) => completed(false);
    public virtual void Dispose()
    {
        Disposed = true;
        DisposeView();
    }

    protected virtual void DisposeView() => View.Dispose();

    // How administrator access is asked for, which the question names.
    protected virtual bool ElevatesByUac => Host.ServiceManager.IsWindows;

    protected void OfferElevation(string operation, Action<bool> answer)
    {
        if (Host.Sudo == SudoMode.Off || Host.Active != this) { answer(false); return; }
        if (Host.Sudo == SudoMode.Auto) { answer(true); return; }
        Confirm.Choose(Host.App, View, "Additional privileges required",
            ElevatesByUac
                ? $"{operation} as administrator?\nWindows may prompt for each action. Auto allows future requests in this workspace."
                : $"{operation} using sudo?\nSudo may prompt in the terminal. Auto also allows future sudo requests in this workspace.",
            ["_Cancel", "_Once", "_Auto"], choice =>
            {
                if (Disposed) return;
                if (choice == 2) Host.Sudo = SudoMode.Auto;
                answer(choice is 1 or 2);
            });
    }

    // The sudo or UAC setting, which all tool tabs of the workspace share.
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
