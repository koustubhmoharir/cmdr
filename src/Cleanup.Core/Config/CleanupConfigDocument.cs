using System.Text.Json.Serialization;

namespace Cleanup.Core.Config;

/// <summary>The JSON shape of a cleanup configuration file. Every member is nullable: validation happens after deserialization.</summary>
internal sealed class CleanupConfigDocument
{
    /// <summary>The <c>$schema</c> member, for editors. The loader reads it and otherwise ignores it.</summary>
    [JsonPropertyName("$schema")]
    public string? Schema { get; set; }

    /// <summary>The configuration format. Null means 1; a newer one is refused before this document is read.</summary>
    public int? Version { get; set; }

    public List<string?>? Allowed { get; set; }

    public List<string?>? Excluded { get; set; }

    public Dictionary<string, CategoryDocument?>? Categories { get; set; }
}

/// <summary>The JSON shape of one category's settings. Which members a category takes is checked by the loader.</summary>
internal sealed class CategoryDocument
{
    public bool? Enabled { get; set; }

    public bool? Selected { get; set; }

    public List<string?>? Folders { get; set; }

    public string? Idle { get; set; }

    public string? LargeIdle { get; set; }

    public string? LargeSize { get; set; }
}
