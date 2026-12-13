using Shared.Core;

namespace Logvu.Core.Config;

/// <summary>The question asked before a configuration's <c>envScript</c> runs.</summary>
/// <param name="FileName">The name of the configuration file.</param>
/// <param name="Command">The script's program and arguments (see <see cref="LogvuConfigFile.EnvScriptCommand"/>).</param>
/// <param name="Folder">The folder a trust would cover (see <see cref="TrustedFolders.FolderFor"/>).</param>
public sealed record TrustQuestion(string FileName, string Command, string Folder);

/// <summary>What the trust decided for the script of a configuration file.</summary>
public enum TrustDecision
{
    /// <summary>The script runs: the file has none, its folder is trusted, or the user trusted the folder and the answer was saved.</summary>
    Run,

    /// <summary>The user trusted the folder, but the answer could not be saved. The script runs this time, and the user is asked again next time.</summary>
    RunUnsaved,

    /// <summary>The user did not trust the folder. The script does not run.</summary>
    Declined,
}

/// <summary>
/// The one place that decides whether a configuration's <c>envScript</c> may run. A file without a script, or one in a trusted folder, runs
/// without a question. Any other file is put to <c>ask</c>, and a yes is saved to the trusted folders. Every path that runs a script asks
/// here first: the command line, the pickers, the reload after an edit, and a hosted session.
/// </summary>
/// <remarks>The trusted folders are read again for each question, so that applications running at the same time see each other's answers.</remarks>
public sealed class EnvScriptTrust
{
    private readonly TrustedFolders? _folders;
    private readonly Func<TrustQuestion, bool> _ask;

    /// <param name="folders">The trusted folders, or null when there is no store location: nothing is trusted and no answer is saved.</param>
    /// <param name="ask">Asks the question. True means the user trusts the folder and the script runs.</param>
    /// <exception cref="ArgumentNullException"><paramref name="ask"/> is <c>null</c>.</exception>
    public EnvScriptTrust(TrustedFolders? folders, Func<TrustQuestion, bool> ask)
    {
        ArgumentNullException.ThrowIfNull(ask);
        _folders = folders;
        _ask = ask;
    }

    /// <summary>Whether the file's folder, or a folder above it, is trusted. It does not ask.</summary>
    /// <param name="file">The configuration file.</param>
    public bool IsTrusted(LogvuConfigFile file) => _folders is not null && _folders.IsTrusted(file.ConfigPath);

    /// <summary>The folder a trust for the file would cover, as <see cref="TrustedFolders.FolderFor"/> gives it.</summary>
    /// <param name="file">The configuration file.</param>
    /// <exception cref="IOException">The folder cannot be found: a link cannot be resolved, or a folder cannot be searched.</exception>
    public static string FolderOf(LogvuConfigFile file)
    {
        try
        {
            return TrustedFolders.FolderFor(file.ConfigPath);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new IOException(ex.Message, ex);
        }
    }

    /// <summary>
    /// Decides whether the file's script may run. Asks only when the file has a script and its folder is not trusted; a yes is then saved.
    /// </summary>
    /// <param name="file">The configuration file as read.</param>
    /// <exception cref="IOException">The folder of the file cannot be found: a link cannot be resolved, or a folder cannot be searched.</exception>
    public TrustDecision Permit(LogvuConfigFile file)
    {
        if (!file.HasEnvScript || IsTrusted(file))
        {
            return TrustDecision.Run;
        }

        string folder = FolderOf(file);
        bool trusted = _ask(new TrustQuestion(Path.GetFileName(file.ConfigPath), file.EnvScriptCommand!, folder));
        if (!trusted)
        {
            return TrustDecision.Declined;
        }

        return _folders is not null && _folders.TryTrust(folder) ? TrustDecision.Run : TrustDecision.RunUnsaved;
    }
}
