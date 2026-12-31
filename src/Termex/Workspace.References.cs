using Shared.Tui;
using Shared.Core;
using Terminal.Gui.Input;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;
using Terminal.Gui.ViewBase;
using Termex.Lsp;

namespace Termex;

public sealed partial class Workspace
{
    private ReferenceView? _references;
    private FilePreview? _referencePreview;
    private ReferenceView? _previewOwner;
    private CodeLocation? _previewLocation;
    private ReferenceRule? _referenceRule;
    private int? _referenceHeight;

    private sealed class ReferenceRule(Action<int> resize) : View
    {
        private bool _dragging;
        private int _lastY;
        protected override bool OnDrawingContent(DrawContext? context)
        {
            SetAttribute(new Attribute(BarColors.TargetBackground, GetAttributeForRole(VisualRole.Normal).Background));
            Move(0, 0);
            AddStr(new string('─', Math.Max(0, Viewport.Width)));
            return true;
        }
        protected override bool OnMouseEvent(Mouse mouse)
        {
            if (_dragging && mouse.Flags.HasFlag(MouseFlags.LeftButtonReleased))
            {
                _dragging = false;
                App?.Mouse.UngrabMouse();
                return true;
            }
            if (_dragging && mouse.Flags.HasFlag(MouseFlags.PositionReport))
            {
                int y = mouse.ScreenPosition.Y;
                resize(y - _lastY);
                _lastY = y;
                return true;
            }
            if (mouse.Flags.HasFlag(MouseFlags.LeftButtonPressed))
            {
                _dragging = true;
                _lastY = mouse.ScreenPosition.Y;
                App?.Mouse.GrabMouse(this);
                return true;
            }
            return base.OnMouseEvent(mouse);
        }
        internal void StopDrag()
        {
            if (!_dragging) return;
            _dragging = false;
            App?.Mouse.UngrabMouse();
        }
    }

    private bool HandleReferencePreviewKey(Key key)
    {
        if (_referencePreview is not { } preview || _previewOwner is not { } owner || !owner.Visible || !owner.HasFocus || (!preview.IsShown && !preview.IsPending)) return false;
        if (DialogScope.Of(owner)?.HasOpenDialog == true) return false;
        if (key == Key.Esc && preview.FindOpen) { preview.CloseFind(); return true; }
        if (key == Key.Esc || (key == Key.CursorLeft && !preview.ShowsCursor && !preview.FindBar.HasFocus))
        {
            CloseReferencePreview();
            return true;
        }
        return false;
    }

    private void CloseReferencePreview()
    {
        if (_referencePreview is not { } preview || _previewOwner is not { } owner) return;
        preview.Close();
        preview.FindBar.Visible = false;
        owner.SetFocus();
    }

    private void PreviewReference(ReferenceView owner, CodeLocation location)
    {
        if (_previewOwner != owner)
        {
            if (_referencePreview is { } old && _previewOwner is { } previous)
            {
                old.Close();
                previous.Remove(old.FindBar);
                previous.Remove(old);
                old.FindBar.Dispose();
                old.Dispose();
            }
            var preview = new FilePreview(App) { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(1) };
            preview.Changed += () => owner.PreviewChanged(preview);
            _referencePreview = preview;
            _previewOwner = owner;
            owner.Add(preview, preview.FindBar);
            preview.CloseRequested += CloseReferencePreview;
            preview.Notice += message => { if (!preview.IsShown) CloseReferencePreview(); ShowInfo(message); };
            preview.OpenRequested += (_, place) =>
            {
                if (_previewLocation is not { } target) return;
                CloseReferencePreview();
                owner.Open(place == null ? target : target with { Start = new(place.Line - 1, place.Column) });
            };
        }
        _previewLocation = location;
        var buffer = _tabs.Select(t => t.Session).OfType<TextEditorSession>()
            .FirstOrDefault(t => PathComparison.Comparer.Equals(t.Path, location.Path));
        string? text = buffer?.Editor.Area.Document?.Text;
        _referencePreview!.Read = (path, cancellation) => text is null ? ReadReference(path, cancellation) :
            new PreviewRead(new PreviewFile(path, text, false, 0, default, PreviewText.Layout(text)), null);
        _referencePreview.BeginAt(location.Path, new SearchQuery(owner.Symbol ?? "", true, false, false), location.Start.Line + 1, location.Start.Character);
    }
    // A file that cannot be shown closes the reference preview, so a message about a link is a refusal here.
    private static PreviewRead ReadReference(string path, CancellationToken cancellation)
    {
        PreviewRead read = PreviewText.ReadFile(path, cancellation);
        return read.File is { IsMessage: true } message ? new PreviewRead(null, message.Text) : read;
    }

