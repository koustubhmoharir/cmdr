using Cleanup.Tui;
using Shared.Tui;

namespace Smgr;

/// <summary>What the command line gives to open a tab with, or why it cannot.</summary>
/// <param name="Value">What the tab is opened with, or null for its default.</param>
/// <param name="Error">Why the arguments cannot be used, or null when they can.</param>
internal sealed record TabArguments(string? Value = null, string? Error = null);

/// <summary>
/// A tab that is always there. The list of them, <see cref="All"/>, is the order of the tabs, the names the command line takes and the usage.
/// </summary>
/// <param name="Command">The name of the tab on the command line.</param>
/// <param name="Usage">The arguments of the tab as the usage shows them, or nothing when it takes none.</param>
/// <param name="Parse">Reads the arguments after the name. Null when the tab does not take them.</param>
/// <param name="Create">Makes the tab of a window from what <paramref name="Parse"/> gave. Null when the window cannot have the tab.</param>
internal sealed record FixedTab(string Command, string Usage, Func<string[], TabArguments?> Parse, Func<SmgrWindow, string?, IEditorSession?> Create)
{
    public static FixedTab Processes { get; } = new("processes", "", NoArguments,
        (window, _) => window.ProcessesAvailable ? new ProcessesSession(window) : null);

    public static FixedTab Services { get; } = new("services", "", NoArguments, (window, _) => new ServicesSession(window));

    public static FixedTab Cleanup { get; } = new("cleanup", "[config.json]", CleanupArguments,
        (window, config) => (config ?? window.DefaultCleanupConfig) is { } path ? window.NewCleanup(path) : null);

    public static IReadOnlyList<FixedTab> All { get; } = [Processes, Services, Cleanup];

    private static TabArguments? NoArguments(string[] args) => args.Length == 0 ? new() : null;

    // At most the configuration file, which has to be one that loads.
    private static TabArguments? CleanupArguments(string[] args)
    {
        if (args.Length == 0) return new();
        if (args is not [var file] || file.StartsWith('-')) return null;
        try
        {
            string full = Path.GetFullPath(file);
            return new(full, CleanupSessions.Refusal(full));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return new(Error: ex.Message);
        }
    }
}
