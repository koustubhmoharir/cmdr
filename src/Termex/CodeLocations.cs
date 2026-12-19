using Shared.Core;
using Shared.Tui;
using Termex.Lsp;

namespace Termex;

internal sealed partial class LanguageController
{
    private sealed class Picker(Workspace host, string title, string[] labels)
        : FilterListDialog(host.App, title, 112, labels.Length, 0, (filter, width) =>
            labels.Select((text, i) => new FilterRow(i, text))
                .Where(row => row.Label.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .Select(row => row with { Label = TextWidth.Truncate(row.Label, width) }).ToList())
    {
        public void RefreshPreviews() => RefreshLabels();
    }

    private sealed record References(string Source, Position At, bool Include, long Epoch, IReadOnlyList<CodeLocation> Items);
    private References? _references;

    internal void Reopen(CodeDocument doc)
    {
        if (_references is not { } last) { doc.Message("No previous references."); return; }
        if (last.Epoch == Epoch) Show(doc, Feature.References, last.Items, last.Include, true);
        else
        {
            workspace.GoToCode(last.Source, last.At.Line + 1, last.At.Character, () =>
            {
                if (workspace.Active is TextEditorSession { Code: { } source })
                    source.Run(Feature.References, last.Include);
            });
        }
    }

    internal void Show(CodeDocument doc, Feature feature, IReadOnlyList<CodeLocation> items, bool include, bool reopen = false)
    {
        var area = doc.Editor.Editor.Area;
        if (feature == Feature.References && !reopen)
        {
            var pos = area.Document!.GetLocation(area.CaretOffset);
            _references = new(doc.Editor.Path, new(pos.Line - 1, pos.Column - 1), include, Epoch, items);
        }
        int index = 0;
        if (feature != Feature.Definition || items.Count > 1)
        {
            string root = doc.Server?.Profile.Root ?? Path.GetDirectoryName(doc.Editor.Path)!;
            var missing = new List<(CodeLocation Item, int Index)>();
            string[] labels = items.Select((item, i) =>
            {
                var start = item.Start;
                if (item.Symbol != null) return $"{start.Line + 1,5}  {item.Symbol}";
                var file = Path.GetRelativePath(root, item.Path);
                string? preview = Preview(item);
                if (preview is null) missing.Add((item, i));
                return $"{file}:{start.Line + 1}:{start.Character + 1}  {preview}";
            }).ToArray();
            using var dialog = new Picker(workspace, $"{feature} ({items.Count})", labels);
            long before = Epoch;
            using var loading = new CancellationTokenSource();
            if (missing.Count != 0) _ = LoadPreviews(dialog, labels, missing, loading.Token);
            try { workspace.App.Run(dialog); }
            finally { loading.Cancel(); }
            if (dialog.Result is not int selected || before != Epoch || !doc.Active) return;
            index = selected;
        }
        var target = items[index];
        workspace.GoToCode(target.Path, target.Start.Line + 1, target.Start.Character);
    }

    // Read each closed file once, in result order, without blocking the modal picker.
    private async Task LoadPreviews(Picker picker, string[] labels,
        List<(CodeLocation Item, int Index)> missing, CancellationToken token)
    {
        await Task.Run(() =>
        {
            var batch = new List<(int Index, string Text)>();
            foreach (var group in missing.GroupBy(p => p.Item.Path, PathComparison.Comparer))
            {
                if (token.IsCancellationRequested) return;
                try
                {
                    var file = new FileInfo(group.Key);
                    if (!file.Exists || file.Length > TextEditorFactory.MaxBytes) continue;
                    using var reader = file.OpenText();
                    int row = -1;
                    string? line = null;
                    foreach (var (item, index) in group)
                    {
                        while (row < item.Start.Line)
                        {
                            if (token.IsCancellationRequested) return;
                            line = reader.ReadLine();
                            row++;
                            if (line == null) break;
                        }
                        if (line is null) break;
                        batch.Add((index, line[..Math.Min(200, line.Length)].Trim()));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                { /* A location remains usable without a preview. */ }
                if (batch.Count >= 64) Publish();
            }
            if (batch.Count > 0) Publish();

            void Publish()
            {
                var ready = batch;
                batch = [];
                Post(() =>
                {
                    if (token.IsCancellationRequested) return;
                    foreach (var (index, text) in ready) labels[index] += text;
                    picker.RefreshPreviews();
                });
            }
        }).ConfigureAwait(false);
    }
}
