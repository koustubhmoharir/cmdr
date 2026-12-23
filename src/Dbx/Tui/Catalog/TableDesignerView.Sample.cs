using Dbx.Core.Catalog;
using Shared.Tui;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

internal sealed partial class TableDesignerView
{
    private void PasteSample()
    {
        if (Busy || !CommitCell())
            return;
        string? text = null;
        if (_context.App.Clipboard is { } clipboard && clipboard.TryGetClipboardData(out string copied))
            text = copied;
        if (string.IsNullOrEmpty(text))
        {
            using var dialog = new SampleInputDialog();
            _context.App.Run(dialog);
            text = dialog.Result;
        }
        if (string.IsNullOrEmpty(text))
            return;
        int? choice = Confirm.Choose(_context.App, "Sample headings", "Does the first row contain column names?", "_Cancel", "_Headings", "_No headings");
        if (choice is not (1 or 2))
            return;
        try
        {
            var columns = DraftSample.Infer(text, choice == 1, _context.Connection.Spec.ProviderInfo);
            var fields = new List<DialogField> { new("Action", Draft.Columns.Count == 0 ? "Use these column definitions" : "Replace existing column definitions") };
            fields.AddRange(columns.Select(c => new DialogField(c.Column.Name, $"{c.Column.Type}: {c.Evidence}")));
            if (Confirm.Choose(_context.App, "Sample preview", fields, "_Cancel", "_Apply") != 1)
                return;
            Apply(Draft with
            {
                Columns = columns.Select(c => c.Column).ToArray()
            });
            FocusCell(0, 0);
        }
        catch (FormatException ex) { Notice(ex.Message); }
    }

    private sealed class SampleInputDialog : Dialog<string?>
    {
        private readonly TextArea _text = new() { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(3) };
        public SampleInputDialog()
        {
            Title = "Paste sample • Tab to review";
            Width = Dim.Percent(90);
            Height = Dim.Percent(80);
            Add(_text);
            var ok = new Button { Text = "_OK" };
            ok.Accepting += (_, e) => { e.Handled = true; Result = _text.Text; RequestStop(); };
            var cancel = new Button { Text = "_Cancel" };
            cancel.Accepting += (_, e) => { e.Handled = true; RequestStop(); };
            AddButton(ok);
            AddButton(cancel);
            DefaultButtonIndex = 0;
            TabRing.Attach(this);
        }
    }
}
