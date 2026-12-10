using Dbx.Core.Activity;
using Dbx.Core.Config;
using Dbx.Core.Providers;

namespace Dbx.Core.Tests.Activity;

/// <summary>Whether two connections are to the same server: the host and port of the connection string, the provider, and the name as the fallback.</summary>
public sealed class ActivityServersTests
{
    private static ConnectionSpec Pg(string name, string connectionString) =>
        new(name, KnownProviders.PostgreSql.InvariantName, KnownProviders.PostgreSql, connectionString, [], []);

    private static ConnectionSpec Ms(string name, string connectionString) =>
        new(name, KnownProviders.SqlServer.InvariantName, KnownProviders.SqlServer, connectionString, [], []);

    [Fact]
    public void The_same_host_and_port_are_the_same_server_whatever_the_database_and_the_case()
    {
        ConnectionSpec a = Pg("sales", "Host=Postgres.Local;Port=5432;Database=sales;Username=app");
        ConnectionSpec b = Pg("reports", "host=postgres.local;Port=5432;Database=reports;Username=reader");

        Assert.True(ActivityServers.SameServer(a, b));
    }

    [Fact]
    public void A_different_host_is_another_server()
    {
        Assert.False(ActivityServers.SameServer(Pg("a", "Host=one;Database=x"), Pg("b", "Host=two;Database=x")));
    }

    [Fact]
    public void A_different_port_is_another_server()
    {
        Assert.False(ActivityServers.SameServer(Pg("a", "Host=one;Port=5432"), Pg("b", "Host=one;Port=5433")));
    }

    [Fact]
    public void A_PostgreSQL_connection_with_no_port_is_on_the_default_port()
    {
        Assert.True(ActivityServers.SameServer(Pg("a", "Host=one;Database=x"), Pg("b", "Host=one;Port=5432;Database=y")));
        Assert.False(ActivityServers.SameServer(Pg("a", "Host=one;Database=x"), Pg("b", "Host=one;Port=6543;Database=y")));
    }

    [Fact]
    public void A_SQL_Server_data_source_and_its_server_alias_name_the_same_server()
    {
        ConnectionSpec a = Ms("a", "Data Source=sqlhost;Initial Catalog=sales;Integrated Security=true");
        ConnectionSpec b = Ms("b", "Server=SQLHOST;Database=reports;User ID=reader;Password=x");
        ConnectionSpec c = Ms("c", "Address=sqlhost;Initial Catalog=sales");

        Assert.True(ActivityServers.SameServer(a, b));
        Assert.True(ActivityServers.SameServer(a, c));
    }

    [Fact]
    public void Different_providers_are_never_the_same_server()
    {
        Assert.False(ActivityServers.SameServer(Pg("a", "Host=sqlhost"), Ms("b", "Data Source=sqlhost")));
    }

    [Fact]
    public void A_connection_string_that_names_no_host_falls_back_to_the_name()
    {
        ConnectionSpec noHostA = Pg("alpha", "Database=x");
        ConnectionSpec noHostB = Pg("alpha", "Database=y");
        ConnectionSpec noHostOther = Pg("beta", "Database=y");

        Assert.True(ActivityServers.SameServer(noHostA, noHostB));
        Assert.False(ActivityServers.SameServer(noHostA, noHostOther));
    }

    [Fact]
    public void A_connection_string_that_does_not_parse_falls_back_to_the_name()
    {
        ConnectionSpec unreadable = Pg("alpha", "Host=one;Database='unterminated");
        ConnectionSpec same = Pg("alpha", "Host=two");
        ConnectionSpec other = Pg("beta", "Host=one");

        Assert.True(ActivityServers.SameServer(unreadable, same));
        Assert.False(ActivityServers.SameServer(unreadable, other));
    }

    [Fact]
    public void A_secret_placeholder_is_read_as_its_text_and_never_resolved()
    {
        ConnectionSpec a = Pg("a", "Host=db.local;Password=${aws-secret:dev/db#password}");
        ConnectionSpec b = Pg("b", "Host=db.local;Password=${aws-secret:other}");

        Assert.True(ActivityServers.SameServer(a, b));
        Assert.Equal("db.local:5432", ActivityServers.ServerKey(a));
    }

    [Fact]
    public void Null_connections_are_refused()
    {
        ConnectionSpec spec = Pg("a", "Host=one");
        Assert.Throws<ArgumentNullException>(() => ActivityServers.SameServer(null!, spec));
        Assert.Throws<ArgumentNullException>(() => ActivityServers.SameServer(spec, null!));
    }
}
