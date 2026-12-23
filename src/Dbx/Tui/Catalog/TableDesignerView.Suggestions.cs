using Dbx.Core.Catalog;

namespace Dbx.Tui;

internal sealed partial class TableDesignerView
{
    private readonly CancellationTokenSource _suggestionsCancel = new();
    private readonly Dictionary<string, IReadOnlyList<CatalogDetails>> _suggestions = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _suggestionsPending = new(StringComparer.OrdinalIgnoreCase);

    private void StopSuggestions()
    {
        _suggestionsCancel.Cancel();
        _suggestionsCancel.Dispose();
    }

    private IReadOnlyList<string> TypeChoices(string name)
    {
        name = name.Trim();
        if (name.Length > 0 && !_suggestions.ContainsKey(name) && _suggestionsPending.Add(name))
        {
            if (_context.Catalog.CapabilitiesOf(_context.Connection.Spec).HasFlag(CatalogCapabilities.ColumnSearch))
                LoadSuggestions(name);
            else
                _suggestionsPending.Remove(name);
        }

        var details = (_context.LoadedTables?.Invoke() ?? []).Concat(_suggestions.GetValueOrDefault(name) ?? [])
            .GroupBy(d => d.Ref).Select(g => g.First()).ToArray();
        var matches = details.SelectMany(d => (d.Columns ?? []).Where(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .Select(c => (Detail: d, Column: c))).ToArray();
        var ranked = matches.OrderByDescending(m => string.Equals(m.Detail.Ref.Schema, Draft.Schema, StringComparison.OrdinalIgnoreCase))
            .Select(m => m.Column.DataType);
        string suffix = name.Contains('_') ? name[(name.LastIndexOf('_') + 1)..] : name;
        var sameSuffix = Draft.Columns.Where(c => suffix.Length > 0 && c.Name.EndsWith("_" + suffix, StringComparison.OrdinalIgnoreCase)).Select(c => c.Type);
        var result = ranked.Concat(sameSuffix).Concat(Draft.Columns.Select(c => c.Type)).Concat(CreateTable.Types(_context.Connection.Spec.ProviderInfo))
            .Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (matches.Length > 0)
            Notice($"{matches.Length} matching columns; example: {matches[0].Detail.Ref.Schema}.{matches[0].Detail.Ref.Name}");
        return result;
    }

    private void LoadSuggestions(string name)
    {
        var token = _suggestionsCancel.Token;
        _ = Task.Run(async () =>
        {
            var search = await _context.Catalog.SearchColumnsAsync(_context.Connection.Spec, name, token);
            var refs = search.Matches.Where(m => m.Columns.Any(c => c.Equals(name, StringComparison.OrdinalIgnoreCase)))
                .Select(m => m.Ref).Distinct().Take(20).ToArray();
            return refs.Length == 0 ? Array.Empty<CatalogDetails>() : (await _context.Catalog.LoadDetailsAsync(_context.Connection.Spec, refs, token)).Values.ToArray();
        }, token).ContinueWith(done =>
        {
            if (done.IsFaulted)
                _ = done.Exception;
            if (_shutdown || token.IsCancellationRequested)
                return;
            _context.App.Invoke(() =>
            {
                if (_shutdown || token.IsCancellationRequested)
                    return;
                _suggestionsPending.Remove(name);
                _suggestions[name] = done.Status == TaskStatus.RanToCompletion ? done.Result : [];
                if (!_choiceExplicit && _choicesPopup is not null && _cellField is not null && _cellColumn == 1 && _cellRow < Draft.Columns.Count &&
                    Draft.Columns[_cellRow].Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
                    ShowChoices();
            });
        }, TaskScheduler.Default);
    }
}
