namespace Dbx.Core.Tests.Connections;

/// <summary>
/// A fact that runs against the PostgreSQL test database. When the database's password file is missing, the test is skipped with
/// the reason shown in the test run. The attribute does not contact the network.
/// </summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    /// <summary>Creates the attribute; it sets the skip reason when the PostgreSQL test database is not configured.</summary>
    public PostgresFactAttribute()
    {
        Skip = TestDatabases.PostgresSkipReason;
    }
}