    private CancellationTokenSource? _referenceLoading;
    internal ReferenceView? DockedReferences => _references;

    internal void ShowReferences(ReferenceView view, string sourcePath, int sourceLine, CancellationTokenSource loading, Action<CodeLocation>? navigate = null)
    {
        CloseReferences(false);
        _references = view;
        DialogScope.Mark(view);
        _referenceLoading = loading;
        view.PreviewRequested += location => PreviewReference(view, location);
        view.FocusEditor += () =>
        {
            if (_references == view && Active is TextEditorSession text) text.Editor.Area.SetFocus();
        };
        view.Jump += navigate ?? (location => GoToCode(location.Path, location.Start.Line + 1, location.Start.Character));
        view.Close += () =>
        {
            if (_references == view) CloseReferences(true);
            else CloseReferenceTab(view);
        };
        view.Detach += () => DetachReferences(view, sourcePath, sourceLine);
        view.X = 0;
        view.Width = Dim.Fill();
        if (_referenceRule == null)
        {
            _referenceRule = new ReferenceRule(delta =>
            {
                int available = Math.Max(1, Viewport.Height - 3);
                int current = _referenceHeight ?? Math.Max(5, (Viewport.Height - 2) / 3);
                _referenceHeight = Math.Clamp(current - delta, 3, Math.Max(3, available - 1));
                UpdateReferencesLayout();
            }) { X = 0, Width = Dim.Fill(), Height = 1 };
            Add(_referenceRule);
        }
        Add(view);
        UpdateReferencesLayout();
        view.SetFocus();
    }

    private void UpdateReferencesLayout()
    {
        bool temporary = _temporaryBrowser != null && !_browserShown && _active != null;
        _rule.Visible = !_browserShown && !temporary;
        _area.Y = _browserShown ? 1 : temporary ? Pos.Bottom(_browserRule!) + 1 : 2;
        if (_browserRule != null)
        {
            _browserRule.Visible = temporary;
            if (!temporary) { _browserRule.StopDrag(); _browserRule.Y = 1; }
            if (temporary) _browserRule.Y = Pos.Bottom(_temporaryBrowser!);
        }
        if (_temporaryBrowser != null)
            _temporaryBrowser.Height = Dim.Func(_ => BrowserHeight());
        bool visible = !temporary && _references != null && !_browserShown && _active?.Session is TextEditorSession;
        _area.Height = visible
            ? Dim.Func(_ => Math.Max(1, Viewport.Height - 3 - Math.Clamp(
                _referenceHeight ?? Math.Max(5, (Viewport.Height - 2) / 3), 1, Math.Max(1, Viewport.Height - 4))))
            : Dim.Fill();
        if (_referenceRule != null)
        {
            _referenceRule.Visible = visible;
            if (!visible) _referenceRule.StopDrag();
            _referenceRule.Y = Pos.Bottom(_area);
        }
        if (_references == null) return;
        _references.Visible = visible;
        _references.Y = Pos.Bottom(_area) + 1;
        _references.Height = Dim.Fill();
    }

    private void CloseReferences(bool focus)
    {
        var view = _references;
        _references = null;
        _referenceLoading?.Cancel();
        _referenceLoading?.Dispose();
        _referenceLoading = null;
        if (view != null)
        {
            DialogScope.Of(view)?.CancelAll();
            ForgetReferencePreview(view);
            Remove(view);
            view.Dispose();
        }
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
        var session = new ReferenceSession(view, path, line, loading, () => ForgetReferencePreview(view));
        var tab = new Tab(session, null, "");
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

    private void ForgetReferencePreview(ReferenceView view)
    {
        if (_previewOwner != view) return;
        _previewOwner = null;
        _referencePreview = null;
        _previewLocation = null;
    }

    private sealed class ReferenceSession(ReferenceView view, string path, int line, CancellationTokenSource? loading, Action disposing) : IEditorSession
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
        public void Dispose() { disposing(); loading?.Cancel(); loading?.Dispose(); view.Dispose(); }
    }
}
