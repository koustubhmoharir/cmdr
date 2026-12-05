using Shared.Core;

namespace Dbx.Core.Config;

/// <summary>
/// A loaded dbx configuration file: its connections in file order, the AWS region for secrets given by name, and the warnings the
/// file gives (such as a plain-text password). A value of this class is valid: a file with errors is never loaded into one.
/// </summary>
public sealed class DbxConfig
{
    /// <summary>
    /// The <c>$schema</c> URL that editors use for this file. It is the $id of the schema file in the repository, and the value dbx
    /// writes into a new file.
    /// </summary>
    public const string SchemaUri = "https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/dbx-config.schema.json";

    /// <summary>
    /// Creates the configuration. Only the loader creates one, after the file has no errors.
    /// </summary>
    /// <param name="path">The full path of the file. A missing file gives an empty configuration with this path.</param>
    /// <param name="awsRegion">The region from <c>secrets.aws.region</c>, or null when it is absent or blank.</param>
    /// <param name="connections">The connections in file order.</param>
    /// <param name="warnings">The warnings the file gives, in file order.</param>
    internal DbxConfig(
        string path,
        string? awsRegion,
        IReadOnlyList<ConnectionSpec> connections,
        IReadOnlyList<ConfigCheckProblem> warnings)
    {
        Path = path;
        AwsRegion = awsRegion;
        Connections = connections;
        Warnings = warnings;
    }

    /// <summary>The full path of the file the configuration was read from (or would be written to).</summary>
    public string Path { get; }

    /// <summary>The region of secrets given by name, from <c>secrets.aws.region</c>; null when absent or blank.</summary>
    public string? AwsRegion { get; }

    /// <summary>The connections in file order. Names are unique.</summary>
    public IReadOnlyList<ConnectionSpec> Connections { get; }

    /// <summary>The warnings the file gives. A warning never stops the file from loading.</summary>
    public IReadOnlyList<ConfigCheckProblem> Warnings { get; }

    /// <summary>
    /// The connection with the given name, compared ordinally (case-sensitive, as the file's names are); null when there is none.
    /// </summary>
    /// <param name="name">The connection's name.</param>
    public ConnectionSpec? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        foreach (ConnectionSpec connection in Connections)
        {
            if (string.Equals(connection.Name, name, StringComparison.Ordinal))
            {
                return connection;
            }
        }

        return null;
    }
}
