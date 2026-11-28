using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The TOML instance view: the merged tables (headers, dotted keys, implicit tables, inline tables), arrays of tables, exact integers and floats
/// (every spelling TOML 1.0 has), date-times as strings in their written form, booleans, and comments left out. Every expected value is written
/// out by hand from the TOML 1.0 text.
/// </summary>
public sealed class InstanceViewTomlTests
{
    private static Instance Root(string text)
    {
        return Assert.Single(InstanceView.Roots(ModelTestSupport.Parse(text, EditTestSupport.Toml))).Root;
    }

    private static Instance Member(Instance obj, string key)
    {
        Assert.True(obj.TryGetMember(key, out Instance? value), "missing member " + key);
        return value!;
    }

    private static JsonNumber Num(string text)
    {
        Assert.True(JsonNumber.TryParse(text, out JsonNumber value));
        return value;
    }

    private static NodePath Path(params PathStep[] steps) => new(steps);

    private static MemberStep Key(string name, int ordinal = 0) => new(name, ordinal);

    [Fact]
    public void Header_tables_are_objects_and_their_paths_are_the_tree_paths()
    {
        const string text = "[server]\nhost = \"x\"\nport = 8080\n[server.tls]\nenabled = true\n";
        Instance root = Root(text);

        Assert.Equal(InstanceKind.Object, root.Kind);
        Assert.Equal(Path(new ItemStep(0)), root.Node);
        Instance server = Member(root, "server");
        Assert.Equal(new[] { "host", "port", "tls" }, server.Keys.ToArray());
        Assert.Equal(Path(new ItemStep(0), Key("server")), server.Node);
        Assert.Equal("x", Member(server, "host").String);
        Assert.Equal(Path(new ItemStep(0), Key("server"), Key("port")), Member(server, "port").Node);
        Assert.True(Member(Member(server, "tls"), "enabled").Boolean);
    }

    [Fact]
    public void A_table_defined_in_pieces_is_one_object_with_its_members_in_order_of_first_appearance()
    {
        const string text = "[a.b]\nz = 1\n[a]\nx = 2\nd.e = 3\n[a.f]\nq = 4\n";
        Instance a = Member(Root(text), "a");

        Assert.Equal(new[] { "b", "x", "d", "f" }, a.Keys.ToArray());
        Assert.Equal(Num("2"), Member(a, "x").Number);
        Assert.Equal(Num("3"), Member(Member(a, "d"), "e").Number);
        Assert.Equal(Num("1"), Member(Member(a, "b"), "z").Number);
    }

    [Fact]
    public void Arrays_of_tables_are_arrays_of_objects_and_each_item_has_its_index_in_its_path()
    {
        const string text = "[[items]]\nname = \"a\"\n[[items]]\nname = \"b\"\n[items.extra]\nk = 1\n";
        Instance items = Member(Root(text), "items");

        Assert.Equal(InstanceKind.Array, items.Kind);
        Assert.Equal(2, items.Items.Count);
        Assert.Equal("a", Member(items.Items[0], "name").String);
        Assert.Equal("b", Member(items.Items[1], "name").String);
        Assert.Equal(Path(new ItemStep(0), Key("items"), new ItemStep(1)), items.Items[1].Node);
        Assert.Equal(Num("1"), Member(Member(items.Items[1], "extra"), "k").Number);
    }

    [Fact]
    public void Inline_tables_and_static_arrays_are_objects_and_arrays()
    {
        const string text = "inline = { k = 1, m = [1, \"two\", 3.5] }\nempty = {}\nlist = []\n";
        Instance root = Root(text);

        Instance inline = Member(root, "inline");
        Assert.Equal(InstanceKind.Object, inline.Kind);
        Assert.Equal(Path(new ItemStep(0), Key("inline")), inline.Node);
        Assert.Equal(3, Member(inline, "m").Items.Count);
        Assert.Equal("two", Member(inline, "m").Items[1].String);
        Assert.Equal(Num("3.5"), Member(inline, "m").Items[2].Number);
        Assert.Empty(Member(root, "empty").Members);
        Assert.Empty(Member(root, "list").Items);
    }

    [Fact]
    public void Dotted_keys_make_tables_in_the_order_they_are_written()
    {
        Instance root = Root("a.b.c = 1\na.d = 2\n");

        Assert.Equal(new[] { "a" }, root.Keys.ToArray());
        Assert.Equal(new[] { "b", "d" }, Member(root, "a").Keys.ToArray());
        Assert.Equal(Num("1"), Member(Member(Member(root, "a"), "b"), "c").Number);
    }

