namespace Cleanup.Core.Config;

/// <summary>The facts of the cleanup configuration that other projects need: its schema, and the file's name.</summary>
public static class CleanupConfig
{
    /// <summary>
    /// The URL of the cleanup configuration schema (<c>schemas/cleanup-config.schema.json</c>, embedded by cfgedit under this URL). The
    /// <c>$id</c> of that schema is this value.
    /// </summary>
    public const string SchemaUri = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cleanup-config.schema.json";

    /// <summary>The name of the configuration file that termex opens from its settings folder.</summary>
    public const string FileName = "cleanup.json";
}
