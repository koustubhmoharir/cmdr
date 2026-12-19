using System.Text.Json;

namespace Termex.Lsp;

public sealed record OutlineSymbol(string Name, int Kind, Position? Begin, Position? End, OutlineSymbol? Parent,
    string? Container)
{
    public int Depth { get; } = Parent is null ? 0 : Parent.Depth + 1;
}

public sealed record CodeLocation(string Path, Position Start, string? Symbol = null)
{
    public OutlineSymbol? Outline { get; init; }

    private static Position? Point(JsonElement point) =>
        point.Field("line") is { ValueKind: JsonValueKind.Number } line && line.TryGetInt32(out int row) && row >= 0 && row < int.MaxValue
        && point.Field("character") is { ValueKind: JsonValueKind.Number } column && column.TryGetInt32(out int col) && col >= 0
            ? new(row, col) : null;

    public static IReadOnlyList<CodeLocation> Parse(JsonElement response, string? outlinePath = null)
    {
        var locations = new List<CodeLocation>();
        Visit(response, "", null);
        if (outlinePath is null)
            return locations.Distinct().OrderBy(l => l.Path, StringComparer.Ordinal).ThenBy(l => l.Start.Line).ThenBy(l => l.Start.Character).ToArray();

        var ordered = locations.OrderBy(l => l.Start.Line).ThenBy(l => l.Start.Character).ToArray();
        // Flat SymbolInformation has no child links. Nest only when the server
        // names an unambiguous preceding container, otherwise keep its qualifier.
        if (ordered.Any(l => l.Outline?.Container != null))
        {
            var seen = new Dictionary<string, OutlineSymbol?>(StringComparer.Ordinal);
            for (int i = 0; i < ordered.Length; i++)
            {
                var symbol = ordered[i].Outline!;
                if (symbol is { Parent: null, Container: { } name } && seen.TryGetValue(name, out var parent) && parent != null)
                {
                    symbol = new(symbol.Name, symbol.Kind, symbol.Begin, symbol.End, parent, name);
                    ordered[i] = ordered[i] with { Outline = symbol };
                }
                if (!seen.TryAdd(symbol.Name, symbol)) seen[symbol.Name] = null;
            }
        }
        return ordered;

        void Visit(JsonElement value, string parent, OutlineSymbol? enclosing)
        {
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in value.EnumerateArray()) Visit(child, parent, enclosing);
                return;
            }
            if (value.ValueKind != JsonValueKind.Object) return;
            var target = value.TryGetProperty("location", out var location) ? location : value;
            string? path = outlinePath;
            if (target.TryGetProperty("targetUri", out var uri) || target.TryGetProperty("uri", out uri))
            {
                if (!Uri.TryCreate(uri.GetString(), UriKind.Absolute, out var file) || !file.IsFile || file.IsUnc) return;
                path = file.LocalPath;
            }
            if (path is null) return;
            string? symbol = null;
            OutlineSymbol? outline = null;
            if (outlinePath is not null)
            {
                string? container = value.Field("containerName").ValueKind == JsonValueKind.String ? value.Field("containerName").GetString() : null;
                if (!string.IsNullOrEmpty(container)) parent = container;
                if (value.Field("name").ValueKind != JsonValueKind.String) return;
                string name = value.Field("name").GetString()!;
                symbol = (parent.Length == 0 ? "" : parent + " › ") + name;
                int kind = value.Field("kind") is { ValueKind: JsonValueKind.Number } raw && raw.TryGetInt32(out int k) ? k : 0;
                var extent = target.Field("range");
                outline = new(name, kind, Point(extent.Field("start")), Point(extent.Field("end")), enclosing, container);
                Visit(value.Field("children"), symbol, outline);
            }
            if (!target.TryGetProperty("targetSelectionRange", out var range) && !target.TryGetProperty("selectionRange", out range))
                range = target.Field("range");
            if (Point(range.Field("start")) is { } start)
                locations.Add(new(path, start, symbol) { Outline = outline });
        }
    }
}
