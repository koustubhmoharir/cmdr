using System.Diagnostics;

namespace Termex.Lsp;

/// <summary>The user a program is run as when termex itself runs as root, for example by sudo.</summary>
/// <param name="Name">The login name.</param>
/// <param name="Home">The home folder, where the program keeps its caches.</param>
public record ServerUser(string Name, string Home)
{
    // Folders that sudo -E or root's own login may name, which the user might not be able to write.
    private static readonly string[] OtherUsersFolders = ["XDG_CACHE_HOME", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_STATE_HOME", "XDG_RUNTIME_DIR"];

    /// <summary>Makes the whole process run as the user, so that what it writes, also in the home folder, is not left to root.</summary>
    internal void Apply(ProcessStartInfo start)
    {
        start.UserName = Name;
        start.Environment["HOME"] = Home;
        start.Environment["USER"] = Name;
        start.Environment["LOGNAME"] = Name;
        foreach (string name in OtherUsersFolders) start.Environment.Remove(name);
    }
}
