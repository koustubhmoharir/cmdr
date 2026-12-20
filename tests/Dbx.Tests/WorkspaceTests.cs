using Dbx.Core.Config;
using Dbx.Core.Catalog;
using Dbx.Tui;

namespace Dbx.Tests;

/// <summary>
/// The workspace model: opening connections and their titles, the query numbering, closing with the selection that follows, the wrapping
/// selection, and the modified tabs. No view is involved.
/// </summary>
public sealed class WorkspaceTests
{
    [Fact]
    public void Drafts_open_independently_update_title_and_close()
    {
        var workspace = new Workspace();
        Assert.Null(workspace.OpenDraft(new TableDraft("", "", [])));
        var connection = workspace.OpenConnection(Spec("alpha"));
        var first = workspace.OpenDraft(new TableDraft("", "", []))!;
        var second = workspace.OpenDraft(new TableDraft("", "items", []))!;
        Assert.NotSame(first, second);
        Assert.Same(second, workspace.SelectedTab);
        Assert.False(first.IsModified);
        Assert.True(second.IsModified);
        first.Update(new TableDraft("", "customers", []), true);
        Assert.Equal("customers", first.Title);
        Assert.True(first.IsModified);
        workspace.CloseTab();
        Assert.DoesNotContain(second, connection.Tabs);
        Assert.Same(first, workspace.SelectedTab);
    }

    [Fact]
    public void A_new_workspace_has_no_connection_and_no_query_selected()
    {
        var workspace = new Workspace();

        Assert.Empty(workspace.ConnectionTabs);
        Assert.Equal(-1, workspace.SelectedConnection);
        Assert.Null(workspace.SelectedConnectionTab);
        Assert.Null(workspace.SelectedQueryTab);
        Assert.Empty(workspace.ModifiedQueries);
    }

    [Fact]
    public void Opening_a_connection_adds_one_query_tab_titled_Query_1_and_selects_both()
    {
        var workspace = new Workspace();

        ConnectionTab tab = workspace.OpenConnection(Spec("alpha"));

        Assert.Equal("alpha", tab.Title);
        Assert.Equal("alpha", tab.Spec.Name);
        Assert.Equal(0, workspace.SelectedConnection);
        Assert.Same(tab, workspace.SelectedConnectionTab);
        QueryTab query = Assert.Single(tab.QueryTabs);
        Assert.Equal("Query 1", query.Title);
        Assert.Same(query, workspace.SelectedQueryTab);
        Assert.Equal(0, tab.SelectedIndex);
        Assert.Equal(string.Empty, query.Text);
        Assert.Null(query.SavedText);
        Assert.False(query.IsModified);
    }

    [Fact]
    public void Opening_a_connection_with_a_built_in_kind_adds_only_that_built_in_tab_and_selects_it()
    {
        var workspace = new Workspace();

        ConnectionTab tab = workspace.OpenConnection(Spec("alpha"), BuiltInTabs.TablesAndViews);

        BuiltInTab built = Assert.IsType<BuiltInTab>(Assert.Single(tab.Tabs));
        Assert.Equal(BuiltInTabs.TablesAndViews, built.Kind);
        Assert.Equal("Tables and views", built.Title);
        Assert.Empty(tab.QueryTabs);
        Assert.Same(built, workspace.SelectedBuiltInTab);
        Assert.Null(workspace.SelectedQueryTab);
        Assert.Equal(0, tab.SelectedIndex);
        Assert.Equal(0, workspace.SelectedConnection);
    }

    [Fact]
    public void Opening_a_connection_without_a_built_in_kind_adds_query_1_and_no_built_in_tab()
    {
        var workspace = new Workspace();

        ConnectionTab tab = workspace.OpenConnection(Spec("alpha"), null);

        Assert.Equal("Query 1", Assert.IsType<QueryTab>(Assert.Single(tab.Tabs)).Title);
    }

