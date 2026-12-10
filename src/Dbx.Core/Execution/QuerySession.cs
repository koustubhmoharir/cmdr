using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Templates;

namespace Dbx.Core.Execution;

/// <summary>
/// The database session of one query tab: its connection, opened on the first run and reopened when it is broken or closed, and
/// the runs of the tab's query text.
/// </summary>
/// <remarks>
/// <para>
/// A run renders the text as an SQL template for the connection's dialect and variables (a provider without a dialect runs the
/// text as written), opens the connection if needed, executes the command with no timeout and streams its result sets, rows
/// affected and server messages to the sink. Cancelling the token calls <c>command.Cancel()</c>; a cancelled run ends with a
/// cancelled summary, never with the provider's cancellation error. A run has at most <see cref="RowCap"/> rows delivered per
/// result set.
/// </para>
/// <para>
/// Lines: a template or provider error gives the one-based line of the editor, counting from <paramref name="firstLine"/> for the
/// first line of the text. The rendered SQL has the template's line breaks (see <see cref="SourceLines"/>), so the line of an
/// error in the sent SQL maps the same way.
/// </para>
/// <para>
/// One run at a time: a second call while a run is active throws <see cref="InvalidOperationException"/>. Disposing the session
/// cancels a run that is active, waits for it to end and closes the connection.
/// </para>
/// </remarks>
public sealed class QuerySession : IAsyncDisposable
{
    /// <summary>The most rows in one <see cref="IExecutionSink.RowsAdded"/> call.</summary>
    public const int RowBatchSize = 200;

    private readonly ConnectionOpener _opener;
    private readonly ConnectionSpec _spec;
    private readonly IProviderExecution _provider;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _closing = new();
    private readonly List<long> _pendingCounts = new();
    private OpenedConnection? _opened;
    // The server's id of _opened, or 0 for none (server ids are positive). Written on the run's thread and read from any thread, so it is
    // an int accessed with Volatile, not a nullable that a read could tear.
    private int _serverSessionId;
    private IDisposable? _messageSubscription;
    private IExecutionSink? _sink;
    private bool _disposed;
    private int _rowCap = 10_000;

    /// <summary>Creates the session of a query tab. The connection is not opened until the first run.</summary>
    /// <param name="opener">Opens the connection; shared by the tabs of one configuration.</param>
    /// <param name="spec">The connection the tab's queries run on.</param>
    public QuerySession(ConnectionOpener opener, ConnectionSpec spec)
    {
        ArgumentNullException.ThrowIfNull(opener);
        ArgumentNullException.ThrowIfNull(spec);
        _opener = opener;
        _spec = spec;
        _provider = ProviderExecutions.For(spec.ProviderInfo);
    }

