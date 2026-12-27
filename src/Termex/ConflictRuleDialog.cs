using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

internal sealed class ConflictRuleDialog : Dialog<int?>, IScopedDialog
{
    internal const int Merge = 0, RenameExisting = 1, RenameNew = 2, Skip = 3, Review = 4, Cancel = 5;
    private readonly List<(Button Button, int Choice)> _rows = [];
    private int? _selected;

    internal View FirstRow => _rows[0].Button;

    private ConflictRuleDialog(IApplication app, ConflictBatch batch)
    {
        Title = batch.IsRename ? "Rename conflicts" : batch.Kind switch
        {
            FileJobKind.Move => "Move conflicts",
            FileJobKind.Extract => "Extract conflicts",
            _ => "Copy conflicts",
        };
        Width = Dim.Func(_ => Math.Max(1, Math.Min(64, SuperView?.Viewport.Width ?? app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(batch.IsPending ? 13 : 12, SuperView?.Viewport.Height ?? app.Screen.Height)));
        int files = batch.Items.Count(i => !i.SourceIsFolder);
        int folders = batch.Items.Count - files;
        string counts = $"{batch.SourceCount} selected; {batch.Items.Count} conflicts ({files} files, {folders} folders)";
        int row = 0;
        Add(new Label { X = 0, Y = row++, Width = Dim.Fill(), Height = 1, Text = counts });
        if (batch.IsPending)
            Add(new Label { X = 0, Y = row++, Width = Dim.Fill(), Height = 1, Text = $"{batch.Completed} completed; {batch.ErrorCount} errors" });
        Add(new Label { X = 0, Y = row++, Width = Dim.Fill(), Height = 1, Text = batch.Destination });

        void Choice(string text, int choice)
        {
            var button = new RadioRow(() => Select(choice), Accept)
            {
                X = 0, Y = row++, Width = Dim.Fill(), Text = "( ) " + text
            };
            button.Accepting += (_, e) =>
            {
                e.Handled = true;
                button.SetFocus();
                Select(choice);
            };
            _rows.Add((button, choice));
            Add(button);
        }

        if (batch.Items.All(i => !i.IncomingCollision && ((i.SourceIsFolder && i.TargetIsFolder) || i.CanOverwrite)))
            Choice("Merge directories and overwrite files", Merge);
        if (batch.Items.All(i => i.CanRenameExisting && !i.IncomingCollision))
            Choice("Rename existing with suffix", RenameExisting);
        Choice("Rename new with suffix", RenameNew);
        Choice("Skip", Skip);
        Choice("Review individually", Review);

        var apply = new Button { Text = "_Continue" };
        apply.Accepting += (_, e) => { e.Handled = true; Accept(); };
        AddButton(apply);
        var cancel = new Button { Text = batch.IsPending ? "Decide later" : "Cancel" };
        cancel.Accepting += (_, e) => { e.Handled = true; Result = Cancel; RequestStop(); };
        AddButton(cancel);
        Initialized += (_, _) => _rows[0].Button.SetFocus();
        TabRing.Attach(this);
    }

    private void Select(int choice)
    {
        _selected = choice;
        foreach (var (button, value) in _rows)
            button.Text = (value == choice ? "(*) " : "( ) ") + button.Text[4..];
    }

    private void Accept()
    {
        if (_selected is null) return;
        Result = _selected;
        RequestStop();
    }

    internal static void Ask(IApplication app, View from, ConflictBatch batch, Action<int?> done)
    {
        var dialog = new ConflictRuleDialog(app, batch);
        DialogScope.Show(app, from, dialog, d => done(d.Result));
    }

    public override void RequestStop()
    {
        if (!DialogScope.Stop(this)) base.RequestStop();
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc) { RequestStop(); return true; }
        int index = _rows.FindIndex(r => r.Button.HasFocus);
        if (index >= 0 && (key == Key.CursorDown || key == Key.CursorUp))
        {
            _rows[Math.Clamp(index + (key == Key.CursorDown ? 1 : -1), 0, _rows.Count - 1)].Button.SetFocus();
            return true;
        }
        return base.OnKeyDown(key);
    }

    private sealed class RadioRow(Action select, Action accept) : Button
    {
        protected override bool OnKeyDown(Key key)
        {
            if (key == Key.Space) { select(); return true; }
            if (key == Key.Enter) { accept(); return true; }
            return base.OnKeyDown(key);
        }
    }
}
