using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

internal static class ConflictPrompts
{
    private static readonly IReadOnlyDictionary<string, ConflictDecision> Empty = new Dictionary<string, ConflictDecision>();
    internal static void Ask(IApplication app, View from, ConflictBatch batch, string? dateFormat, Action<ConflictResolution?> done)
    {
        if (batch.Items.Count == 1 && (batch.IsPending || batch.SourceCount == 1))
        {
            AskSingle();
            void AskSingle() => SingleQuestion.Ask(app, from, batch, batch.Items[0], dateFormat, result =>
            {
                if (result == SingleQuestion.Cancel) { done(new ConflictResolution(Empty, true)); return; }
                if (result is null) { done(null); return; }
                ResolveSingle(app, from, batch, batch.Items[0], Empty, result.Value, decision =>
                {
                    if (decision is null) AskSingle();
                    else done(new ConflictResolution(new Dictionary<string, ConflictDecision> { [batch.Items[0].Source] = decision }));
                });
            });
            return;
        }
        Bulk();
        void Bulk() => ConflictRuleDialog.Ask(app, from, batch, choice =>
        {
            if (choice is null || (choice == ConflictRuleDialog.Cancel && batch.IsPending)) { done(null); return; }
            if (choice == ConflictRuleDialog.Cancel) { done(new ConflictResolution(Empty, true)); return; }
            if (choice == ConflictRuleDialog.Review)
            {
                ConflictReviewDialog.Ask(app, from, batch, dateFormat, result =>
                {
                    if (result is null) Bulk();
                    else done(result);
                });
                return;
            }
            if (choice is ConflictRuleDialog.RenameExisting or ConflictRuleDialog.RenameNew)
            {
                ConflictRenameDialog.Ask(app, from, batch, batch.Items, choice == ConflictRuleDialog.RenameExisting, Empty, result =>
                {
                    if (result is null) Bulk();
                    else done(new ConflictResolution(result));
                }, bulk: true);
                return;
            }
            var decisions = batch.Items.ToDictionary(i => i.Source, i => choice == ConflictRuleDialog.Skip ? new ConflictDecision(ConflictAction.Skip) : i.SourceIsFolder && i.TargetIsFolder ? new ConflictDecision(ConflictAction.Merge, OverwriteChildren: true) : new ConflictDecision(ConflictAction.Overwrite));
            done(new ConflictResolution(decisions));
        });
    }
    internal static void Rename(IApplication app, View from, ConflictBatch batch, IReadOnlyList<FileConflict> items, bool existing, IReadOnlyDictionary<string, ConflictDecision> assigned, Action<IReadOnlyDictionary<string, ConflictDecision>?> done) => ConflictRenameDialog.Ask(app, from, batch, items, existing, assigned, done, bulk: items.Count > 1);
    internal static void Single(IApplication app, View from, ConflictBatch batch, FileConflict item, IReadOnlyDictionary<string, ConflictDecision> assigned, string? dateFormat, Action<ConflictDecision?> done)
    {
        SingleQuestion.Ask(app, from, batch with { IsPending = true }, item, dateFormat, result =>
        {
            if (result is null || result == SingleQuestion.Cancel) done(null);
            else ResolveSingle(app, from, batch, item, assigned, result.Value, done);
        });
    }
    private static void ResolveSingle(IApplication app, View from, ConflictBatch batch, FileConflict item, IReadOnlyDictionary<string, ConflictDecision> assigned, int choice, Action<ConflictDecision?> done)
    {
        if (choice is SingleQuestion.RenameExisting or SingleQuestion.RenameNew)
        {
            Rename(app, from, batch, [item], choice == SingleQuestion.RenameExisting, assigned,
                result => done(result is null ? null : result[item.Source]));
            return;
        }
        done(choice switch { SingleQuestion.Overwrite => new ConflictDecision(ConflictAction.Overwrite), SingleQuestion.Merge => new ConflictDecision(ConflictAction.Merge), SingleQuestion.MergeOverwrite => new ConflictDecision(ConflictAction.Merge, OverwriteChildren: true), _ => new ConflictDecision(ConflictAction.Skip) });
    }
}

