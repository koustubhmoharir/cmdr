using System.Text.Json;
using System.Text.Json.Serialization;

namespace Csvedit.Core.Document;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    PropertyNameCaseInsensitive = false)]
[JsonSerializable(typeof(LayoutStoreData))]
internal sealed partial class LayoutStoreJsonContext : JsonSerializerContext
{
}
