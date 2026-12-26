using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FormattedEditing;

/// <summary>One trace per test case. The file always includes the first failing step.</summary>
internal sealed class ScenarioTrace(string id)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private readonly string? directory = Environment.GetEnvironmentVariable("FORMATTED_EDITING_DIAGNOSTICS");
    private readonly JsonArray steps = [];

    public void Check(string step, object expected, object actual)
    {
        var want = JsonSerializer.SerializeToNode(expected, Json);
        var got = JsonSerializer.SerializeToNode(actual, Json);
        bool matches = JsonNode.DeepEquals(want, got);
        string? path = null;
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            string name = string.Concat(id.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_'));
            path = Path.GetFullPath(Path.Combine(directory, name + ".json"));
            steps.Add(new JsonObject { ["step"] = step, ["matches"] = matches, ["expected"] = want, ["actual"] = got });
            File.WriteAllText(path, JsonSerializer.Serialize(new { id, steps }, Json));
        }
        if (!matches)
            throw new Xunit.Sdk.XunitException($"{id} — {step}\nExpected\n{want}\nActual\n{got}" +
                (path == null ? "" : $"\nDiagnostic file: {path}"));
    }
}