    [Fact]
    public void Connections_open_after_the_last_one_and_the_new_one_is_selected()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));

        workspace.OpenConnection(Spec("beta"));

        Assert.Equal(["alpha", "beta"], workspace.ConnectionTabs.Select(tab => tab.Title));
        Assert.Equal(1, workspace.SelectedConnection);
        Assert.Equal("beta", workspace.SelectedConnectionTab!.Title);
    }

    [Fact]
    public void Opening_the_same_connection_again_titles_the_tabs_with_numbers_from_2()
    {
        var workspace = new Workspace();

        workspace.OpenConnection(Spec("alpha"));
        workspace.OpenConnection(Spec("alpha"));
        workspace.OpenConnection(Spec("alpha"));

        Assert.Equal(["alpha", "alpha (2)", "alpha (3)"], workspace.ConnectionTabs.Select(tab => tab.Title));
    }

    [Fact]
    public void A_closed_connection_name_is_used_again_for_the_next_open_when_no_tab_has_it()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.OpenConnection(Spec("alpha"));
        workspace.SelectConnection(0);
        workspace.CloseConnection();

        ConnectionTab reopened = workspace.OpenConnection(Spec("alpha"));

        Assert.Equal("alpha (2)", workspace.ConnectionTabs[0].Title);
        Assert.Equal("alpha", reopened.Title);
    }

    [Fact]
    public void A_new_query_is_named_Query_1_after_the_smallest_free_number_and_goes_after_the_selected_query()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));

        QueryTab second = workspace.NewQuery()!;
        Assert.Equal("Query 2", second.Title);
        Assert.Equal(["Query 1", "Query 2"], Titles(workspace));
        Assert.Same(second, workspace.SelectedQueryTab);

        workspace.SelectTab(0);
        QueryTab inserted = workspace.NewQuery()!;

        Assert.Equal(["Query 1", "Query 3", "Query 2"], Titles(workspace));
        Assert.Equal("Query 3", inserted.Title);
        Assert.Same(inserted, workspace.SelectedQueryTab);
        Assert.Equal(1, workspace.SelectedConnectionTab!.SelectedIndex);
    }

    [Fact]
    public void A_query_number_is_reused_when_its_tab_is_closed()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.NewQuery();
        workspace.NewQuery();
        workspace.SelectTab(0);
        workspace.CloseTab();
        Assert.Equal(["Query 2", "Query 3"], Titles(workspace));

        QueryTab query = workspace.NewQuery()!;

        // Query 1 is free again, so the new tab takes it, after the selected Query 2.
        Assert.Equal("Query 1", query.Title);
        Assert.Equal(["Query 2", "Query 1", "Query 3"], Titles(workspace));
    }

    [Fact]
    public void Query_numbers_are_per_connection()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.NewQuery();
        workspace.OpenConnection(Spec("beta"));

        QueryTab first = workspace.NewQuery()!;

        Assert.Equal("Query 2", first.Title);
        Assert.Equal(["Query 1", "Query 2"], Titles(workspace));
        Assert.Equal(["Query 1", "Query 2"], Titles(workspace, 0));
    }

    [Fact]
    public void New_query_with_no_connection_selected_does_nothing()
    {
        var workspace = new Workspace();

        Assert.Null(workspace.NewQuery());
        Assert.Empty(workspace.ConnectionTabs);
    }

    [Fact]
    public void Closing_a_query_selects_the_tab_to_its_right_and_otherwise_the_one_to_its_left()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.NewQuery();
        workspace.NewQuery();
        workspace.SelectTab(1);

        workspace.CloseTab();

        Assert.Equal(["Query 1", "Query 3"], Titles(workspace));
        Assert.Equal("Query 3", workspace.SelectedQueryTab!.Title);

        workspace.CloseTab();
        Assert.Equal(["Query 1"], Titles(workspace));
        Assert.Equal("Query 1", workspace.SelectedQueryTab!.Title);
    }

    [Fact]
    public void Closing_the_last_query_leaves_the_connection_with_no_query_selected()
    {
        var workspace = new Workspace();
        ConnectionTab connection = workspace.OpenConnection(Spec("alpha"));

        workspace.CloseTab();

        Assert.Empty(connection.QueryTabs);
        Assert.Equal(-1, connection.SelectedIndex);
        Assert.Null(workspace.SelectedQueryTab);
        Assert.Same(connection, workspace.SelectedConnectionTab);
    }

    [Fact]
    public void Closing_a_query_when_none_is_selected_does_nothing()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.CloseTab();

        workspace.CloseTab();

        Assert.Empty(workspace.SelectedConnectionTab!.QueryTabs);
    }

    [Fact]
    public void Closing_a_connection_selects_the_tab_to_its_right_and_otherwise_the_one_to_its_left()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.OpenConnection(Spec("beta"));
        workspace.OpenConnection(Spec("gamma"));
        workspace.SelectConnection(1);

        workspace.CloseConnection();

        Assert.Equal(["alpha", "gamma"], workspace.ConnectionTabs.Select(tab => tab.Title));
        Assert.Equal("gamma", workspace.SelectedConnectionTab!.Title);
        Assert.Equal(1, workspace.SelectedConnection);

        workspace.CloseConnection();
        Assert.Equal("alpha", workspace.SelectedConnectionTab!.Title);
        Assert.Equal(0, workspace.SelectedConnection);
    }

    [Fact]
    public void Closing_the_last_connection_selects_nothing_and_closing_again_does_nothing()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));

        workspace.CloseConnection();
        workspace.CloseConnection();

        Assert.Empty(workspace.ConnectionTabs);
        Assert.Equal(-1, workspace.SelectedConnection);
        Assert.Null(workspace.SelectedQueryTab);
    }

    [Fact]
    public void Closing_a_connection_removes_its_query_tabs_from_the_modified_list()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.SelectedQueryTab!.Text = "select 1";
        workspace.OpenConnection(Spec("beta"));
        workspace.SelectedQueryTab!.Text = "select 2";
        Assert.Equal(2, workspace.ModifiedQueries.Count);

        workspace.SelectConnection(1);
        workspace.CloseConnection();

        QueryTab only = Assert.Single(workspace.ModifiedQueries);
        Assert.Equal("select 1", only.Text);
    }

    [Fact]
    public void Selecting_a_connection_keeps_the_query_selection_of_each_connection()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.NewQuery();
        workspace.NewQuery();
        workspace.SelectTab(0);
        workspace.OpenConnection(Spec("beta"));
        workspace.NewQuery();

        workspace.SelectConnection(0);

        Assert.Equal("Query 1", workspace.SelectedQueryTab!.Title);
        workspace.SelectConnection(1);
        Assert.Equal("Query 2", workspace.SelectedQueryTab!.Title);
    }

    [Fact]
    public void Selecting_a_connection_out_of_range_is_refused()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));

        Assert.Throws<ArgumentOutOfRangeException>(() => workspace.SelectConnection(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => workspace.SelectConnection(-1));
        Assert.Equal(0, workspace.SelectedConnection);
    }

    [Fact]
    public void Selecting_a_query_out_of_range_is_refused()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));

        Assert.Throws<ArgumentOutOfRangeException>(() => workspace.SelectTab(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => workspace.SelectTab(-1));
        Assert.Equal(0, workspace.SelectedConnectionTab!.SelectedIndex);
    }

    [Fact]
    public void Next_and_previous_connection_wrap_around()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.OpenConnection(Spec("beta"));
        workspace.OpenConnection(Spec("gamma"));
        workspace.SelectConnection(0);

        workspace.PreviousConnection();
        Assert.Equal("gamma", workspace.SelectedConnectionTab!.Title);

        workspace.NextConnection();
        Assert.Equal("alpha", workspace.SelectedConnectionTab!.Title);

        workspace.NextConnection();
        workspace.NextConnection();
        Assert.Equal("gamma", workspace.SelectedConnectionTab!.Title);
    }

    [Fact]
    public void Next_and_previous_query_wrap_around_within_the_selected_connection()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.NewQuery();
        workspace.NewQuery();
        workspace.SelectTab(2);

        workspace.NextTab();
        Assert.Equal("Query 1", workspace.SelectedQueryTab!.Title);

        workspace.PreviousTab();
        Assert.Equal("Query 3", workspace.SelectedQueryTab!.Title);

        workspace.PreviousTab();
        Assert.Equal("Query 2", workspace.SelectedQueryTab!.Title);
    }

    [Fact]
    public void Moving_the_selection_with_nothing_open_does_nothing()
    {
        var workspace = new Workspace();

        workspace.NextConnection();
        workspace.PreviousConnection();
        workspace.NextTab();
        workspace.PreviousTab();

        Assert.Equal(-1, workspace.SelectedConnection);
        Assert.Null(workspace.SelectedQueryTab);
    }

    [Fact]
    public void Moving_between_queries_of_a_connection_with_none_open_does_nothing()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.CloseTab();

        workspace.NextTab();
        workspace.PreviousTab();

        Assert.Null(workspace.SelectedQueryTab);
        Assert.Equal(-1, workspace.SelectedConnectionTab!.SelectedIndex);
    }

    [Fact]
    public void A_query_is_modified_when_its_text_is_not_empty_and_it_was_never_saved()
    {
        var query = new QueryTab("Query 1", string.Empty, null, null);
        Assert.False(query.IsModified);

        query.Text = " ";

        Assert.True(query.IsModified);
    }

    [Fact]
    public void Opening_text_adds_an_unmodified_query_after_the_selected_tab_and_selects_it()
    {
        var workspace = new Workspace();
        ConnectionTab connection = workspace.OpenConnection(Spec("alpha"));
        workspace.NewQuery();
        workspace.SelectTab(0);

        QueryTab opened = workspace.OpenText("select customers", "select 1")!;

        Assert.Equal(["Query 1", "select customers", "Query 2"], Titles(workspace));
        Assert.Same(opened, workspace.SelectedQueryTab);
        Assert.Equal(1, connection.SelectedIndex);
        Assert.Equal("select 1", opened.Text);
        Assert.Null(opened.Source);
        Assert.False(opened.IsModified);
        Assert.Empty(workspace.ModifiedQueries);
    }

    [Fact]
    public void Editing_opened_text_makes_its_query_modified()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        QueryTab opened = workspace.OpenText("delete customers", "delete from customers")!;

        opened.Text = "delete from customers where id = 1";

        Assert.True(opened.IsModified);
        Assert.Same(opened, Assert.Single(workspace.ModifiedQueries));
    }

    [Fact]
    public void Opening_text_with_no_connection_selected_returns_null_and_opens_nothing()
    {
        var workspace = new Workspace();

        Assert.Null(workspace.OpenText("select customers", "select 1"));
        Assert.Null(workspace.SelectedTab);
    }

    [Fact]
    public void A_new_query_with_text_typed_into_it_is_modified_as_before()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        QueryTab query = workspace.NewQuery()!;

        query.Text = "select 1";

        Assert.Null(query.SavedText);
        Assert.True(query.IsModified);
    }

    [Fact]
    public void A_saved_query_is_modified_when_its_text_differs_from_the_saved_text()
    {
        var query = new QueryTab("Users", "select 1", new QuerySource.Saved("Users"), "select 1");
        Assert.False(query.IsModified);

        query.Text = "select 2";
        Assert.True(query.IsModified);

        query.Text = "select 1";
        Assert.False(query.IsModified);

        query.Text = string.Empty;
        Assert.True(query.IsModified);
    }

    [Fact]
    public void Modified_queries_are_listed_across_connections_in_tab_order()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.NewQuery();
        workspace.SelectedQueryTab!.Text = "b";
        workspace.SelectTab(0);
        workspace.SelectedQueryTab!.Text = "a";
        workspace.OpenConnection(Spec("beta"));
        workspace.SelectedQueryTab!.Text = "c";

        Assert.Equal(["a", "b", "c"], workspace.ModifiedQueries.Select(query => query.Text));
    }

    [Fact]
    public void Opening_a_connection_with_no_spec_is_refused()
    {
        var workspace = new Workspace();

        Assert.Throws<ArgumentNullException>(() => workspace.OpenConnection(null!));
    }

    [Fact]
    public void Opening_a_built_in_tab_inserts_it_after_the_selected_tab_and_selects_it()
    {
        var workspace = new Workspace();
        ConnectionTab connection = workspace.OpenConnection(Spec("alpha"));
        workspace.NewQuery();
        workspace.SelectTab(0);

        BuiltInTab? tab = workspace.OpenBuiltInTab(BuiltInTabs.TablesAndViews);

        Assert.NotNull(tab);
        Assert.Equal(["Query 1", "Tables and views", "Query 2"], connection.Tabs.Select(item => item.Title));
        Assert.Same(tab, workspace.SelectedBuiltInTab);
        Assert.Same(tab, workspace.SelectedTab);
        Assert.Equal(1, connection.SelectedIndex);
        Assert.Equal(BuiltInTabs.TablesAndViews, tab!.Kind);
        Assert.False(tab.IsModified);
    }

    [Fact]
    public void Opening_a_built_in_tab_that_is_open_selects_its_tab_and_adds_no_tab()
    {
        var workspace = new Workspace();
        ConnectionTab connection = workspace.OpenConnection(Spec("alpha"));
        BuiltInTab first = workspace.OpenBuiltInTab(BuiltInTabs.TablesAndViews)!;
        workspace.SelectTab(0);

        BuiltInTab? again = workspace.OpenBuiltInTab(BuiltInTabs.TablesAndViews);

        Assert.Same(first, again);
        Assert.Equal(2, connection.Tabs.Count);
        Assert.Same(first, workspace.SelectedTab);
    }

    [Fact]
    public void Find_built_in_tab_gives_the_index_of_its_kind_or_minus_one_when_it_is_not_open()
    {
        var workspace = new Workspace();
        var other = new BuiltInTabKind("other", "Other");
        workspace.OpenConnection(Spec("alpha"));
        workspace.NewQuery();
        Assert.Equal(-1, workspace.FindBuiltInTab(BuiltInTabs.TablesAndViews));

        workspace.OpenBuiltInTab(BuiltInTabs.TablesAndViews);

        Assert.Equal(2, workspace.FindBuiltInTab(BuiltInTabs.TablesAndViews));
        Assert.Equal(-1, workspace.FindBuiltInTab(other));
        Assert.Equal(-1, new Workspace().FindBuiltInTab(BuiltInTabs.TablesAndViews));
    }

    [Fact]
    public void Opening_a_built_in_tab_with_no_connection_selected_returns_null_and_opens_nothing()
    {
        var workspace = new Workspace();

        Assert.Null(workspace.OpenBuiltInTab(BuiltInTabs.TablesAndViews));
        Assert.Empty(workspace.ConnectionTabs);
    }

    [Fact]
    public void New_query_numbering_looks_only_at_query_tabs()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.OpenBuiltInTab(BuiltInTabs.TablesAndViews);
        workspace.SelectTab(0);

        QueryTab second = workspace.NewQuery()!;

        Assert.Equal("Query 2", second.Title);
        Assert.Equal(["Query 1", "Query 2", "Tables and views"], workspace.SelectedConnectionTab!.Tabs.Select(tab => tab.Title));
        Assert.Equal(["Query 1", "Query 2"], Titles(workspace));
    }

    [Fact]
    public void With_a_built_in_tab_selected_there_is_no_selected_query_tab_and_with_a_query_tab_selected_there_is_no_built_in_tab()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        BuiltInTab tab = workspace.OpenBuiltInTab(BuiltInTabs.TablesAndViews)!;

        Assert.Null(workspace.SelectedQueryTab);
        Assert.Same(tab, workspace.SelectedBuiltInTab);

        workspace.SelectTab(0);

        Assert.NotNull(workspace.SelectedQueryTab);
        Assert.Null(workspace.SelectedBuiltInTab);
    }

    [Fact]
    public void Next_previous_select_and_close_move_over_the_query_and_built_in_tabs_together()
    {
        var workspace = new Workspace();
        ConnectionTab connection = workspace.OpenConnection(Spec("alpha"));
        workspace.OpenBuiltInTab(BuiltInTabs.TablesAndViews);
        workspace.NewQuery();

        workspace.NextTab();
        Assert.Equal("Query 1", workspace.SelectedTab!.Title);

        workspace.PreviousTab();
        Assert.Equal("Query 2", workspace.SelectedTab!.Title);

        workspace.PreviousTab();
        Assert.NotNull(workspace.SelectedBuiltInTab);

        workspace.SelectTab(0);
        Assert.Throws<ArgumentOutOfRangeException>(() => workspace.SelectTab(3));

        workspace.SelectTab(1);
        workspace.CloseTab();
        Assert.Equal(["Query 1", "Query 2"], connection.Tabs.Select(tab => tab.Title));
        Assert.Equal("Query 2", workspace.SelectedTab!.Title);
    }

    [Fact]
    public void Modified_queries_never_include_a_built_in_tab()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.OpenBuiltInTab(BuiltInTabs.TablesAndViews);
        workspace.SelectTab(0);
        workspace.SelectedQueryTab!.Text = "select 1";

        QueryTab only = Assert.Single(workspace.ModifiedQueries);
        Assert.Same(workspace.SelectedQueryTab, only);
    }

    /// <summary>The titles of the query tabs of the selected connection, or of the connection at the index.</summary>
    private static List<string> Titles(Workspace workspace, int? connection = null)
    {
        ConnectionTab tab = connection is int index ? workspace.ConnectionTabs[index] : workspace.SelectedConnectionTab!;
        return tab.QueryTabs.Select(query => query.Title).ToList();
    }

    /// <summary>A connection with the given name, as the configuration file gives it.</summary>
    internal static ConnectionSpec Spec(string name) => ConfigFixtures.Config(name).Connections[0];
}

/// <summary>Configurations for the tests, parsed from text. Nothing is read from or written to the disk.</summary>
internal static class ConfigFixtures
{
    /// <summary>A configuration with one Npgsql connection for each name, in order, for a path that is not read.</summary>
    /// <param name="names">The connection names.</param>
    public static DbxConfig Config(params string[] names) => At(Path.Combine(Path.GetTempPath(), "dbx-tests", "dbx.json"), names);

    /// <summary>The configuration of <see cref="Config"/> for the given path. The text is parsed; the file is not read.</summary>
    /// <param name="path">The path the configuration names.</param>
    /// <param name="names">The connection names.</param>
    public static DbxConfig At(string path, params string[] names)
    {
        string connections = string.Join(",", names.Select(name =>
            $"\"{name}\": {{ \"provider\": \"Npgsql\", \"connectionString\": \"Host=postgres;Database={name}\" }}"));
        return DbxConfigFile.Parse(path, "{ \"connections\": { " + connections + " } }");
    }
}
