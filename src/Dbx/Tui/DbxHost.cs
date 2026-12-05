using Dbx.Core.Config;
using Shared.Tui;
using Terminal.Gui.App;

namespace Dbx.Tui;

/// <summary>
/// Runs dbx's Terminal.Gui application: creates it, applies the shared look, runs the main window until the user quits, and disposes the
/// application on every path, including an exception.
/// </summary>
internal static class DbxHost
{
    /// <summary>Runs the main window for a configuration until the user quits. The terminal is restored before this returns.</summary>
    /// <param name="config">The configuration to show.</param>
    /// <exception cref="ArgumentNullException"><paramref name="config"/> is <c>null</c>.</exception>
    public static void Run(DbxConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        IApplication app = Application.Create();
        try
        {
            app.Init();
            AppLook.Apply();
            using MainWindow window = CreateWindow(app, config);
            app.Run(window);
        }
        finally
        {
            app.Dispose();
        }
    }

    /// <summary>
    /// The main window of a configuration on an initialised application, not yet run. Ctrl+O raises the connections request, which this step
    /// answers with a message: the connections dialog comes in the next step.
    /// </summary>
    /// <param name="app">The initialised application.</param>
    /// <param name="config">The configuration to show.</param>
    internal static MainWindow CreateWindow(IApplication app, DbxConfig config)
    {
        var window = new MainWindow(app, config);
        window.ConnectionsRequested += () => window.ShowMessage("Connections dialog: not implemented yet");
        return window;
    }
}
