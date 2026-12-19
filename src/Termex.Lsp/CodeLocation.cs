using System.Text.Json;

namespace Termex.Lsp;

public sealed record CodeLocation(string Path, Position Start, string? Symbol = null)
{
    public static IReadOnlyList<CodeLocation> Parse(JsonElement response, string? outlinePath = null)
    {
        var locations = new List<CodeLocation>();
        Visit(response, "");
        return outlinePath is null
            ? locations.Distinct().OrderBy(l => l.Path, StringComparer.Ordinal).ThenBy(l => l.Start.Line).ThenBy(l => l.Start.Character).ToArray()
            : locations.OrderBy(l => l.Start.Line).ThenBy(l => l.Start.Character).ToArray();

        void Visit(JsonElement value, string parent)
        {
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in value.EnumerateArray()) Visit(child, parent);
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
            if (outlinePath is not null)
            {
                if (value.Field("containerName").ValueKind == JsonValueKind.String) parent = value.Field("containerName").GetString()!;
                symbol = (parent.Length == 0 ? "" : parent + " › ") + value.Field("name").GetString();
                Visit(value.Field("children"), symbol);
            }
            if (!target.TryGetProperty("targetSelectionRange", out var range) && !target.TryGetProperty("selectionRange", out range))
                range = target.Field("range");
            var start = range.Field("start");
            if (start.Field("line") is { ValueKind: JsonValueKind.Number } line && line.TryGetInt32(out int row) && row >= 0 && row < int.MaxValue
                && start.Field("character") is { ValueKind: JsonValueKind.Number } column && column.TryGetInt32(out int col) && col >= 0)
                locations.Add(new(path, new(row, col), symbol));
        }
    }
}
