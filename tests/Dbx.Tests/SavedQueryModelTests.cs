using Dbx.Core.Config;
using Dbx.Core.Execution;
using Dbx.Core.Queries;
using Dbx.Tui;

namespace Dbx.Tests;

/// <summary>
/// The pure parts of the saved and built-in queries: the source and modified rules of a query tab, the open of a query in the workspace, the
/// rows of the Open query list, and the first state of a parameter field.
/// </summary>
public sealed class SavedQueryModelTests
{
    [Fact]
    public void An_ad_hoc_tab_is_modified_once_its_text_is_not_empty()
    {
        var query = new QueryTab("Query 1", string.Empty, null, null);
        Assert.Null(query.Source);
        Assert.Null(query.SavedText);
        Assert.False(query.IsModified);

        query.Text = "select 1";
        Assert.True(query.IsModified);
    }

    [Fact]
    public void A_saved_tab_is_modified_when_its_text_differs_from_its_saved_text_in_both_directions()
    {
        var query = new QueryTab("Users", "select 1", new QuerySource.Saved("Users"), "select 1");
        Assert.False(query.IsModified);

        query.Text = "select 2";
        Assert.True(query.IsModified);

        query.Text = "select 1";
        Assert.False(query.IsModified);
    }

    [Fact]
    public void An_emptied_saved_tab_is_modified_because_its_saved_text_is_not_empty()
    {
        var query = new QueryTab("Users", "select 1", new QuerySource.Saved("Users"), "select 1");

        query.Text = string.Empty;

        Assert.True(query.IsModified);
    }

    [Fact]
    public void A_built_in_tab_is_not_modified_until_its_text_changes()
    {
        var query = new QueryTab("Tables", "select 1", new QuerySource.BuiltIn("Tables"), "select 1");
        Assert.False(query.IsModified);

        query.Text = "select 1 -- changed";
        Assert.True(query.IsModified);
    }

