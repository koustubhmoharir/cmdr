using System.Data.Common;

namespace Dbx.Core.Catalog;

/// <summary>
/// One parameterised command of a catalog read, and the reader of its result set. The parameters are named as the command's
/// placeholders (<c>@schema</c> is named <c>schema</c>); a value of null is sent as NULL.
/// </summary>
/// <param name="Sql">The command text.</param>
/// <param name="Parameters">The parameters, by name.</param>
/// <param name="Read">Reads every row of the result set. It must not dispose the reader.</param>
internal sealed record CatalogQuery(
    string Sql,
    IReadOnlyList<(string Name, object? Value)> Parameters,
    Func<DbDataReader, CancellationToken, Task> Read);

/// <summary>
/// Runs several catalog queries in one round trip. On a provider that can batch (<see cref="DbConnection.CanCreateBatch"/>) they go
/// out as one <see cref="DbBatch"/>, each with its own parameters, and their result sets are handed to the readers in order; on any
/// other connection they run one after another on the same connection. Every command has a 120 s timeout, as the schema loader's.
/// </summary>
internal static class CatalogBatch
{
    /// <summary>The timeout of each catalog command, in seconds; the same as the schema loader's.</summary>
    public const int CommandTimeoutSeconds = 120;

    /// <summary>
    /// Runs the queries in order and gives each result set to its reader. Nothing is run for an empty list.
    /// </summary>
    /// <param name="connection">An open connection.</param>
    /// <param name="queries">The queries, in the order their results are read.</param>
    /// <param name="token">Cancels the read.</param>
    /// <exception cref="DbException">The database failed; the caller maps it.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
    public static async Task RunAsync(DbConnection connection, IReadOnlyList<CatalogQuery> queries, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(queries);
        if (queries.Count == 0)
        {
            return;
        }

        if (connection.CanCreateBatch)
        {
            await RunBatchAsync(connection, queries, token).ConfigureAwait(false);
            return;
        }

        foreach (CatalogQuery query in queries)
        {
            using DbCommand command = connection.CreateCommand();
            command.CommandText = query.Sql;
            command.CommandTimeout = CommandTimeoutSeconds;
            foreach ((string name, object? value) in query.Parameters)
            {
                command.Parameters.Add(Parameter(command, name, value));
            }

            await using DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            await query.Read(reader, token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Runs the queries as one batch. The result sets follow each other, so <see cref="DbDataReader.NextResultAsync(CancellationToken)"/>
    /// moves from one query to the next.
    /// </summary>
    /// <param name="connection">An open connection that can batch.</param>
    /// <param name="queries">The queries, in order.</param>
    /// <param name="token">Cancels the read.</param>
    private static async Task RunBatchAsync(DbConnection connection, IReadOnlyList<CatalogQuery> queries, CancellationToken token)
    {
        await using DbBatch batch = connection.CreateBatch();
        batch.Timeout = CommandTimeoutSeconds;
        // DbBatchCommand has no CreateParameter, so a command of the same connection makes the parameters: they are of the
        // provider's own type.
        using DbCommand factory = connection.CreateCommand();
        foreach (CatalogQuery query in queries)
        {
            DbBatchCommand command = batch.CreateBatchCommand();
            command.CommandText = query.Sql;
            foreach ((string name, object? value) in query.Parameters)
            {
                command.Parameters.Add(Parameter(factory, name, value));
            }

            batch.BatchCommands.Add(command);
        }

        await using DbDataReader reader = await batch.ExecuteReaderAsync(token).ConfigureAwait(false);
        for (int i = 0; i < queries.Count; i++)
        {
            if (i > 0 && !await reader.NextResultAsync(token).ConfigureAwait(false))
            {
                // The database sent fewer result sets than commands; this is a defect of the query text, not of the user's data.
                throw new InvalidOperationException("the catalog batch returned fewer result sets than it has commands");
            }

            await queries[i].Read(reader, token).ConfigureAwait(false);
        }
    }

    /// <summary>Makes a parameter of the provider's type, with a value that null sends as NULL.</summary>
    /// <param name="factory">A command of the connection, used to make the parameter.</param>
    /// <param name="name">The parameter's name, without the <c>@</c>.</param>
    /// <param name="value">The value; null sends NULL.</param>
    private static DbParameter Parameter(DbCommand factory, string name, object? value)
    {
        DbParameter parameter = factory.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        return parameter;
    }
}
