using System.Runtime.CompilerServices;

namespace Shared.Tui.TestSupport;

/// <summary>
/// Loads Shared.Tui before any test runs. Its module initializer removes the dialog shadows (see <see cref="AppLook"/>), as it has in an application
/// before its first dialog. Without this, a test that runs alone could create a dialog first, with the shadow and another size.
/// </summary>
internal static class SharedTuiLoader
{
    [ModuleInitializer]
    internal static void Load() => RuntimeHelpers.RunModuleConstructor(typeof(AppLook).Module.ModuleHandle);
}
