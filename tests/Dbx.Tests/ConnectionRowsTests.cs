using Dbx.Core.Config;
using Dbx.Tui;
using Shared.Tui;

namespace Dbx.Tests;

/// <summary>
/// The connections list's row texts, exactly: the marker, the aligned name and provider columns, the masked string, the cut with an ellipsis, wide
/// characters, the empty message, and rows that never pass their width.
/// </summary>
public sealed class ConnectionRowsTests
{
    private const string EmptyMessage = "No connections yet. Ctrl+I adds one.";

    /// <summary>
    /// A configuration with three connections in file order: one with a plain-text password, one with a password written in the string, and
    /// one whose password is a secret reference.
    /// </summary>
    private static DbxConfig Three() => DbxConfigFile.Parse(
        Path.Combine(Path.GetTempPath(), "dbx-tests", "rows.json"),
        """
        {
          "secrets": { "aws": { "region": "ap-south-1" } },
          "connections": {
            "alpha": { "provider": "Npgsql", "connectionString": "Host=postgres;Database=alpha;Username=dev" },
            "beta": { "provider": "Microsoft.Data.SqlClient", "connectionString": "Server=sql;Database=beta;User Id=u;Password=S3cr3t" },
            "gamma": { "provider": "Microsoft.Data.SqlClient", "connectionString": "Server=sql;Password=${aws-secret:dev/db}" }
          }
        }
        """);

    /// <summary>A configuration with the given connections, as name and connection string pairs, all PostgreSQL.</summary>
    private static DbxConfig Postgres(params (string Name, string Connection)[] connections) => DbxConfigFile.Parse(
        Path.Combine(Path.GetTempPath(), "dbx-tests", "rows.json"),
        "{ \"connections\": { " + string.Join(", ", connections.Select(c => $"\"{c.Name}\": {{ \"provider\": \"Npgsql\", \"connectionString\": \"{c.Connection}\" }}")) + " } }");

    [Fact]
    public void Rows_have_the_marker_the_name_the_provider_and_the_masked_string_in_aligned_columns()
    {
        DbxConfig config = Three();

        IReadOnlyList<string> rows = ConnectionRows.Lines(config.Connections, 80);

        Assert.Equal(
            new[]
            {
                "  alpha  PostgreSQL  Host=postgres;Database=alpha;Username=dev",
                "⚠ beta   SQL Server  Server=sql;Database=beta;User Id=u;Password=********",
                "  gamma  SQL Server  Server=sql;Password=${aws-secret:dev/db}",
            },
            rows);
    }

    [Fact]
    public void The_provider_column_starts_at_the_same_column_in_every_row()
    {
        IReadOnlyList<string> rows = ConnectionRows.Lines(Three().Connections, 80);

        foreach (string row in rows)
        {
            // The marker (2) and the name column (5) and its gap (2) come before the provider, in every row.
            string provider = row.Contains("PostgreSQL", StringComparison.Ordinal) ? "PostgreSQL" : "SQL Server";
            Assert.Equal(9, TextWidth.Columns(row[..row.IndexOf(provider, StringComparison.Ordinal)]));
        }
    }

    [Fact]
    public void A_masked_string_that_does_not_fit_is_cut_with_an_ellipsis_at_its_last_column()
    {
        IReadOnlyList<string> rows = ConnectionRows.Lines(Three().Connections, 40);

        // The masked column is 40 - 2 - 5 - 2 - 10 - 2 = 19 columns: the text keeps 18 and the ellipsis takes the last.
        Assert.Equal(
            new[]
            {
                "  alpha  PostgreSQL  Host=postgres;Data…",
                "⚠ beta   SQL Server  Server=sql;Databas…",
                "  gamma  SQL Server  Server=sql;Passwor…",
            },
            rows);
    }

    [Fact]
    public void Wide_characters_take_two_columns_each_in_the_name_column()
    {
        IReadOnlyList<string> rows = ConnectionRows.Lines(Postgres(("東京", "Host=x"), ("ab", "Host=x")).Connections, 40);

        // The name column is the width of the widest name, 4 columns; 東京 takes all four and ab is padded to them.
        Assert.Equal(
            new[]
            {
                "  東京  PostgreSQL  Host=x",
                "  ab    PostgreSQL  Host=x",
            },
            rows);
        foreach (string row in rows)
        {
            Assert.Equal(8, TextWidth.Columns(row.Substring(0, row.IndexOf("PostgreSQL", StringComparison.Ordinal))));
        }
    }

    [Fact]
    public void The_warning_marker_is_two_columns_wide_as_the_blank_marker_is()
    {
        Assert.Equal(2, TextWidth.Columns(ConnectionRows.Warning));
        Assert.Equal("⚠ ", ConnectionRows.Warning);
    }

    [Fact]
    public void A_connection_is_marked_only_when_its_password_is_in_plain_text()
    {
        DbxConfig config = Three();

        Assert.False(ConnectionRows.HasPlainTextPassword(config.Connections[0]));
        Assert.True(ConnectionRows.HasPlainTextPassword(config.Connections[1]));
        Assert.False(ConnectionRows.HasPlainTextPassword(config.Connections[2]));
    }

    [Fact]
    public void An_empty_list_gives_the_empty_message_as_its_only_row()
    {
        IReadOnlyList<string> rows = ConnectionRows.Lines([], 80);

        Assert.Equal([EmptyMessage], rows);
    }

    [Fact]
    public void Every_row_is_no_wider_than_the_width_at_any_width()
    {
        DbxConfig config = Three();

        for (int width = 1; width <= 90; width++)
        {
            foreach (string row in ConnectionRows.Lines(config.Connections, width))
            {
                Assert.True(TextWidth.Columns(row) <= width, $"the row '{row}' is wider than {width}");
            }
        }
    }
}
