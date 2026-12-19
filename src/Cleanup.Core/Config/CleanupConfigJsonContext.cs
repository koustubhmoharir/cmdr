using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cleanup.Core.Config;

/// <summary>
/// Source-generated JSON for the cleanup configuration. Member names are camelCase, comments and trailing commas are allowed, and an unknown
/// member is an error, so that a misspelled setting is reported rather than ignored. The same reading rules as the logvu configuration.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    PropertyNameCaseInsensitive = false,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(CleanupConfigDocument))]
internal sealed partial class CleanupConfigJsonContext : JsonSerializerContext
{
}
