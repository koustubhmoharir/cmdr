using System.Data;
using System.Data.Common;

namespace Dbx.Core.Tests.Catalog;

/// <summary>
/// A connection that serves schema collections built by the test, and records every collection it is asked for with its
/// restriction values. A restriction applies to the column the test names for its position, so a wrong position gives wrong rows
/// rather than being hidden by a filter in the code under test.
/// </summary>
internal sealed class FakeSchemaConnection : DbConnection
{
    private readonly Dictionary<string, Served> served = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Request> asked = [];

    // The base setter takes a nullable value that the abstract getter's non-null type does not reflect; the fake keeps no string.
#pragma warning disable CS8765
    /// <inheritdoc/>
    public override string ConnectionString { get; set; } = string.Empty;
#pragma warning restore CS8765

    /// <summary>One collection the connection serves: its rows and the column each restriction position filters.</summary>
    private sealed record Served(DataTable Table, string?[] RestrictionColumns, Exception? Refusal);

    /// <summary>One request for a collection, with the restriction values it was asked with (empty when unrestricted).</summary>
    public sealed record Request(string Collection, string?[] Restrictions);

    /// <summary>Every request, in order.</summary>
    public IReadOnlyList<Request> Asked => asked;

    /// <summary>Serves a collection. <paramref name="restrictionColumns"/> names the column that restriction 1, 2, ... filters; null for none.</summary>
    /// <param name="collection">The collection's name.</param>
    /// <param name="table">The rows.</param>
    /// <param name="restrictionColumns">The filtered column for each restriction position.</param>
    public void Serve(string collection, DataTable table, params string?[] restrictionColumns) =>
        served[collection] = new Served(table, restrictionColumns, null);

    /// <summary>Makes a collection refuse the request with the given exception.</summary>
    /// <param name="collection">The collection's name.</param>
    /// <param name="refusal">The exception the request throws.</param>
    public void Refuse(string collection, Exception refusal) =>
        served[collection] = new Served(new DataTable(), [], refusal);

    /// <inheritdoc/>
    /// <inheritdoc/>
    public override string Database => "fake";

    /// <inheritdoc/>
    public override string DataSource => "fake";

    /// <inheritdoc/>
    public override string ServerVersion => "0";

    /// <inheritdoc/>
    public override ConnectionState State => ConnectionState.Open;

    /// <inheritdoc/>
    public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Close()
    {
    }

    /// <inheritdoc/>
    public override void Open()
    {
    }

    /// <inheritdoc/>
    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();

    /// <inheritdoc/>
    protected override DbCommand CreateDbCommand() => throw new NotSupportedException();

    /// <inheritdoc/>
    public override DataTable GetSchema(string collectionName) => Get(collectionName, []);

    /// <inheritdoc/>
    public override DataTable GetSchema(string collectionName, string?[] restrictionValues) => Get(collectionName, restrictionValues);

    /// <inheritdoc/>
    public override Task<DataTable> GetSchemaAsync(string collectionName, CancellationToken cancellationToken) =>
        Task.FromResult(Get(collectionName, []));

    /// <inheritdoc/>
    public override Task<DataTable> GetSchemaAsync(string collectionName, string?[] restrictionValues, CancellationToken cancellationToken) =>
        Task.FromResult(Get(collectionName, restrictionValues));

    private DataTable Get(string collectionName, string?[] restrictionValues)
    {
        asked.Add(new Request(collectionName, restrictionValues));
        if (collectionName.Equals("MetaDataCollections", StringComparison.OrdinalIgnoreCase))
        {
            return served.TryGetValue("MetaDataCollections", out Served? meta) ? meta.Table : new DataTable();
        }

        if (!served.TryGetValue(collectionName, out Served? collection))
        {
            throw new ArgumentException("The collection " + collectionName + " is not supported.", nameof(collectionName));
        }

        if (collection.Refusal is not null)
        {
            throw collection.Refusal;
        }

        DataTable result = collection.Table.Clone();
        foreach (DataRow row in collection.Table.Rows)
        {
            if (Matches(row, collection.RestrictionColumns, restrictionValues))
            {
                result.ImportRow(row);
            }
        }

        return result;
    }

    private static bool Matches(DataRow row, string?[] restrictionColumns, string?[] restrictionValues)
    {
        for (int i = 0; i < restrictionValues.Length && i < restrictionColumns.Length; i++)
        {
            string? value = restrictionValues[i];
            string? column = restrictionColumns[i];
            if (value is null || column is null)
            {
                continue;
            }

            if (!string.Equals(row[column] as string, value, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