    [Fact]
    public void Integers_are_exact_in_every_spelling()
    {
        Instance nums = Member(Root("nums = [1_000, 0xDEAD_BEEF, 0o755, 0b1101, +5, -17, 0, -0]\n"), "nums");

        Assert.Equal(Num("1000"), nums.Items[0].Number);
        Assert.Equal("1_000", nums.Items[0].NumberText);
        Assert.Equal(Num("3735928559"), nums.Items[1].Number);
        Assert.Equal("0xDEAD_BEEF", nums.Items[1].NumberText);
        Assert.Equal(Num("493"), nums.Items[2].Number);
        Assert.Equal(Num("13"), nums.Items[3].Number);
        Assert.Equal(Num("5"), nums.Items[4].Number);
        Assert.Equal("+5", nums.Items[4].NumberText);
        Assert.Equal(Num("-17"), nums.Items[5].Number);
        Assert.Equal(Num("0"), nums.Items[6].Number);
        Assert.Equal(Num("0"), nums.Items[7].Number);
    }

    [Fact]
    public void Floats_are_exact_numbers_and_the_specials_are_the_non_finite_values()
    {
        Instance nums = Member(Root("f = [6.626e-34, -0.0, 3.14, 1e3, +inf, -inf, nan, -nan, 1_0.0_1]\n"), "f");

        JsonNumber planck = nums.Items[0].Number;
        Assert.Equal(6626, planck.Mantissa);
        Assert.Equal(-37, planck.Exponent);
        Assert.Equal("6.626e-34", nums.Items[0].NumberText);
        Assert.Equal(Num("0"), nums.Items[1].Number);
        Assert.Equal("-0.0", nums.Items[1].NumberText);
        Assert.Equal(Num("3.14"), nums.Items[2].Number);
        Assert.Equal(Num("1000"), nums.Items[3].Number);
        Assert.Equal(JsonNumber.PositiveInfinity, nums.Items[4].Number);
        Assert.Equal("+inf", nums.Items[4].NumberText);
        Assert.Equal(JsonNumber.NegativeInfinity, nums.Items[5].Number);
        Assert.Equal(JsonNumber.NaN, nums.Items[6].Number);
        Assert.Equal(JsonNumber.NaN, nums.Items[7].Number);
        Assert.Equal("-nan", nums.Items[7].NumberText);
        Assert.Equal(Num("10.01"), nums.Items[8].Number);
    }

    [Fact]
    public void Date_times_are_strings_in_their_written_form_with_a_t_for_the_space()
    {
        const string text = """
            odt = 1979-05-27T07:32:00Z
            spaced = 1979-05-27 07:32:00.999-07:00
            local = 1979-05-27T07:32:00
            date = 1979-05-27
            time = 07:32:00
            """;
        Instance root = Root(text);

        Assert.Equal("1979-05-27T07:32:00Z", Member(root, "odt").String);
        Assert.Equal("1979-05-27T07:32:00.999-07:00", Member(root, "spaced").String);
        Assert.Equal("1979-05-27T07:32:00", Member(root, "local").String);
        Assert.Equal("1979-05-27", Member(root, "date").String);
        Assert.Equal("07:32:00", Member(root, "time").String);
        Assert.Equal(InstanceKind.String, Member(root, "time").Kind);
    }

    [Fact]
    public void Strings_are_decoded_and_booleans_are_booleans()
    {
        Instance root = Root("s = \"a\\tb\"\nl = 'x'\nt = true\nf = false\n");

        Assert.Equal("a\tb", Member(root, "s").String);
        Assert.Equal("x", Member(root, "l").String);
        Assert.True(Member(root, "t").Boolean);
        Assert.Equal(InstanceKind.Boolean, Member(root, "f").Kind);
        Assert.False(Member(root, "f").Boolean);
    }

    [Fact]
    public void Comments_are_not_data()
    {
        const string text = "# top\n[a] # trailing\n# inside\nx = 1 # tail\n# last\n";
        Instance a = Member(Root(text), "a");

        Assert.Equal(new[] { "x" }, a.Keys.ToArray());
    }

    [Fact]
    public void An_empty_file_is_an_empty_object_root()
    {
        Instance root = Root(string.Empty);

        Assert.Equal(InstanceKind.Object, root.Kind);
        Assert.Empty(root.Members);
    }

    [Fact]
    public void A_number_outside_the_range_of_the_exact_numbers_has_no_root()
    {
        InstanceViews views = InstanceView.Collect(ModelTestSupport.Parse("a = 1e1000000001\n", EditTestSupport.Toml));

        Assert.Empty(views.Roots);
        Assert.Equal(new[] { "the number 1e1000000001 is outside the range that schema checks read" }, views.Problems);
    }
}
