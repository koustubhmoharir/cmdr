using Cleanup.Core.Config;
using Shared.Core;
using Shared.Tui;

namespace Cleanup.Tui;

/// <summary>
/// Opens cleanup configuration files as tabs of an editor host (termex). A file is a configuration when it is JSON and its <c>$schema</c> names the
/// cleanup schema. The tab is the cleanup tab of <see cref="CleanupSession"/>.
/// </summary>
public sealed class CleanupEditorFactory : IEditorFactory
{
    private readonly Func<string?, CleanupEnvironment> _environmentFor;
    private readonly Func<DateTime> _utcNow;

    /// <summary>Creates the factory for this system: the environment of each check is this system's, and the clock is the system's.</summary>
    public CleanupEditorFactory()
        : this(configPath => CleanupEnvironment.ForThisSystem(configPath), () => DateTime.UtcNow)
    {
    }

    /// <param name="environmentFor">
    /// Makes the environment of a check, given the configuration file's path or null when there is no file. A check makes a new one, as the process
    /// list of a platform is read once. Tests pass a temporary world.
    /// </param>
    /// <param name="utcNow">The clock of the tabs, in UTC. It is the clock of the environments too.</param>
    internal CleanupEditorFactory(Func<string?, CleanupEnvironment> environmentFor, Func<DateTime> utcNow)
    {
        _environmentFor = environmentFor ?? throw new ArgumentNullException(nameof(environmentFor));
        _utcNow = utcNow ?? throw new ArgumentNullException(nameof(utcNow));
    }

    public string Id => "cleanup";
    public string Name => "Clean up disk";

    public bool Matches(string path) => JsonSchemaReference.IsConfigFile(path, CleanupConfig.SchemaUri);

    /// <summary>
    /// Opens the configuration as a tab. A file that does not load throws <see cref="IOException"/> with its message. A missing file is an error
    /// with <see cref="FileCreation.None"/>; with another creation the tab uses the defaults and writes nothing, and the tab's F4 offers to make the
    /// file. The check does not start here: it starts when the tab is first shown.
    /// </summary>
    public IEditorSession? Open(IEditorHost host, string path, FileCreation creation)
    {
        ArgumentNullException.ThrowIfNull(host);
        string full = Path.GetFullPath(path);
        bool exists = File.Exists(full);
        if (!exists && creation == FileCreation.None)
        {
            throw new IOException($"{full} does not exist.");
        }

        CleanupSettings settings = CleanupSettings.Default;
        if (exists)
        {
            try
            {
                settings = CleanupConfigLoader.Read(full);
            }
            catch (CleanupConfigException ex)
            {
                throw new IOException(ex.Message, ex);
            }
        }

        return new CleanupSession(host, full, settings, exists, _environmentFor, _utcNow);
    }
}
