using System.Text.Json;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;
using Xunit;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The text a document names its schema by (<see cref="SchemaReferences.ReferenceFor"/>) and the edit that writes it as the top-level
/// <c>$schema</c> (<see cref="SchemaReference.Write"/>). The texts are written out here.
/// </summary>
public sealed class SchemaReferenceWriteTests
{
    private static readonly IConfigFormat StrictJson = Formats.FromName("json")!;

    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "cfgedit-reference-write");

    private static string Document => Path.Combine(Folder, "app", "config.json");

    [Fact]
    public void A_schema_in_a_subfolder_is_written_as_a_relative_path_with_forward_slashes()
    {
        string schema = Path.Combine(Folder, "app", "schemas", "app.schema.json");

        Assert.Equal("schemas/app.schema.json", SchemaReferences.ReferenceFor(schema, Document));
    }

    [Fact]
    public void A_schema_in_the_same_folder_is_written_as_its_file_name_without_a_dot_slash()
    {
        string schema = Path.Combine(Folder, "app", "app.schema.json");

        Assert.Equal("app.schema.json", SchemaReferences.ReferenceFor(schema, Document));
    }

    [Fact]
    public void A_schema_in_a_parent_folder_is_written_with_dot_dot()
    {
        string schema = Path.Combine(Folder, "shared.schema.json");

        Assert.Equal("../shared.schema.json", SchemaReferences.ReferenceFor(schema, Document));
    }

    [Fact]
    public void A_uri_is_written_as_its_absolute_uri()
    {
        Assert.Equal(
            "https://example.test/schemas/app.schema.json",
            SchemaReferences.ReferenceFor("https://example.test/schemas/app.schema.json", Document));
    }

    [Fact]
    public void A_reference_that_is_not_a_usable_uri_or_path_is_an_error()
    {
        CfgeditException ex = Assert.Throws<CfgeditException>(() => SchemaReferences.ReferenceFor("http://", Document));

        Assert.Contains("http://", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Writing_the_reference_inserts_schema_as_the_first_member_of_the_root()
    {
        ConfigDocument document = ModelTestSupport.Parse("{\n  \"name\": \"web\"\n}", StrictJson);

        EditOp? op = SchemaReference.Write(document, "schemas/app.schema.json");
        string text = document.Apply(op!).Document.Source.Text;

        Assert.Equal("{\n  \"$schema\": \"schemas/app.schema.json\",\n  \"name\": \"web\"\n}", text);
    }

    [Fact]
    public void Writing_the_reference_replaces_an_existing_top_level_schema_value_in_place()
    {
        ConfigDocument document = ModelTestSupport.Parse("{\n  \"$schema\": \"old.json\",\n  \"name\": \"web\"\n}", StrictJson);

        EditOp? op = SchemaReference.Write(document, "new.schema.json");
        string text = document.Apply(op!).Document.Source.Text;

        Assert.Equal("{\n  \"$schema\": \"new.schema.json\",\n  \"name\": \"web\"\n}", text);
    }

    [Fact]
    public void Writing_the_reference_into_an_empty_object_gives_the_one_member()
    {
        ConfigDocument document = ModelTestSupport.Parse("{}", StrictJson);

        EditOp? op = SchemaReference.Write(document, "a.json");
        string text = document.Apply(op!).Document.Source.Text;

        Assert.Equal("{\"$schema\": \"a.json\"}", text);
    }

    [Fact]
    public void A_root_that_is_not_an_object_takes_no_reference()
    {
        ConfigDocument document = ModelTestSupport.Parse("[1, 2]", StrictJson);

        Assert.Null(SchemaReference.Write(document, "a.json"));
    }

    // ----- YAML: a modeline, as the first line -----

    [Theory]
    [InlineData("name: web\n", "# yaml-language-server: $schema=app.json\nname: web\n")]
    [InlineData("# yaml-language-server: $schema=old.json\nname: web\n", "# yaml-language-server: $schema=app.json\nname: web\n")]
    [InlineData("# my config\nname: web\n", "# yaml-language-server: $schema=app.json\n# my config\nname: web\n")]
    [InlineData("", "# yaml-language-server: $schema=app.json\n")]
    [InlineData("name: web\r\n", "# yaml-language-server: $schema=app.json\r\nname: web\r\n")]
    [InlineData("%YAML 1.2\n---\nname: web\n", "%YAML 1.2\n---\n# yaml-language-server: $schema=app.json\nname: web\n")]
    [InlineData("---\nname: web\n", "---\n# yaml-language-server: $schema=app.json\nname: web\n")]
    public void Writing_a_yaml_reference_puts_a_modeline_first_or_replaces_the_one_there(string text, string expected)
    {
        ConfigDocument document = ModelTestSupport.Parse(text, EditTestSupport.Yaml);

        EditOp? op = SchemaReference.Write(document, "app.json");
        string written = document.Apply(op!).Document.Source.Text;

        Assert.Equal(expected, written);
    }

    [Fact]
    public void A_yaml_scalar_root_takes_no_modeline_because_there_is_no_collection_to_hold_it()
    {
        Assert.Null(SchemaReference.Write(ModelTestSupport.Parse("hello\n", EditTestSupport.Yaml), "app.json"));
    }

    [Fact]
    public void A_yaml_modeline_in_the_middle_of_the_file_has_its_text_replaced_where_it_is()
    {
        ConfigDocument document = ModelTestSupport.Parse("name: web\n# yaml-language-server: $schema=old.json\nport: 1\n", EditTestSupport.Yaml);

        EditOp? op = SchemaReference.Write(document, "new.json");
        string written = document.Apply(op!).Document.Source.Text;

        Assert.Equal("name: web\n# yaml-language-server: $schema=new.json\nport: 1\n", written);
    }

    // ----- TOML: a #:schema line, as the first line -----

    [Theory]
    [InlineData("name = \"web\"\n", "#:schema app.json\nname = \"web\"\n")]
    [InlineData("#:schema old.json\nname = \"web\"\n", "#:schema app.json\nname = \"web\"\n")]
    [InlineData("# hello\nname = \"web\"\n", "#:schema app.json\n# hello\nname = \"web\"\n")]
    [InlineData("", "#:schema app.json\n")]
    [InlineData("name = \"web\"\r\n", "#:schema app.json\r\nname = \"web\"\r\n")]
    [InlineData("[server]\nport = 1\n", "#:schema app.json\n[server]\nport = 1\n")]
    [InlineData("\"$schema\" = \"old.json\"\nname = \"web\"\n", "#:schema app.json\n\"$schema\" = \"old.json\"\nname = \"web\"\n")]
    public void Writing_a_toml_reference_puts_a_schema_line_first_or_replaces_the_one_there(string text, string expected)
    {
        ConfigDocument document = ModelTestSupport.Parse(text, EditTestSupport.Toml);

        EditOp? op = SchemaReference.Write(document, "app.json");
        string written = document.Apply(op!).Document.Source.Text;

        Assert.Equal(expected, written);
    }
}
