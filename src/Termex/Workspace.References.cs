using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Termex;

public sealed partial class Workspace
{
    private ReferenceView? _references;
    private CancellationTokenSource? _referenceLoading;
    internal ReferenceView? DockedReferences => _references;

    internal void ShowReferences(ReferenceView view, string sourcePath, int sourceLine, CancellationTokenSource loading)
    {
        CloseReferences(false);
        _references = view;
        _referenceLoading = loading;
        view.FocusEditor += () =>
        {
            if (_references == view && Active is TextEditorSession text) text.Editor.Area.SetFocus();
        };
        view.Jump += location => GoToCode(location.Path, location.Start.Line + 1, location.Start.Character);
        view.Close += () =>
        {
            if (_references == view) CloseReferences(true);
            else CloseReferenceTab(view);
        };
        view.Detach += () => DetachReferences(view, sourcePath, sourceLine);
        view.X = 0;
        view.Width = Dim.Fill();
        Add(view);
        UpdateReferencesLayout();
        view.SetFocus();
    }

    private void UpdateReferencesLayout()
    {
        bool visible = _references != null && !_browserShown && _active?.Session is TextEditorSession;
        _area.Height = visible
            ? Dim.Func(_ => Math.Max(1, Viewport.Height - 2 - Math.Max(5, (Viewport.Height - 2) / 3)))
            : Dim.Fill();
        if (_references == null) return;
        _references.Visible = visible;
        _references.Y = Pos.Bottom(_area);
        _references.Height = Dim.Fill();
    }

    private void CloseReferences(bool focus)
    {
        var view = _references;
        _references = null;
        _referenceLoading?.Cancel();
        _referenceLoading?.Dispose();
        _referenceLoading = null;
        if (view != null) { Remove(view); view.Dispose(); }
        UpdateReferencesLayout();
        if (focus && Active is TextEditorSession text) text.Editor.Area.SetFocus();
    }

    private void DetachReferences(ReferenceView view, string path, int line)
    {
        if (_references != view) return;
        _references = null;
        var loading = _referenceLoading;
        _referenceLoading = null;
        Remove(view);
        view.Detached = true;
        view.X = 0;
        view.Y = 0;
        view.Width = Dim.Fill();
        view.Height = Dim.Fill();
        var session = new ReferenceSession(view, path, line, loading);
        var tab = new Tab(session, null, "") { Origin = _active?.Origin };
        _tabs.Add(tab);
        view.Visible = false;
        _area.Add(view);
        UpdateReferencesLayout();
        Select(tab);
    }

    private void CloseReferenceTab(ReferenceView view)
    {
        var tab = _tabs.FirstOrDefault(t => t.Session.View == view);
        if (tab != null) Close(tab.Session);
    }

    private sealed class ReferenceSession(ReferenceView view, string path, int line, CancellationTokenSource? loading) : IEditorSession
    {
        public View View => view;
        public string Path => path;
        public string Label => $"Refs {System.IO.Path.GetFileName(path)}:{line}";
        public bool IsDirty => false;
        public bool IsBusy => false;
        public long Revision => 0;
        public string? LossWarning => null;
        public event Action? Changed { add { } remove { } }
        public bool PrepareToLeave() => true;
        public void Activate() { }
        public void Deactivate() { }
        public void Save(Action<bool> completed) => completed(false);
        public void Dispose() { loading?.Cancel(); loading?.Dispose(); view.Dispose(); }
    }
}
