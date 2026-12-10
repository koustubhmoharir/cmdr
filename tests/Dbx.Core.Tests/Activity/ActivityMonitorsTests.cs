using Dbx.Core.Activity;
using Dbx.Core.Providers;
using Microsoft.Data.SqlClient;

namespace Dbx.Core.Tests.Activity;

/// <summary>Which providers have an activity view, and which monitor serves each.</summary>
public sealed class ActivityMonitorsTests
{
    [Fact]
    public void PostgreSQL_and_SQL_Server_have_an_activity_view()
    {
        Assert.True(ActivityMonitors.Supports(KnownProviders.PostgreSql));
        Assert.True(ActivityMonitors.Supports(KnownProviders.SqlServer));
        Assert.IsType<PostgresActivity>(ActivityMonitors.For(KnownProviders.PostgreSql));
        Assert.IsType<SqlServerActivity>(ActivityMonitors.For(KnownProviders.SqlServer));
    }

    [Fact]
    public void The_provider_name_is_matched_ignoring_case()
    {
        var postgres = new ProviderInfo("npgsql", "PostgreSQL", ["Password"], null, SqlClientFactory.Instance);
        var sqlServer = new ProviderInfo("MICROSOFT.DATA.SQLCLIENT", "SQL Server", ["Password"], null, SqlClientFactory.Instance);

        Assert.IsType<PostgresActivity>(ActivityMonitors.For(postgres));
        Assert.IsType<SqlServerActivity>(ActivityMonitors.For(sqlServer));
    }

    [Fact]
    public void Any_other_provider_has_no_activity_view()
    {
        var other = new ProviderInfo("System.Data.Odbc", "ODBC", ["Pwd"], null, SqlClientFactory.Instance);

        Assert.False(ActivityMonitors.Supports(other));
        Assert.Null(ActivityMonitors.For(other));
    }

    [Fact]
    public void A_null_provider_is_an_argument_error()
    {
        Assert.Throws<ArgumentNullException>(() => ActivityMonitors.Supports(null!));
        Assert.Throws<ArgumentNullException>(() => ActivityMonitors.For(null!));
    }
}
