using System.Globalization;
using Shared.Core;
using Shared.Tui.Files;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

internal sealed class ConflictReviewModel
{
    internal sealed class Node(string path, string name, int depth)
    {
        internal string Path = path;
        internal string Name = name;
        internal int Depth = depth;
        internal FileConflict? Item;
        internal Node? Parent;
        internal List<Node> Children = [];
        internal bool Expanded = true;
    }

    private readonly ConflictBatch _batch;
    private readonly List<Node> _roots = [];
    internal readonly Dictionary<string, ConflictDecision> Decisions = new(StringComparer.Ordinal);
    internal readonly HashSet<string> Checked = new(StringComparer.Ordinal);
    internal List<Node> Rows = [];
    internal string Filter = "";
    internal bool UnresolvedOnly;
    internal int Cursor;

    internal ConflictReviewModel(ConflictBatch batch)
    {
        _batch = batch;
        var nodes = new Dictionary<string, Node>(StringComparer.Ordinal);
        foreach (FileConflict item in batch.Items)
        {
            if (!batch.IsPending)
            {
                _roots.Add(new Node(item.Target, System.IO.Path.GetFileName(item.Target), 0) { Item = item });
                continue;
            }
            string relative = System.IO.Path.GetRelativePath(batch.Destination, item.Target);
            string[] parts = relative.Split([System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            Node? parent = null;
            string path = batch.Destination;
            for (int i = 0; i < parts.Length; i++)
            {
                path = System.IO.Path.Combine(path, parts[i]);
                if (!nodes.TryGetValue(path, out Node? node))
                {
                    node = new Node(path, parts[i], i) { Parent = parent };
                    nodes.Add(path, node);
                    if (parent is null) _roots.Add(node); else parent.Children.Add(node);
                }
                parent = node;
            }
            if (parent is not null)
            {
                if (parent.Item is null) parent.Item = item;
                else
                {
                    var duplicate = new Node(parent.Path, parent.Name, parent.Depth) { Parent = parent.Parent, Item = item };
                    if (parent.Parent is null) _roots.Add(duplicate); else parent.Parent.Children.Add(duplicate);
                }
            }
        }
        Refresh();
    }

    internal bool Matches(FileConflict item) => (!UnresolvedOnly || !Decisions.ContainsKey(item.Source)) &&
        (Filter.Length == 0 || item.Source.Contains(Filter, StringComparison.OrdinalIgnoreCase) || item.Target.Contains(Filter, StringComparison.OrdinalIgnoreCase));
    internal IEnumerable<FileConflict> Matching(Node node)
    {
        if (node.Item is { } item && Matches(item)) yield return item;
        foreach (Node child in node.Children)
            foreach (FileConflict descendant in Matching(child)) yield return descendant;
    }
    internal void Refresh()
    {
        Rows.Clear();
        void Add(Node node)
        {
            if (!Matching(node).Any()) return;
            Rows.Add(node);
            if (node.Expanded) foreach (Node child in node.Children) Add(child);
        }
        foreach (Node root in _roots) Add(root);
        Cursor = Math.Clamp(Cursor, 0, Math.Max(0, Rows.Count - 1));
    }
    internal Node? Current => Cursor < Rows.Count ? Rows[Cursor] : null;
    internal void Toggle(Node node)
    {
        var items = Matching(node).ToArray();
        bool set = items.Any(i => !Checked.Contains(i.Source));
        foreach (var item in items) { if (set) Checked.Add(item.Source); else Checked.Remove(item.Source); }
    }
    internal char Box(Node node)
    {
        var items = Matching(node).ToArray();
        int count = items.Count(i => Checked.Contains(i.Source));
        return count == 0 ? ' ' : count == items.Length ? 'x' : '-';
    }
    internal FileConflict[] Targets()
    {
        var selected = _batch.Items.Where(i => Checked.Contains(i.Source) && Matches(i)).ToArray();
        return selected.Length > 0 ? selected : Current is { } node ? Matching(node).ToArray() : [];
    }
    internal static bool Compatible(FileConflict item, ConflictAction action) => action switch
    {
        ConflictAction.Overwrite => item.CanOverwrite,
        ConflictAction.Merge => item.SourceIsFolder && item.TargetIsFolder && !item.IncomingCollision,
        ConflictAction.RenameExisting => item.CanRenameExisting && !item.IncomingCollision,
        _ => true,
    };
    internal void SetAllExpanded(bool value)
    {
        void Set(Node n) { n.Expanded = value; foreach (var c in n.Children) Set(c); }
        foreach (var n in _roots) Set(n);
        Refresh();
    }
}

internal sealed class ConflictReviewDialog : Dialog<ConflictResolution?>, IScopedDialog
{
    private readonly IApplication _app;
    private readonly ConflictBatch _batch;
    private readonly string? _dateFormat;
    private readonly ConflictReviewModel _model;
    private readonly ReviewView _view;

    private ConflictReviewDialog(IApplication app, ConflictBatch batch, string? dateFormat)
    {
        _app = app;
        _batch = batch;
        _dateFormat = dateFormat;
        _model = new(batch);
        Title = batch.IsPending ? "Pending conflicts" : "Review conflicts";
        Width = Dim.Fill();
        Height = Dim.Fill();
        _view = new ReviewView(this, _model) { Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        Add(_view);
        Initialized += (_, _) => _view.SetFocus();
        TabRing.Attach(this);
    }
    internal static void Ask(IApplication app, View from, ConflictBatch batch, string? dateFormat, Action<ConflictResolution?> done)
    {
        var dialog = new ConflictReviewDialog(app, batch, dateFormat);
        DialogScope.Show(app, from, dialog, closed => done(closed.Result));
    }
    public override void RequestStop() { if (!DialogScope.Stop(this)) base.RequestStop(); }
    private void Changed() { _model.Refresh(); _view.EnsureVisible(); _view.SetNeedsDraw(); }
    private void Apply(ConflictAction action)
    {
        var items = _model.Targets();
        if (items.Length == 0 || items.Any(i => !ConflictReviewModel.Compatible(i, action))) { _view.Message = "This action is not available for every selected item."; _view.SetNeedsDraw(); return; }
        void Assign()
        {
            foreach (var item in items) _model.Decisions[item.Source] = new(action);
            foreach (var item in items) _model.Checked.Remove(item.Source);
            Changed();
        }
        if (action is ConflictAction.RenameNew or ConflictAction.RenameExisting)
        {
            ConflictPrompts.Rename(_app, this, _batch, items, action == ConflictAction.RenameExisting, _model.Decisions, result =>
            {
                if (result is null) return;
                foreach (var (path, decision) in result) _model.Decisions[path] = decision;
                foreach (var item in items) _model.Checked.Remove(item.Source);
                Changed();
            });
        }
        else Assign();
    }
    private void Single()
    {
        if (_model.Current?.Item is not { } item || !_model.Matches(item)) return;
        ConflictPrompts.Single(_app, this, _batch, item, _model.Decisions, _dateFormat, decision =>
        {
            if (decision is null) return;
            _model.Decisions[item.Source] = decision;
            _model.Checked.Remove(item.Source);
            Changed();
        });
    }
    private void Finish()
    {
        if (!_batch.IsPending && _model.Decisions.Count != _batch.Items.Count) { _view.Message = "Resolve every conflict, or skip undecided items."; _view.SetNeedsDraw(); return; }
        if (_model.Decisions.Count == 0) { _view.Message = "Choose at least one action."; _view.SetNeedsDraw(); return; }
        void Complete()
        {
            Result = new ConflictResolution(new Dictionary<string, ConflictDecision>(_model.Decisions));
            RequestStop();
        }
        int overwrites = _model.Decisions.Values.Count(d => d.Action == ConflictAction.Overwrite);
        if (overwrites > 0 || _model.Decisions.Values.Any(d => d.OverwriteChildren)) Confirm.Ask(_app, this, "Overwrite", "Apply decisions that may overwrite existing items?", yes => { if (yes) Complete(); });
        else Complete();
    }
    private IReadOnlyList<PaletteCommand> Commands() =>
    [
        new("Resolve item", Single, "Enter"), new("Overwrite", () => Apply(ConflictAction.Overwrite), "O"),
        new("Merge folders", () => Apply(ConflictAction.Merge), "M"), new("Rename incoming", () => Apply(ConflictAction.RenameNew), "R"),
        new("Rename existing", () => Apply(ConflictAction.RenameExisting), "Shift+R"), new("Skip", () => Apply(ConflictAction.Skip), "S"),
        new("Skip undecided", SkipUndecided, ""), new("Apply decisions", Finish, "Ctrl+Enter"),
        new("Filter paths", Filter, "Ctrl+F"), new("Unresolved only", () => { _model.UnresolvedOnly = !_model.UnresolvedOnly; Changed(); }, "U"),
    ];
    private void SkipUndecided() { foreach (var item in _batch.Items.Where(i => _model.Matches(i) && !_model.Decisions.ContainsKey(i.Source))) _model.Decisions[item.Source] = new(ConflictAction.Skip); Changed(); }
    private void Filter() => TextInputDialog.Ask(_app, this, "Filter paths", _model.Filter, text => { if (text is not null) { _model.Filter = text; Changed(); } });
    private sealed class ReviewView(ConflictReviewDialog owner, ConflictReviewModel model) : View
    {
        private int _top;
        private int? _anchor;
        internal string Message = "";
        private int VisibleRows => Math.Max(1, Viewport.Height - 5);
        internal void EnsureVisible()
        {
            _top = Math.Clamp(_top, 0, Math.Max(0, model.Rows.Count - VisibleRows));
            if (model.Cursor < _top) _top = model.Cursor;
            if (model.Cursor >= _top + VisibleRows) _top = model.Cursor - VisibleRows + 1;
        }
        protected override bool OnDrawingContent(DrawContext? context)
        {
            int width = Viewport.Width, height = Viewport.Height;
            if (width <= 0 || height <= 0) return true;
            EnsureVisible();
            SetAttribute(GetAttributeForRole(VisualRole.Normal));
            void Line(int y, string text)
            {
                if (y < 0 || y >= height) return;
                Move(0, y); AddStr(TextWidth.Fit(TextWidth.Clean(text), width));
            }
            Line(0, $"{owner._batch.Items.Count} conflicts  {model.Decisions.Count} resolved  {model.Checked.Count} checked  {(model.UnresolvedOnly ? "unresolved only " : "")}{(model.Filter.Length > 0 ? "filter: " + model.Filter : "")}");
            int actionWidth = Math.Min(20, Math.Max(0, width / 3));
            int sizeWidth = width >= 72 ? 12 : 0;
            int nameWidth = Math.Max(0, width - 4 - actionWidth - sizeWidth * 2);
            Line(1, "    " + TextWidth.Fit("Name", nameWidth) + (sizeWidth > 0 ? TextWidth.FitRight("Incoming", sizeWidth) + TextWidth.FitRight("Existing", sizeWidth) : "") + TextWidth.Fit(" Action", actionWidth));
            for (int y = 0; y < VisibleRows; y++)
            {
                int index = _top + y;
                if (index >= model.Rows.Count) { Line(y + 2, ""); continue; }
                var node = model.Rows[index];
                string marker = node.Children.Count > 0 ? node.Expanded ? "▾" : "▸" : " ";
                string action = node.Item is { } item && model.Decisions.TryGetValue(item.Source, out var d) ? ActionText(d.Action) + (d.Name is null ? "" : ": " + d.Name) : "";
                string name = new string(' ', Math.Min(node.Depth * 2, 20)) + marker + " " + node.Name;
                var matching = model.Matching(node).ToArray();
                string count = node.Children.Count > 0 ? $" ({matching.Length}, {matching.Count(i => !model.Decisions.ContainsKey(i.Source))} unresolved)" : "";
                string sizes = sizeWidth > 0 ? TextWidth.FitRight(node.Item is { } source ? Size(source.SourceSize) : "", sizeWidth) + TextWidth.FitRight(node.Item is { } target ? Size(target.TargetSize) : "", sizeWidth) : "";
                string row = $"[{model.Box(node)}] " + TextWidth.Fit(TextWidth.Truncate(TextWidth.Clean(name + count), nameWidth), nameWidth) + sizes + TextWidth.Truncate(TextWidth.Clean(" " + action), actionWidth);
                if (index == model.Cursor) SetAttribute(SelectionColors.OnOwnColor(GetAttributeForRole(VisualRole.Normal), App?.Driver?.DefaultAttribute, !HasFocus));
                Line(y + 2, row);
                SetAttribute(GetAttributeForRole(VisualRole.Normal));
            }
            var current = model.Current?.Item;
            Line(height - 3, current is null ? model.Current?.Path ?? "" : Detail("Source: ", current.Source, current.SourceSize, current.SourceModified, width));
            Line(height - 2, Message.Length > 0 ? Message : current is null ? "" : Detail("Target: ", current.Target, current.TargetSize, current.TargetModified, width));
            Line(height - 1, "Ctrl+Enter Apply   Esc Back   Ctrl+F1 Commands   Space Check   Enter Resolve");
            return true;
        }
        private string Detail(string label, string path, long? size, DateTime? date, int width)
        {
            string suffix = "  " + Size(size) + "  " + Date(date);
            return label + FilePaths.CutMiddle(TextWidth.Clean(path), Math.Max(0, width - TextWidth.Columns(label) - TextWidth.Columns(suffix))) + suffix;
        }
        private static string Size(long? value) => value is { } bytes ? ByteSize.Format(bytes, CultureInfo.CurrentCulture) : "?";
        private string Date(DateTime? value) => value is { } date
            ? ModifiedText.Format(date, ModifiedText.Split(ModifiedText.Pattern(owner._dateFormat, CultureInfo.CurrentCulture)), CultureInfo.CurrentCulture)
            : "?";
        private static string ActionText(ConflictAction action) => action switch
        {
            ConflictAction.RenameExisting => "Rename existing",
            ConflictAction.RenameNew => "Rename incoming",
            _ => action.ToString(),
        };
        private void MoveCursor(int index, bool range = false)
        {
            int old = model.Cursor;
            model.Cursor = Math.Clamp(index, 0, Math.Max(0, model.Rows.Count - 1));
            if (range)
            {
                _anchor ??= old;
                for (int i = Math.Min(_anchor.Value, model.Cursor); i <= Math.Max(_anchor.Value, model.Cursor) && i < model.Rows.Count; i++)
                    foreach (var item in model.Matching(model.Rows[i])) model.Checked.Add(item.Source);
            }
            else _anchor = null;
            if (model.Cursor < _top) _top = model.Cursor;
            if (model.Cursor >= _top + VisibleRows) _top = model.Cursor - VisibleRows + 1;
            SetNeedsDraw();
        }
        protected override bool OnKeyDown(Key key)
        {
            Message = "";
            if (key == Key.Esc) { owner.RequestStop(); return true; }
            if (key == CommandPalette.OpenKey) { CommandPalette.Show(owner._app, owner.Commands()); return true; }
            if (key == Key.CursorDown || key == Key.CursorDown.WithShift) { MoveCursor(model.Cursor + 1, key == Key.CursorDown.WithShift); return true; }
            if (key == Key.CursorUp || key == Key.CursorUp.WithShift) { MoveCursor(model.Cursor - 1, key == Key.CursorUp.WithShift); return true; }
            if (key == Key.PageDown) { MoveCursor(model.Cursor + VisibleRows); return true; }
            if (key == Key.PageUp) { MoveCursor(model.Cursor - VisibleRows); return true; }
            if (key == Key.Home) { MoveCursor(0); return true; }
            if (key == Key.End) { MoveCursor(model.Rows.Count - 1); return true; }
            if (key == Key.CursorRight && model.Current is { } right) { if (!right.Expanded) { right.Expanded = true; owner.Changed(); } else if (right.Children.Count > 0) MoveCursor(model.Cursor + 1); return true; }
            if (key == Key.CursorLeft && model.Current is { } left) { if (left.Expanded && left.Children.Count > 0) { left.Expanded = false; owner.Changed(); } else if (left.Parent is { } parent) MoveCursor(model.Rows.IndexOf(parent)); return true; }
            if (key == Key.D0.WithAlt) { model.SetAllExpanded(model.Rows.Any(n => n.Children.Count > 0 && !n.Expanded)); EnsureVisible(); SetNeedsDraw(); return true; }
            if (key == Key.Space && model.Current is { } node) { model.Toggle(node); SetNeedsDraw(); return true; }
            if (key == Key.A.WithCtrl) { foreach (var item in owner._batch.Items.Where(model.Matches)) model.Checked.Add(item.Source); SetNeedsDraw(); return true; }
            if (key == Key.A.WithCtrl.WithShift) { foreach (var item in owner._batch.Items.Where(model.Matches)) model.Checked.Remove(item.Source); SetNeedsDraw(); return true; }
            if (key == Key.F.WithCtrl) { owner.Filter(); return true; }
            if (key == Key.U) { model.UnresolvedOnly = !model.UnresolvedOnly; owner.Changed(); return true; }
            if (key == Key.Enter.WithCtrl) { owner.Finish(); return true; }
            if (key == Key.Enter) { owner.Single(); return true; }
            if (key == Key.O) { owner.Apply(ConflictAction.Overwrite); return true; }
            if (key == Key.M) { owner.Apply(ConflictAction.Merge); return true; }
            if (key == Key.R.WithShift) { owner.Apply(ConflictAction.RenameExisting); return true; }
            if (key == Key.R) { owner.Apply(ConflictAction.RenameNew); return true; }
            if (key == Key.S) { owner.Apply(ConflictAction.Skip); return true; }
            if (key == Key.Delete) { foreach (var item in model.Targets()) { model.Decisions.Remove(item.Source); model.Checked.Remove(item.Source); } owner.Changed(); return true; }
            return base.OnKeyDown(key);
        }
        protected override bool OnMouseEvent(Mouse mouse)
        {
            Message = "";
            if (mouse.Flags.HasFlag(MouseFlags.WheeledUp)) { MoveCursor(model.Cursor - 3); return true; }
            if (mouse.Flags.HasFlag(MouseFlags.WheeledDown)) { MoveCursor(model.Cursor + 3); return true; }
            if (mouse.Position is { } footer && footer.Y == Viewport.Height - 1 && mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
            {
                if (footer.X < 19) owner.Finish();
                else if (footer.X < 30) owner.RequestStop();
                else if (footer.X < 49) CommandPalette.Show(owner._app, owner.Commands());
                else if (footer.X < 63 && model.Current is { } node) { model.Toggle(node); SetNeedsDraw(); }
                else if (footer.X >= 63 && footer.X < 76) owner.Single();
                return true;
            }
            if (mouse.Position is not { } point || point.Y < 2 || point.Y >= 2 + VisibleRows) return base.OnMouseEvent(mouse);
            int index = _top + point.Y - 2;
            if (index >= model.Rows.Count) return true;
            if (mouse.Flags.HasFlag(MouseFlags.RightButtonClicked))
            {
                MoveCursor(index); CommandPalette.ShowContext(owner._app, new System.Drawing.Rectangle(mouse.ScreenPosition, new System.Drawing.Size(1, 1)), [owner.Commands()]); return true;
            }
            if (mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked)) { MoveCursor(index); owner.Single(); return true; }
            if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
            {
                SetFocus(); MoveCursor(index);
                if (point.X < 3) model.Toggle(model.Rows[index]);
                else if (point.X == 4 + Math.Min(model.Rows[index].Depth * 2, 20) && model.Rows[index].Children.Count > 0) { model.Rows[index].Expanded = !model.Rows[index].Expanded; model.Refresh(); }
                SetNeedsDraw(); return true;
            }
            return base.OnMouseEvent(mouse);
        }
    }
}
