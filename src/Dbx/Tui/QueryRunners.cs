using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Execution;
using Dbx.Core.Templates;

namespace Dbx.Tui;

/// <summary>
/// Runs the text of one query tab on its connection: the database session of the tab. The window holds one per query tab, made on the tab's
/// first run. Tests substitute fakes, driven by gates.
/// </summary>
internal interface IQueryRunner : IAsyncDisposable
{
    /// <summary>
    /// The server's id of the runner's session (the SQL Server session id or the PostgreSQL backend process id), or null when no connection is
    /// open. Read from any thread; the Activity tab uses it to find the query tab that owns a session.
    /// </summary>
    int? ServerSessionId { get; }

    /// <summary>Runs the text and reports the run to the sink. Errors are reported to the sink, not thrown.</summary>
    /// <param name="text">The text to run.</param>
    /// <param name="firstLine">The editor line of the first line of <paramref name="text"/>, one-based.</param>
    /// <param name="values">The values of the text's parameters, or null for a text without parameters.</param>
    /// <param name="sink">Receives the run. Its calls may come on any thread.</param>
    /// <param name="token">Cancels the run.</param>
    /// <returns>A task that completes when the run has ended.</returns>
    Task RunAsync(string text, int firstLine, ParameterValues? values, IExecutionSink sink, CancellationToken token);
}

/// <summary>Makes the runner of a query tab for a connection. The window calls it on the tab's first run.</summary>
internal interface IQueryRunnerFactory
{
    /// <summary>Makes a runner for a connection. Nothing is opened until the first run.</summary>
    /// <param name="spec">The connection the tab's queries run on.</param>
    IQueryRunner Create(ConnectionSpec spec);
}

/// <summary>The runner of the application: a <see cref="QuerySession"/>, which holds the connection of the tab.</summary>
internal sealed class SessionQueryRunner : IQueryRunner
{
    private readonly QuerySession _session;

    /// <summary>Wraps a session.</summary>
    /// <param name="session">The session of the query tab.</param>
    public SessionQueryRunner(QuerySession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    /// <inheritdoc/>
    public int? ServerSessionId => _session.ServerSessionId;

    /// <inheritdoc/>
    public Task RunAsync(string text, int firstLine, ParameterValues? values, IExecutionSink sink, CancellationToken token) =>
        _session.RunAsync(text, firstLine, values, sink, token);

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => _session.DisposeAsync();
}

/// <summary>The factory of the application: its sessions open their connections through one <see cref="ConnectionOpener"/>.</summary>
internal sealed class SessionQueryRunnerFactory : IQueryRunnerFactory
{
    private readonly ConnectionOpener _opener;

    /// <summary>Creates the factory of a configuration.</summary>
    /// <param name="opener">The opener of the configuration; its secrets are read with the configuration's region.</param>
    public SessionQueryRunnerFactory(ConnectionOpener opener)
    {
        ArgumentNullException.ThrowIfNull(opener);
        _opener = opener;
    }

    /// <inheritdoc/>
    public IQueryRunner Create(ConnectionSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new SessionQueryRunner(new QuerySession(_opener, spec) { RowCap = QueryResults.DefaultRowCap });
    }
}

/// <summary>What a run executes: the selection, or the whole text when nothing is selected, and the editor line it starts at.</summary>
internal static class RunInput
{
    /// <summary>
    /// The text to run: the selected text when there is a selection, else the whole text. The first line is the line of the selection's
    /// start (one-based, counting the line breaks before it), or 1 for the whole text.
    /// </summary>
    /// <param name="text">The whole text of the editor.</param>
    /// <param name="selectionStart">The offset of the selection's start in <paramref name="text"/>.</param>
    /// <param name="selectedText">The selected text; empty when there is no selection.</param>
    public static (string Text, int FirstLine) Of(string text, int selectionStart, string selectedText)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(selectedText);
        return selectedText.Length == 0 ? (text, 1) : (selectedText, LineOf(text, selectionStart));
    }

    /// <summary>
    /// The one-based line of an offset in a text: one more than the line breaks before it. A line break is <c>\n</c>, or a <c>\r</c> that is not
    /// followed by <c>\n</c>.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="offset">The offset, in UTF-16 units.</param>
    public static int LineOf(string text, int offset)
    {
        int line = 1;
        int end = Math.Min(Math.Max(0, offset), text.Length);
        for (int i = 0; i < end; i++)
        {
            if (text[i] == '\n' || (text[i] == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n')))
            {
                line++;
            }
        }

        return line;
    }
}
