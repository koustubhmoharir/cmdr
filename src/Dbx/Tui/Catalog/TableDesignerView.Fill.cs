using Dbx.Core.Catalog;
using Shared.Tui;

namespace Dbx.Tui;

internal sealed partial class TableDesignerView
{
    internal sealed record TypeFill(int Row, string Type, string Evidence);

    internal static IReadOnlyList<TypeFill> ProposeTypes(TableDraft draft, IEnumerable<CatalogDetails> loaded)
    {
        var tables = loaded.ToArray();
        var result = new List<TypeFill>();
        for (int row = 0; row < draft.Columns.Count; row++)
        {
            var column = draft.Columns[row];
            if (!string.IsNullOrWhiteSpace(column.Type) || string.IsNullOrWhiteSpace(column.Name))
                continue;
            var matches = tables.SelectMany(t => (t.Columns ?? []).Where(c =>
                string.Equals(c.Name.Trim(), column.Name.Trim(), StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(c.DataType))
                .Select(c => (Table: t, Type: c.DataType.Trim()))).ToArray();
            var sameSchema = matches.Where(m => string.Equals(m.Table.Ref.Schema, draft.Schema, StringComparison.OrdinalIgnoreCase)).ToArray();
            var preferred = sameSchema.Length > 0 ? sameSchema : matches;
            if (preferred.Length > 0)
            {
                var types = preferred.Select(m => m.Type).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (types.Length == 1)
                    result.Add(new(row, types[0], sameSchema.Length > 0 ? "Matching column in this schema" : "Matching column in another schema"));
                continue;
            }
            string name = column.Name.Trim();
            int underscore = name.LastIndexOf('_');
            if (underscore < 0 || underscore == name.Length - 1)
                continue;
            string suffix = name[underscore..];
            var peers = draft.Columns.Where((c, i) => i != row && c.Name.Trim().EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(c.Type)).ToArray();
            var peerTypes = peers.Select(c => c.Type.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (peers.Length >= 2 && peerTypes.Length == 1)
                result.Add(new(row, peerTypes[0], $"{peers.Length} draft columns ending in {suffix}"));
        }
        return result;
    }

    private void FillTypes()
    {
        if (Busy || !CommitCell())
            return;
        var proposals = ProposeTypes(Draft, (_context.LoadedTables?.Invoke() ?? []).Concat(_suggestions.Values.SelectMany(v => v)));
        if (proposals.Count == 0)
        {
            Notice("No unambiguous types to fill.");
            return;
        }
        var fields = proposals.Select(p => new DialogField(Draft.Columns[p.Row].Name, $"{p.Type}: {p.Evidence}")).ToArray();
        if (Confirm.Choose(_context.App, "Fill types", fields, "_Cancel", "_Apply") != 1)
            return;
        var columns = Draft.Columns.ToArray();
        foreach (var proposal in proposals)
            columns[proposal.Row] = columns[proposal.Row] with
            {
                Type = proposal.Type
            };
        Apply(Draft with
        {
            Columns = columns
        });
    }
}