    /// <summary>
    /// The most rows delivered per result set. Rows beyond it are read and counted, not delivered. The default is 10 000. Set it
    /// before a run.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int RowCap
    {
        get => _rowCap;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _rowCap = value;
        }
    }

    /// <summary>The connection the session holds, or null before the first run and after a failed open. Tests close it to break the session.</summary>
    internal DbConnection? OpenConnection => _opened?.Connection;

    /// <summary>
    /// The server's id of the session's open connection (the SQL Server session id or the PostgreSQL backend process id), or null when no
    /// connection is open: before the first run, after <see cref="DisposeAsync"/>, after the connection was closed, and after a run that
    /// left the connection broken. The id is read from the connection when it is opened, so reading it costs no round trip.
    /// </summary>
    /// <remarks>
    /// Thread-safe: the id is stored in an <c>int</c> accessed with <see cref="Volatile"/>, so a read from the UI thread while a run is on
    /// another thread gets either the id or null, never a torn value. The value may be one run behind a connection that broke during a
    /// run, until the run ends.
    /// </remarks>
    public int? ServerSessionId
    {
        get
        {
            int id = Volatile.Read(ref _serverSessionId);
            return id > 0 ? id : null;
        }
    }

    /// <summary>
    /// Runs the text without parameter values. A text with parameters fails with a message naming them; use the overload with values.
    /// </summary>
    /// <param name="text">The query text, a template when the provider has a dialect.</param>
    /// <param name="firstLine">The editor line of the first line of <paramref name="text"/>, one-based.</param>
    /// <param name="sink">Receives the run.</param>
    /// <param name="token">Cancels the run; the command is cancelled on the server.</param>
    /// <returns>A task that completes when the run has finished and the sink has its summary. Errors are reported to the sink, not thrown.</returns>
    /// <exception cref="InvalidOperationException">Another run of this session is active.</exception>
    /// <exception cref="ObjectDisposedException">The session has been disposed.</exception>
    public Task RunAsync(string text, int firstLine, IExecutionSink sink, CancellationToken token) =>
        RunAsync(text, firstLine, null, sink, token);

    /// <summary>
    /// Runs the text with parameter values. The values are bound to the parameters of the rendered text, in the order of the SQL
    /// parameters; they must have been made for this text (<see cref="SqlRender.Parameters"/> of the same template, variables and
    /// dialect), or the run fails with "the parameter values were made for another query".
    /// </summary>
    /// <param name="text">The query text, a template when the provider has a dialect.</param>
    /// <param name="firstLine">The editor line of the first line of <paramref name="text"/>, one-based.</param>
    /// <param name="values">
    /// The values of the text's parameters, or null for a text without parameters. A text with parameters and null values fails
    /// with a message naming the parameters that have no values.
    /// </param>
    /// <param name="sink">Receives the run.</param>
    /// <param name="token">Cancels the run; the command is cancelled on the server.</param>
    /// <returns>A task that completes when the run has finished and the sink has its summary. Errors are reported to the sink, not thrown.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="sink"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="firstLine"/> is less than 1.</exception>
    /// <exception cref="InvalidOperationException">Another run of this session is active.</exception>
    /// <exception cref="ObjectDisposedException">The session has been disposed.</exception>
    public Task RunAsync(string text, int firstLine, ParameterValues? values, IExecutionSink sink, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentOutOfRangeException.ThrowIfLessThan(firstLine, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_gate.Wait(0))
        {
            throw new InvalidOperationException("this query tab is already running a query");
        }

        return RunGuardedAsync(text, firstLine, values, sink, token);
    }

    /// <summary>
    /// Cancels a run that is active, waits for it to end and closes the connection. Later runs throw.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _closing.Cancel();
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await CloseConnectionAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
            _closing.Dispose();
        }
    }

    // Holds the gate for the whole run. The sink's Finished is called before the gate is released, so a sink that starts another run gets the error.
    private async Task RunGuardedAsync(string text, int firstLine, ParameterValues? values, IExecutionSink sink, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(token, _closing.Token);
        try
        {
            _sink = sink;
            Outcome outcome;
            try
            {
                outcome = await ExecuteAsync(text, firstLine, values, sink, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
                outcome = Outcome.Cancel();
            }
            catch (Exception ex)
            {
                outcome = Outcome.Fail(ex.Message, null);
            }

            if (outcome.Cancelled)
            {
                sink.Message(new ExecutionMessage(MessageKind.Info, "Cancelled.", null));
            }
            else if (outcome.Error is { } error)
            {
                sink.Message(new ExecutionMessage(MessageKind.Error, error, outcome.ErrorLine));
            }

            sink.Finished(new ExecutionSummary(clock.Elapsed, outcome.Cancelled, outcome.Error, outcome.ErrorLine));
        }
        finally
        {
            _sink = null;
            _pendingCounts.Clear();
            if (_opened is { } held && held.Connection.State != ConnectionState.Open)
            {
                Volatile.Write(ref _serverSessionId, 0);
            }

            _gate.Release();
        }
    }

    private async Task<Outcome> ExecuteAsync(string text, int firstLine, ParameterValues? values, IExecutionSink sink, CancellationToken token)
    {
        string sql = text;
        IReadOnlyList<BoundParameter> bound = [];
        ISqlDialect? dialect = _spec.ProviderInfo.Dialect;
        if (dialect is null)
        {
            if (values is not null)
            {
                return Outcome.Fail($"provider {_spec.ProviderInfo.DisplayName} does not take parameter values", null);
            }
        }
        else
        {
            SqlRender render;
            try
            {
                render = SqlTemplate.Parse(text).Render(dialect, _spec.VariableMap);
            }
            catch (SqlTemplateException ex)
            {
                return Outcome.Fail(ex.Message, SourceLines.LineOf(text, ex.Offset) + firstLine - 1);
            }

            if (render.MissingVariables.Count > 0)
            {
                return Outcome.Fail(
                    $"the query uses variable '{render.MissingVariables[0]}', which connection '{_spec.Name}' does not define in variables",
                    null);
            }

            if (render.Parameters.Names.Count > 0 && values is null)
            {
                return Outcome.Fail(
                    "the query has parameters that have no values: " + string.Join(", ", render.Parameters.Names),
                    null);
            }

            if (values is not null)
            {
                try
                {
                    bound = values.Bind();
                }
                catch (DbxException ex)
                {
                    return Outcome.Fail(ex.Message, null);
                }

                if (!bound.Select(parameter => parameter.SqlName).SequenceEqual(render.Parameters.RenderedNames, StringComparer.Ordinal))
                {
                    return Outcome.Fail("the parameter values were made for another query", null);
                }
            }

            sql = render.Sql;
        }

        OpenedConnection opened;
        try
        {
            opened = await EnsureOpenAsync(token).ConfigureAwait(false);
        }
        catch (DbxException ex)
        {
            return Outcome.Fail(ex.Message, null);
        }

        await using DbCommand command = opened.Connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 0;
        if (values is not null && dialect is not null)
        {
            ParameterBinder.Add(command, dialect, bound);
        }

        using IDisposable countSubscription = _provider.SubscribeStatementCounts(command, count => _pendingCounts.Add(count));
        using CancellationTokenRegistration registration = token.Register(() => CancelCommand(command));
        int cap = RowCap;
        try
        {
            await using DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            int index = 0;
            do
            {
                FlushCounts(sink);
                if (reader.FieldCount > 0)
                {
                    await ReadResultSetAsync(reader, index, cap, sink, token).ConfigureAwait(false);
                    index++;
                }
            }
            while (await reader.NextResultAsync(token).ConfigureAwait(false));

            _provider.ReportStatementCounts(reader, count => _pendingCounts.Add(count));
            FlushCounts(sink);
            return Outcome.Done();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return Outcome.Cancel();
        }
        catch (DbException) when (token.IsCancellationRequested)
        {
            return Outcome.Cancel();
        }
        catch (DbException ex)
        {
            int? line = _provider.ErrorLine(ex, sql);
            return Outcome.Fail(ex.Message, line is { } sqlLine ? sqlLine + firstLine - 1 : null);
        }
    }

    // Reads one result set: its rows up to the cap are delivered in batches, the rest are counted. The statements' row counts that
    // arrived during the read belong to this statement, so they are dropped.
    private async Task ReadResultSetAsync(DbDataReader reader, int index, int cap, IExecutionSink sink, CancellationToken token)
    {
        var columns = new ResultColumn[reader.FieldCount];
        for (int i = 0; i < columns.Length; i++)
        {
            columns[i] = new ResultColumn(reader.GetName(i), reader.GetDataTypeName(i), reader.GetFieldType(i));
        }

        sink.ResultSetStarted(index, columns);
        long total = 0;
        var batch = new List<object?[]>(RowBatchSize);
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            total++;
            if (total > cap)
            {
                continue;
            }

            var row = new object?[columns.Length];
            for (int i = 0; i < row.Length; i++)
            {
                object value = reader.GetValue(i);
                row[i] = value is DBNull ? null : value;
            }

            batch.Add(row);
            if (batch.Count == RowBatchSize)
            {
                sink.RowsAdded(index, batch);
                batch = new List<object?[]>(RowBatchSize);
            }
        }

        if (batch.Count > 0)
        {
            sink.RowsAdded(index, batch);
        }

        _pendingCounts.Clear();
        sink.ResultSetEnded(index, total, total > cap);
    }

    // Reports the rows affected by the statements that completed since the last flush.
    private void FlushCounts(IExecutionSink sink)
    {
        foreach (long count in _pendingCounts)
        {
            if (count >= 0)
            {
                string text = count == 1
                    ? "(1 row affected)"
                    : "(" + count.ToString(CultureInfo.InvariantCulture) + " rows affected)";
                sink.Message(new ExecutionMessage(MessageKind.RowsAffected, text, null));
            }
        }

        _pendingCounts.Clear();
    }

    private async Task<OpenedConnection> EnsureOpenAsync(CancellationToken token)
    {
        if (_opened is { } current && current.Connection.State == ConnectionState.Open)
        {
            return current;
        }

        await CloseConnectionAsync().ConfigureAwait(false);
        OpenedConnection opened = await _opener.OpenAsync(_spec, token).ConfigureAwait(false);
        _opened = opened;
        Volatile.Write(ref _serverSessionId, _provider.ServerSessionId(opened.Connection) ?? 0);
        _messageSubscription = _provider.SubscribeMessages(opened.Connection, OnServerMessage);
        return opened;
    }

    private async Task CloseConnectionAsync()
    {
        Volatile.Write(ref _serverSessionId, 0);
        _messageSubscription?.Dispose();
        _messageSubscription = null;
        if (_opened is { } old)
        {
            _opened = null;
            await old.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void OnServerMessage(string text)
    {
        _sink?.Message(new ExecutionMessage(MessageKind.Info, text, null));
    }

    // The provider rejects a cancel when the command has ended or the connection has closed; there is nothing left to cancel then.
    private static void CancelCommand(DbCommand command)
    {
        try
        {
            command.Cancel();
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException or ObjectDisposedException)
        {
        }
    }

    private sealed record Outcome(bool Cancelled, string? Error, int? ErrorLine)
    {
        public static Outcome Done() => new(false, null, null);

        public static Outcome Cancel() => new(true, null, null);

        public static Outcome Fail(string message, int? line) => new(false, message, line);
    }
}
