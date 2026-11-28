using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Shared.Tui;

namespace Cfgedit.Tests;

/// <summary>
/// The schema picker's rows as data: their order, their texts (Automatic with what it would pick and why, catalog rows cut by display width), the
/// file's current pick added when it is not listed, and the row the list starts on.
/// </summary>
public sealed class SchemaPickRowsTests
{
    private static SchemaChoice FromReference(string name) => new(new Uri("file:///cfg/" + name + ".schema.json"), SchemaOrigin.File, name, null);

    private static CatalogEntry Entry(string name, string? description, string url) => new(name, description, [], new Uri(url), null);

    private static SchemaPick? PickOf(string document, string? schema) => new(document, schema);

    [Fact]
    public void The_rows_are_automatic_none_choose_file_the_catalog_then_the_recent_schemas_and_url()
    {
        PickList list = SchemaPickRows.Build(
            FromReference("app"),
            null,
            [Entry("App config", "Settings of the app", "file:///cfg/app.schema.json")],
            ["https://example.test/recent.json"],
            80);

        Assert.Equal(
            new[]
            {
                "Automatic — app (from $schema)",
                "None",
                "Choose file…",
                "App config — Settings of the app",
                "https://example.test/recent.json",
                "URL…",
            },
            list.Rows.Select(row => row.Text));
        Assert.Equal(0, list.Initial);
        Assert.Equal(PickKind.Catalog, list.Rows[3].Kind);
        Assert.Equal("/cfg/app.schema.json", list.Rows[3].Schema);
    }

    [Fact]
    public void Automatic_from_a_catalog_names_the_catalog_and_with_no_schema_says_none_found()
    {
        var catalogChoice = new SchemaChoice(new Uri("file:///cfg/x.schema.json"), SchemaOrigin.Catalog, "Other", null);

        Assert.Equal(
            "Automatic — Other (catalog Other)",
            SchemaPickRows.Build(catalogChoice, null, [], [], 80).Rows[0].Text);
        Assert.Equal(
            "Automatic — (none found)",
            SchemaPickRows.Build(new SchemaChoice(null, SchemaOrigin.None, null, null), null, [], [], 80).Rows[0].Text);
    }

    [Fact]
    public void A_pick_of_none_starts_the_list_on_the_None_row()
    {
        PickList list = SchemaPickRows.Build(
            new SchemaChoice(null, SchemaOrigin.None, null, null),
            PickOf("/cfg/app.json", null),
            [],
            [],
            80);

        Assert.Equal("None", list.Rows[list.Initial].Text);
    }

    [Fact]
    public void A_pick_that_is_not_listed_gets_a_current_row_and_the_list_starts_on_it()
    {
        PickList list = SchemaPickRows.Build(
            new SchemaChoice(null, SchemaOrigin.None, null, null),
            PickOf("/cfg/app.json", "/cfg/hand-edited.schema.json"),
            [],
            ["/cfg/other.schema.json"],
            80);

        PickRow current = list.Rows[list.Initial];
        Assert.Equal("Current: /cfg/hand-edited.schema.json", current.Text);
        Assert.Equal("/cfg/hand-edited.schema.json", current.Schema);
        Assert.Equal(PickKind.Recent, current.Kind);
    }

    [Fact]
    public void A_listed_pick_starts_the_list_on_its_own_row_and_adds_no_current_row()
    {
        PickList list = SchemaPickRows.Build(
            new SchemaChoice(null, SchemaOrigin.None, null, null),
            PickOf("/cfg/app.json", "/cfg/other.schema.json"),
            [],
            ["/cfg/other.schema.json"],
            80);

        Assert.DoesNotContain(list.Rows, row => row.Text.StartsWith("Current:", StringComparison.Ordinal));
        Assert.Equal("/cfg/other.schema.json", list.Rows[list.Initial].Schema);
    }

    [Fact]
    public void A_catalog_row_is_cut_to_the_width_by_display_width_with_an_ellipsis()
    {
        PickList list = SchemaPickRows.Build(
            FromReference("app"),
            null,
            [Entry("App config", "Settings of the app", "file:///cfg/app.schema.json")],
            [],
            20);

        string row = list.Rows[3].Text;
        Assert.Equal("App config — Settin…", row);
        Assert.Equal(20, TextWidth.Columns(row));
    }

    [Fact]
    public void A_catalog_entry_with_no_description_shows_its_name_only()
    {
        PickList list = SchemaPickRows.Build(
            FromReference("app"),
            null,
            [Entry("Plain", null, "file:///cfg/plain.schema.json")],
            [],
            80);

        Assert.Equal("Plain", list.Rows[3].Text);
    }

    [Fact]
    public void A_file_schema_is_stored_as_its_full_path_and_a_uri_as_its_text()
    {
        Assert.Equal("/cfg/app.schema.json", SchemaPickRows.StoredText(new Uri("file:///cfg/app.schema.json")));
        Assert.Equal("https://example.test/s.json", SchemaPickRows.StoredText(new Uri("https://example.test/s.json")));
    }
}
