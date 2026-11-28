using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;

namespace Cfgedit.Tests;

/// <summary>
/// The kinds a schema's help allows in YAML and TOML, as the type menus and the add dialog list them: the JSON kinds of the help mapped onto each
/// format (integer and number, the boolean's two kinds, TOML's date-time from a date format, TOML's missing null). Pure.
/// </summary>
public sealed class FormatKindsTests
{
    [Fact]
    public void A_toml_integer_type_allows_only_an_integer()
    {
        var help = new SchemaHelp { Kinds = [JsonValueKind.Number], Types = ["integer"] };

        Assert.Equal(new[] { TomlNewKind.Integer }, FormatKinds.TomlAllowed(help).OrderBy(kind => kind).ToArray());
    }

    [Fact]
    public void A_toml_number_type_allows_only_a_float()
    {
        var help = new SchemaHelp { Kinds = [JsonValueKind.Number], Types = ["number"] };

        Assert.Equal(new[] { TomlNewKind.Float }, FormatKinds.TomlAllowed(help).OrderBy(kind => kind).ToArray());
    }

    [Fact]
    public void A_number_with_no_type_list_allows_an_integer_and_a_float()
    {
        var help = new SchemaHelp { Kinds = [JsonValueKind.Number] };

        Assert.Equal(
            new[] { TomlNewKind.Integer, TomlNewKind.Float }.OrderBy(kind => kind),
            FormatKinds.TomlAllowed(help).OrderBy(kind => kind));
    }

    [Fact]
    public void A_string_with_a_date_format_also_allows_a_toml_date_time()
    {
        var help = new SchemaHelp { Kinds = [JsonValueKind.String], Types = ["string"], Constraints = ["format date-time"] };

        Assert.Equal(
            new[] { TomlNewKind.String, TomlNewKind.DateTime }.OrderBy(kind => kind),
            FormatKinds.TomlAllowed(help).OrderBy(kind => kind));
    }

    [Fact]
    public void A_string_with_another_format_allows_no_toml_date_time()
    {
        var help = new SchemaHelp { Kinds = [JsonValueKind.String], Constraints = ["format email"] };

        Assert.Equal(new[] { TomlNewKind.String }, FormatKinds.TomlAllowed(help).ToArray());
    }

    [Fact]
    public void YAML_allows_null_and_both_booleans_as_their_kinds_and_containers_as_mapping_and_sequence()
    {
        var help = new SchemaHelp { Kinds = [JsonValueKind.True, JsonValueKind.False, JsonValueKind.Null, JsonValueKind.Object, JsonValueKind.Array] };

        Assert.Equal(
            new[] { YamlNewKind.Boolean, YamlNewKind.Null, YamlNewKind.Mapping, YamlNewKind.Sequence }.OrderBy(kind => kind),
            FormatKinds.YamlAllowed(help).OrderBy(kind => kind));
    }

    [Fact]
    public void TOML_has_no_null_kind_so_a_null_only_place_allows_nothing()
    {
        var help = new SchemaHelp { Kinds = [JsonValueKind.Null] };

        Assert.Empty(FormatKinds.TomlAllowed(help));
        Assert.Equal(new[] { YamlNewKind.Null }, FormatKinds.YamlAllowed(help).ToArray());
    }
}
