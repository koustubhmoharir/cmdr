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

    private sealed record References(ServerProfile? Origin, string? Symbol, string Root, string Source, Position At, bool Include, long Epoch, IReadOnlyList<CodeLocation> Items);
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
            _references = new(doc.Server?.Profile, Identifier(doc, at), root, doc.Editor.Path, at, include, Epoch, items);
            ShowReferences(_references);
            return;
        }
        if (feature == Feature.Outline)
        {
            long epoch = Epoch;
            var dialog = new CodeOutlineDialog(workspace.App, items, at);
            DialogScope.Show(workspace.App, doc.Editor.View, dialog, closed =>
            {
                if (closed.Result is int selected && epoch == Epoch && doc.Active)
                    Navigate(items[selected], doc.Server?.Profile);
            });
            return;
        }
        int index = 0;
        if (items.Count > 1)
        {
            var missing = new List<(CodeLocation Item, int Index)>();
            string[] labels = items.Select((item, i) =>
            {
                var start = item.Start;
                var file = Path.GetRelativePath(root, item.Path);
                string? preview = Preview(item)?.Text;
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
        Navigate(target, doc.Server?.Profile);
    }

    private static string? Identifier(CodeDocument doc, Position at)
    {
        var buffer = doc.Editor.Editor.Area.Document!;
        if (at.Line >= buffer.LineCount) return null;
        var line = buffer.GetLineByNumber(at.Line + 1);
        int start = line.Offset + Math.Min(line.Length, at.Character);
        int end = start;
        static bool Part(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';
        while (start > line.Offset && Part(buffer.GetCharAt(start - 1))) start--;
        while (end < line.EndOffset && Part(buffer.GetCharAt(end))) end++;
        return end > start ? buffer.GetText(start, end - start) : null;
    }

    private void Navigate(CodeLocation target, ServerProfile? origin)
    {
        workspace.GoToCode(target.Path, target.Start.Line + 1, target.Start.Character, () =>
        {
            if (origin?.Solution != null && workspace.Active is TextEditorSession { Code: { } code }
                && Running.FirstOrDefault(p => Same(p.Server.Profile, origin)) is { } project)
                Follow(code, project.Server);
        });
    }

    private void ShowReferences(References results)
    {
        var missing = new List<(CodeLocation Item, int Index)>();
        int[] offsets = new int[results.Items.Count];
        string[] previews = results.Items.Select((item, index) =>
        {
            if (Preview(item) is { } preview)
            {
                offsets[index] = preview.Match;
                return preview.Text;
            }
            missing.Add((item, index));
            return "";
        }).ToArray();
        var view = new ReferenceView(results.Root, results.Items, previews, offsets) { Symbol = results.Symbol };
        var loading = new CancellationTokenSource();
        workspace.ShowReferences(view, results.Source, results.At.Line + 1, loading, target => Navigate(target, results.Origin));
        if (missing.Count != 0) _ = LoadPreviews(view.RefreshPreviews, previews, missing, loading.Token, offsets);
    }

    // Bound memory for generated files, keeping the match in the preview even on very long lines.
    private const int PreviewLength = 1024;
    private static int PreviewOffset(int length, CodeLocation item) =>
        Math.Max(0, Math.Min(length, item.Start.Character) - 40);
    private static (string Text, int Match) PreviewText(string text, int offset, CodeLocation location)
    {
        // The LSP column counts UTF-16 units. Account for trimming and tab expansion
        // so repeated occurrences on one line highlight the requested occurrence.
        int column = Math.Clamp(location.Start.Character - offset, 0, text.Length);
        string prefix = offset > 0 ? "…" : "";
        string before = text[..column].TrimStart().Replace("\t", "    ");
        return (prefix + text.Trim().Replace("\t", "    "), prefix.Length + before.Length);
    }

    // Read each closed file once, in result order, without blocking the UI.
    private async Task LoadPreviews(Action refresh, string[] labels,
        List<(CodeLocation Item, int Index)> missing, CancellationToken token, int[]? offsets = null)
    {
        await Task.Run(() =>
        {
            var batch = new List<(int Index, string Text, int Match)>();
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
                        string snippet = line.Substring(offset, Math.Min(PreviewLength, line.Length - offset));
                        var preview = PreviewText(snippet, offset, item);
                        batch.Add((index, preview.Text, preview.Match));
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
                    foreach (var (index, text, match) in ready)
                    {
                        labels[index] += text;
                        if (offsets != null) offsets[index] = match;
                    }
                    refresh();
                });
            }
        }).ConfigureAwait(false);
    }
}