    [Fact]
    public void A_tab_given_a_source_without_its_saved_text_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new QueryTab("Users", "select 1", new QuerySource.Saved("Users"), null));
    }

    [Fact]
    public void An_ad_hoc_tab_with_a_baseline_text_is_unmodified_until_its_text_is_edited()
    {
        var query = new QueryTab("select customers", "select 1", null, "select 1");
        Assert.Null(query.Source);
        Assert.False(query.IsModified);

        query.Text = "select 1 -- changed";
        Assert.True(query.IsModified);

        query.Text = "select 1";
        Assert.False(query.IsModified);
    }

    [Fact]
    public void Changing_the_source_changes_the_title_and_the_saved_text_and_keeps_the_text()
    {
        var query = new QueryTab("Query 1", "select 1", null, null);
        Assert.True(query.IsModified);

        query.ChangeSource(new QuerySource.Saved("Fresh"), "Fresh", "select 1");

        Assert.Equal("Fresh", query.Title);
        Assert.Equal(new QuerySource.Saved("Fresh"), query.Source);
        Assert.Equal("select 1", query.Text);
        Assert.False(query.IsModified);
    }

    [Fact]
    public void Making_a_saved_tab_ad_hoc_keeps_its_text_and_marks_it_modified()
    {
        var query = new QueryTab("Users", "select 1", new QuerySource.Saved("Users"), "select 1");
        Assert.False(query.IsModified);

        query.ChangeSource(null, "Users", null);

        Assert.Null(query.Source);
        Assert.Equal("select 1", query.Text);
        Assert.True(query.IsModified);
    }

    [Fact]
    public void A_query_opens_after_the_selected_tab_and_is_selected_and_its_source_is_found_in_the_connection()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(WorkspaceTests.Spec("alpha"));
        workspace.NewQuery();
        workspace.SelectTab(0);

        QueryTab? opened = workspace.OpenQuery(new QuerySource.Saved("Users"), "Users", "select 1");

        Assert.NotNull(opened);
        Assert.Equal(["Query 1", "Users", "Query 2"], workspace.SelectedConnectionTab!.QueryTabs.Select(tab => tab.Title));
        Assert.Equal(1, workspace.SelectedConnectionTab.SelectedIndex);
        Assert.False(opened.IsModified);
        Assert.Equal(1, workspace.FindQuery(new QuerySource.Saved("Users")));
        Assert.Equal(-1, workspace.FindQuery(new QuerySource.BuiltIn("Users")));
    }

    [Fact]
    public void Opening_a_query_with_no_connection_selected_does_nothing()
    {
        var workspace = new Workspace();

        Assert.Null(workspace.OpenQuery(new QuerySource.BuiltIn("Tables"), "Tables", "select 1"));
        Assert.Equal(-1, workspace.FindQuery(new QuerySource.BuiltIn("Tables")));
    }

    [Fact]
    public void The_entries_list_the_built_in_tabs_first_then_the_saved_queries_in_file_order_then_the_built_in_queries()
    {
        DbxConfig config = DbxConfigFile.Parse(
            "dbx.json",
            """{ "connections": { "alpha": { "provider": "Npgsql", "connectionString": "Host=h;Database=a", "queries": { "Zeta": { "sql": "select 1" }, "Alpha": { "sql": "select 2" } } } } }""");

        IReadOnlyList<QueryListEntry> entries = QueryListRows.Entries(config, config.Find("alpha")!, [BuiltInTabs.TablesAndViews]);

        var builtIns = BuiltInQueries.For(config.Find("alpha")!.ProviderInfo);
        Assert.Equal(["Tables and views", "Zeta", "Alpha"], entries.Take(3).Select(entry => entry.Name));
        Assert.Equal(builtIns.Select(builtIn => builtIn.Name), entries.Skip(3).Select(entry => entry.Name));
        Assert.IsType<TabEntry>(entries[0]);
        Assert.All(entries.Skip(1).Take(2), entry => Assert.False(entry.IsBuiltIn));
        Assert.All(entries.Skip(3), entry => Assert.True(entry.IsBuiltIn));
    }

    [Fact]
    public void A_connection_that_is_not_in_the_config_has_only_its_built_in_entries()
    {
        DbxConfig config = DbxConfigFile.Parse("dbx.json", """{ "connections": { "alpha": { "provider": "Npgsql", "connectionString": "Host=h;Database=a" } } }""");
        var other = ConfigFixtures.Config("gone").Connections[0];

        IReadOnlyList<QueryListEntry> entries = QueryListRows.Entries(config, other, []);

        Assert.Equal(BuiltInQueries.For(other.ProviderInfo).Count, entries.Count);
    }

    [Fact]
    public void The_rows_keep_the_entry_indexes_and_mark_built_in_rows_at_the_right()
    {
        var entries = new List<QueryListEntry>
        {
            new QueryEntry("Users", new QuerySource.Saved("Users"), "select 1", []),
            new QueryEntry("Tables", new QuerySource.BuiltIn("Tables"), "select 2", []),
        };

        IReadOnlyList<QueryListRow> rows = QueryListRows.Rows(entries, string.Empty, 30);

        Assert.Equal(new QueryListRow(0, "Users"), rows[0]);
        Assert.Equal(new QueryListRow(1, "Tables" + new string(' ', 30 - "Tables".Length - "built-in".Length - 1) + " built-in"), rows[1]);
        Assert.Equal(30, rows[1].Label.Length);
    }

    [Fact]
    public void A_built_in_tab_row_has_the_tab_marker_at_the_right_laid_out_as_a_built_in_query_row_is()
    {
        var entries = new List<QueryListEntry>
        {
            new TabEntry("Tables and views", BuiltInTabs.TablesAndViews),
            new QueryEntry("Users", new QuerySource.Saved("Users"), "select 1", []),
        };

        IReadOnlyList<QueryListRow> rows = QueryListRows.Rows(entries, string.Empty, 30);

        Assert.Equal(new QueryListRow(0, "Tables and views" + new string(' ', 30 - "Tables and views".Length - "tab".Length - 1) + " tab"), rows[0]);
        Assert.Equal(new QueryListRow(1, "Users"), rows[1]);
    }

    [Fact]
    public void The_filter_matches_a_substring_of_the_name_ignoring_case_and_keeps_entry_indexes()
    {
        var entries = new List<QueryListEntry>
        {
            new QueryEntry("Users", new QuerySource.Saved("Users"), "select 1", []),
            new QueryEntry("Recent Orders", new QuerySource.Saved("Recent Orders"), "select 2", []),
            new QueryEntry("Order lines", new QuerySource.BuiltIn("Order lines"), "select 3", []),
        };

        IReadOnlyList<QueryListRow> rows = QueryListRows.Rows(entries, "ORDER", 40);

        Assert.Equal([1, 2], rows.Select(row => row.Entry));
        Assert.Empty(QueryListRows.Rows(entries, "nothing", 40));
    }

    [Fact]
    public void The_filter_matches_built_in_tab_entries_by_their_name_too()
    {
        var entries = new List<QueryListEntry>
        {
            new TabEntry("Tables and views", BuiltInTabs.TablesAndViews),
            new QueryEntry("Users", new QuerySource.Saved("Users"), "select 1", []),
        };

        IReadOnlyList<QueryListRow> rows = QueryListRows.Rows(entries, "TABLES", 40);

        Assert.Equal([0], rows.Select(row => row.Entry));
    }

    [Fact]
    public void A_field_starts_with_its_last_remembered_entry_before_its_default()
    {
        var field = new ParameterField("day", new ParameterSpec("day", ParameterType.Date, true, new DateOnly(2026, 1, 2), false));

        Assert.Equal(new ParameterEntry("2026-01-02", false), ParameterPrefill.For(field, null));
        Assert.Equal(new ParameterEntry("2026-05-06", false), ParameterPrefill.For(field, new ParameterEntry("2026-05-06", false)));
    }

    [Fact]
    public void A_field_with_no_default_starts_empty_and_a_null_default_starts_with_NULL_checked_when_nullable()
    {
        var plain = new ParameterField("name", new ParameterSpec("name", ParameterType.Text, false, null, false));
        var nullable = new ParameterField("when", new ParameterSpec("when", ParameterType.Int, true, null, true));
        var notNullable = new ParameterField("when", new ParameterSpec("when", ParameterType.Int, true, null, false));

        Assert.Equal(new ParameterEntry(string.Empty, false), ParameterPrefill.For(plain, null));
        Assert.Equal(new ParameterEntry(string.Empty, true), ParameterPrefill.For(nullable, null));
        Assert.Equal(new ParameterEntry(string.Empty, false), ParameterPrefill.For(notNullable, null));
    }

    [Fact]
    public void A_remembered_NULL_for_a_parameter_that_is_no_longer_nullable_is_an_empty_text()
    {
        var field = new ParameterField("when", new ParameterSpec("when", ParameterType.Int, false, null, false));

        Assert.Equal(new ParameterEntry(string.Empty, false), ParameterPrefill.For(field, new ParameterEntry(string.Empty, true)));
    }

    [Fact]
    public void The_type_names_are_the_spellings_of_the_configuration_file()
    {
        Assert.Equal(["text", "int", "decimal", "bool", "date", "datetime"], Enum.GetValues<ParameterType>().Select(ParameterPrefill.TypeName));
    }
}
