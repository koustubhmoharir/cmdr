using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Shared.Tui.Tests;

/// <summary>
/// Keeps Terminal.Gui's drivers away from the real terminal for the whole test assembly. Without it, the ANSI driver asks the console that runs
/// the tests for its size (on Windows, where the test host has one) and shrinks the screen that a test set, so a capture reads past its end.
/// </summary>
internal static class TestEnvironment
{
    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "The drivers read the variable when an application is initialised, so it must be set before any test runs.")]
    internal static void DisableRealDriverIO() => Environment.SetEnvironmentVariable("DisableRealDriverIO", "1");

    // The tests compare text that depends on the culture, such as the short date in the Modified column, so they run in the invariant culture
    // whatever the machine's regional settings are. The default is set for the threads that the tests start, and the current culture for this one.
    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "The culture must be set before any test runs, on every thread that a test uses.")]
    internal static void UseInvariantCulture()
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
    }
}
