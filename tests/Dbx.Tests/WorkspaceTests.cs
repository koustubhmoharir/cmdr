using Dbx.Core.Config;
using Dbx.Tui;

namespace Dbx.Tests;

/// <summary>
/// The workspace model: opening connections and their titles, the query numbering, closing with the selection that follows, the wrapping
/// selection, and the modified tabs. No view is involved.
/// </summary>
public sealed class WorkspaceTests
{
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
        Assert.Equal(0, tab.SelectedQuery);
        Assert.Equal(string.Empty, query.Text);
        Assert.Null(query.SavedText);
        Assert.False(query.IsModified);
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

        workspace.SelectQuery(0);
        QueryTab inserted = workspace.NewQuery()!;

        Assert.Equal(["Query 1", "Query 3", "Query 2"], Titles(workspace));
        Assert.Equal("Query 3", inserted.Title);
        Assert.Same(inserted, workspace.SelectedQueryTab);
        Assert.Equal(1, workspace.SelectedConnectionTab!.SelectedQuery);
    }

    [Fact]
    public void A_query_number_is_reused_when_its_tab_is_closed()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.NewQuery();
        workspace.NewQuery();
        workspace.SelectQuery(0);
        workspace.CloseQuery();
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
        workspace.SelectQuery(1);

        workspace.CloseQuery();

        Assert.Equal(["Query 1", "Query 3"], Titles(workspace));
        Assert.Equal("Query 3", workspace.SelectedQueryTab!.Title);

        workspace.CloseQuery();
        Assert.Equal(["Query 1"], Titles(workspace));
        Assert.Equal("Query 1", workspace.SelectedQueryTab!.Title);
    }

    [Fact]
    public void Closing_the_last_query_leaves_the_connection_with_no_query_selected()
    {
        var workspace = new Workspace();
        ConnectionTab connection = workspace.OpenConnection(Spec("alpha"));

        workspace.CloseQuery();

        Assert.Empty(connection.QueryTabs);
        Assert.Equal(-1, connection.SelectedQuery);
        Assert.Null(workspace.SelectedQueryTab);
        Assert.Same(connection, workspace.SelectedConnectionTab);
    }

    [Fact]
    public void Closing_a_query_when_none_is_selected_does_nothing()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.CloseQuery();

        workspace.CloseQuery();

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
        workspace.SelectQuery(0);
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

        Assert.Throws<ArgumentOutOfRangeException>(() => workspace.SelectQuery(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => workspace.SelectQuery(-1));
        Assert.Equal(0, workspace.SelectedConnectionTab!.SelectedQuery);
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
        workspace.SelectQuery(2);

        workspace.NextQuery();
        Assert.Equal("Query 1", workspace.SelectedQueryTab!.Title);

        workspace.PreviousQuery();
        Assert.Equal("Query 3", workspace.SelectedQueryTab!.Title);

        workspace.PreviousQuery();
        Assert.Equal("Query 2", workspace.SelectedQueryTab!.Title);
    }

    [Fact]
    public void Moving_the_selection_with_nothing_open_does_nothing()
    {
        var workspace = new Workspace();

        workspace.NextConnection();
        workspace.PreviousConnection();
        workspace.NextQuery();
        workspace.PreviousQuery();

        Assert.Equal(-1, workspace.SelectedConnection);
        Assert.Null(workspace.SelectedQueryTab);
    }

    [Fact]
    public void Moving_between_queries_of_a_connection_with_none_open_does_nothing()
    {
        var workspace = new Workspace();
        workspace.OpenConnection(Spec("alpha"));
        workspace.CloseQuery();

        workspace.NextQuery();
        workspace.PreviousQuery();

        Assert.Null(workspace.SelectedQueryTab);
        Assert.Equal(-1, workspace.SelectedConnectionTab!.SelectedQuery);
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
        workspace.SelectQuery(0);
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
