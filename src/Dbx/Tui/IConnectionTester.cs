using Dbx.Core.Config;
using Dbx.Core.Connections;

namespace Dbx.Tui;

/// <summary>
/// Tests a connection: opens it the way it is opened and reports what the server says. The dialogs call it for Test and Open on a background
/// task and take the result on the UI thread. Tests inject fakes.
/// </summary>
internal interface IConnectionTester
{
    /// <summary>Opens the connection and closes it again.</summary>
    /// <param name="spec">The connection to test; it need not be saved.</param>
    /// <param name="token">Cancels the test, including a secret fetch.</param>
    /// <returns>What the server reported.</returns>
    /// <exception cref="Dbx.Core.DbxException">The connection could not be opened; the message names the connection and holds no secret.</exception>
    /// <exception cref="OperationCanceledException">The test was cancelled through <paramref name="token"/>.</exception>
    Task<ConnectionTestResult> TestAsync(ConnectionSpec spec, CancellationToken token);
}

/// <summary>
/// The tester of the application: a <see cref="ConnectionOpener"/> made for one configuration, so that its secrets are read with the
/// configuration's region. The window makes a new one when the configuration changes.
/// </summary>
internal sealed class ConnectionTester : IConnectionTester
{
    private readonly ConnectionOpener _opener;

    /// <summary>Creates the tester for a configuration.</summary>
    /// <param name="config">The configuration whose secrets are read.</param>
    /// <exception cref="ArgumentNullException"><paramref name="config"/> is <c>null</c>.</exception>
    public ConnectionTester(DbxConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _opener = new ConnectionOpener(config);
    }

    /// <inheritdoc/>
    public Task<ConnectionTestResult> TestAsync(ConnectionSpec spec, CancellationToken token) => _opener.TestAsync(spec, token);
}