internal sealed class SingleQuestion : Dialog<int?>, IScopedDialog
{
    internal const int Overwrite = 0, Merge = 1, MergeOverwrite = 2, RenameExisting = 3, RenameNew = 4, Skip = 5, Cancel = 6;
    private readonly List<Button> _buttons = [];
    private bool _overwriteChildren;
    private SingleQuestion(IApplication app, ConflictBatch batch, FileConflict item, string? dateFormat)
    {
        Title = batch.IsRename ? "Rename: already exists" : batch.Kind switch
        {
            FileJobKind.Move => "Move: already exists",
            FileJobKind.Extract => "Extract: already exists",
            _ => "Copy: already exists",
        };
        Width = Dim.Func(_ => Math.Min(86, SuperView?.Viewport.Width ?? app.Screen.Width));
        Height = Dim.Func(_ => Math.Min(16, SuperView?.Viewport.Height ?? app.Screen.Height));
        int row = 0;
        Add(new FieldRow(10, new DialogField("Source", item.Source, item.SourceIsFolder ? FieldKind.Folder : FieldKind.File)) { X = 0, Y = row++, Width = Dim.Fill(), Height = 1 });
        foreach (DialogField field in ConflictDialog.InfoFields(item, System.Globalization.CultureInfo.CurrentCulture, dateFormat).Where(f => f.Kind != FieldKind.Warning)) Add(new FieldRow(10, field) { X = 0, Y = row++, Width = Dim.Fill(), Height = 1 });
        void Choice(string label, int value)
        {
            var button = new Button { X = 0, Y = row++, Width = Dim.Fill(), Text = label };
            button.Accepting += (_, e) =>
            {
                e.Handled = true;
                Result = value == Merge && _overwriteChildren ? MergeOverwrite : value;
                RequestStop();
            };
            _buttons.Add(button);
            Add(button);
        }
        if (item.IncomingCollision || (!item.CanOverwrite && !item.CanRenameExisting))
        {
            Add(new Label { X = 0, Y = row++, Width = Dim.Fill(), Height = 1,
                Text = item.IncomingCollision ? "Another incoming item uses this name." : "The existing item cannot be replaced or renamed." });
        }
        if (item.SourceIsFolder && item.TargetIsFolder && !item.IncomingCollision)
        {
            Choice("Merge recursively", Merge);
            var toggle = new Button { X = 0, Y = row++, Width = Dim.Fill(), Text = "[ ] Overwrite conflicting files during merge" };
            toggle.Accepting += (_, e) =>
            {
                e.Handled = true;
                _overwriteChildren = !_overwriteChildren;
                toggle.Text = _overwriteChildren ? "[x] Overwrite conflicting files during merge" : "[ ] Overwrite conflicting files during merge";
            };
            _buttons.Add(toggle);
            Add(toggle);
        }
        else if (item.CanOverwrite && !item.IncomingCollision) Choice("Overwrite", Overwrite);
        if (item.CanRenameExisting && !item.IncomingCollision) Choice("Rename existing", RenameExisting);
        Choice("Rename new", RenameNew);
        Choice(batch.IsPending ? "Skip" : "Cancel", batch.IsPending ? Skip : Cancel);
        Initialized += (_, _) => _buttons[^1].SetFocus();
        TabRing.Attach(this);
    }
    internal static void Ask(IApplication app, View from, ConflictBatch batch, FileConflict item, string? dateFormat, Action<int?> done)
    {
        var dialog = new SingleQuestion(app, batch, item, dateFormat);
        DialogScope.Show(app, from, dialog, closed => done(closed.Result));
    }

    public override void RequestStop()
    {
        if (!DialogScope.Stop(this)) base.RequestStop();
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc) { RequestStop(); return true; }
        if (key == Key.CursorDown || key == Key.CursorUp)
        {
            int i = _buttons.FindIndex(b => b.HasFocus);
            _buttons[Math.Clamp(i + (key == Key.CursorDown ? 1 : -1), 0, _buttons.Count - 1)].SetFocus();
            return true;
        }
        return base.OnKeyDown(key);
    }
}
