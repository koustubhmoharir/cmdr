using System.Diagnostics.CodeAnalysis;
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
}
