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

    private sealed record References(string Root, string Source, Position At, bool Include, long Epoch, IReadOnlyList<CodeLocation> Items);
    private References? _references;

    internal void Reopen(CodeDocument doc)
    {
        if (_references is not { } last) { doc.Message("No previous references."); return; }
        if (last.Epoch == Epoch) ShowReferences(last);
        else
        {
            workspace.GoToCode(last.Source, last.At.Line + 1, last.At.Character, () =>
            {
                if (workspace.Active is TextEditorSession { Code: { } source })
                    source.Run(Feature.References, last.Include);
            });
        }
    }

    internal void Show(CodeDocument doc, Feature feature, IReadOnlyList<CodeLocation> items, bool include, Position at)
    {
        string root = doc.Server?.Profile.Root ?? Path.GetDirectoryName(doc.Editor.Path)!;
        if (feature == Feature.References)
        {
            _references = new(root, doc.Editor.Path, at, include, Epoch, items);
            ShowReferences(_references);
            return;
        }
        int index = 0;
        if (feature != Feature.Definition || items.Count > 1)
        {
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
            if (missing.Count != 0) _ = LoadPreviews(dialog.RefreshPreviews, labels, missing, loading.Token);
            try { workspace.App.Run(dialog); }
            finally { loading.Cancel(); }
            if (dialog.Result is not int selected || before != Epoch || !doc.Active) return;
            index = selected;
        }
        var target = items[index];
        workspace.GoToCode(target.Path, target.Start.Line + 1, target.Start.Character);
    }

    private void ShowReferences(References results)
    {
        var missing = new List<(CodeLocation Item, int Index)>();
        string[] previews = results.Items.Select((item, index) =>
        {
            if (Preview(item) is { } preview) return preview;
            missing.Add((item, index));
            return "";
        }).ToArray();
        var view = new ReferenceView(results.Root, results.Items, previews);
        var loading = new CancellationTokenSource();
        workspace.ShowReferences(view, results.Source, results.At.Line + 1, loading);
        if (missing.Count != 0) _ = LoadPreviews(view.RefreshPreviews, previews, missing, loading.Token);
    }

    // Bound memory for generated files, keeping the match in the preview even on very long lines.
    private const int PreviewLength = 1024;
    private static int PreviewOffset(int length, CodeLocation item) =>
        length <= PreviewLength ? 0 : Math.Max(0, Math.Min(length, item.Start.Character) - 40);
    private static string PreviewText(string text, int offset) =>
        (offset > 0 ? "…" : "") + text.Trim().Replace("\t", "    ");

    // Read each closed file once, in result order, without blocking the UI.
    private async Task LoadPreviews(Action refresh, string[] labels,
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
                        int offset = PreviewOffset(line.Length, item);
                        batch.Add((index, PreviewText(line.Substring(offset, Math.Min(PreviewLength, line.Length - offset)), offset)));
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
                    refresh();
                });
            }
        }).ConfigureAwait(false);
    }
}
