using System.Diagnostics;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Core.Tests.Model;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The YAML instance view: values by the YAML 1.2 core schema (the model's kinds), numbers exact with their spelling, tags, aliases with the
/// alias's paths and spans, merge keys, one root per document, and the cap on alias expansion. Every expected value is written out by hand.
/// </summary>
public sealed class InstanceViewYamlTests
{
    private const string CapMessage = "aliases expand to more than 100000 values";

    private static InstanceRoot Single(string text)
    {
        return Assert.Single(InstanceView.Roots(ModelTestSupport.Parse(text, EditTestSupport.Yaml)));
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
    public void Core_schema_integers_and_floats_are_exact_numbers_and_keep_their_spelling()
    {
        const string text = "a: 0o17\nb: 0x1F\nc: +12\nd: 1e3\ne: .5\ni: 007\nj: -0.0\nk: 1.\nl: -12.50e-1\n";

        Instance root = Single(text).Root;

        Assert.Equal(Num("15"), Member(root, "a").Number);
        Assert.Equal("0o17", Member(root, "a").NumberText);
        Assert.Equal(Num("31"), Member(root, "b").Number);
        Assert.Equal("0x1F", Member(root, "b").NumberText);
        Assert.Equal(Num("12"), Member(root, "c").Number);
        Assert.Equal("+12", Member(root, "c").NumberText);
        Assert.Equal(Num("1000"), Member(root, "d").Number);
        Assert.Equal("1e3", Member(root, "d").NumberText);
        Assert.Equal(Num("0.5"), Member(root, "e").Number);
        Assert.Equal(".5", Member(root, "e").NumberText);
        Assert.Equal(Num("7"), Member(root, "i").Number);
        Assert.Equal("007", Member(root, "i").NumberText);
        Assert.Equal(Num("0"), Member(root, "j").Number);
        Assert.Equal(Num("1"), Member(root, "k").Number);
        Assert.Equal(Num("-1.25"), Member(root, "l").Number);
        Assert.Equal("-12.50e-1", Member(root, "l").NumberText);
    }

    [Fact]
    public void Non_finite_floats_are_the_non_finite_numbers()
    {
        Instance root = Single("a: .inf\nb: -.Inf\nc: +.INF\nd: .NaN\ne: .nan\n").Root;

        Assert.Equal(JsonNumber.PositiveInfinity, Member(root, "a").Number);
        Assert.Equal(".inf", Member(root, "a").NumberText);
        Assert.Equal(JsonNumber.NegativeInfinity, Member(root, "b").Number);
        Assert.Equal(JsonNumber.PositiveInfinity, Member(root, "c").Number);
        Assert.Equal(JsonNumber.NaN, Member(root, "d").Number);
        Assert.Equal(JsonNumber.NaN, Member(root, "e").Number);
        Assert.False(Member(root, "b").Number.IsFinite);
    }

    [Fact]
    public void Spellings_the_core_schema_does_not_read_as_numbers_are_strings()
    {
        Instance root = Single("a: -0x1f\nb: 1_000\nc: 0X1F\nd: 0o8\ne: +0x1f\nf: 1e\n").Root;

        Assert.Equal(
            new[] { "-0x1f", "1_000", "0X1F", "0o8", "+0x1f", "1e" },
            new[]
            {
                Member(root, "a").String!,
                Member(root, "b").String!,
                Member(root, "c").String!,
                Member(root, "d").String!,
                Member(root, "e").String!,
                Member(root, "f").String!,
            });
    }

    [Fact]
    public void Null_boolean_and_quoted_scalars_have_their_kinds()
    {
        Instance root = Single("t: true\nT: True\nf: FALSE\nn: null\ntilde: ~\nempty:\nq: \"true\"\ns: 'x'\n").Root;

        Assert.True(Member(root, "t").Boolean);
        Assert.True(Member(root, "T").Boolean);
        Assert.False(Member(root, "f").Boolean);
        Assert.Equal(InstanceKind.Null, Member(root, "n").Kind);
        Assert.Equal(InstanceKind.Null, Member(root, "tilde").Kind);
        Assert.Equal(InstanceKind.Null, Member(root, "empty").Kind);
        Assert.Equal(InstanceKind.String, Member(root, "q").Kind);
        Assert.Equal("true", Member(root, "q").String);
        Assert.Equal("x", Member(root, "s").String);
    }

    [Fact]
    public void Tags_follow_core_types_and_other_tags_read_as_strings()
    {
        Instance root = Single("a: !!str 12\nb: !!int \"12\"\nc: !!float 1\nd: !custom 5\n").Root;

        Assert.Equal("12", Member(root, "a").String);
        Assert.Equal(Num("12"), Member(root, "b").Number);
        Assert.Equal("12", Member(root, "b").NumberText);
        Assert.Equal(Num("1"), Member(root, "c").Number);
        Assert.Equal("5", Member(root, "d").String);
    }

    [Fact]
    public void Quoted_and_block_scalars_are_strings_with_their_decoded_text()
    {
        Instance root = Single("a: \"x\\ty\"\nb: |\n  line one\n  line two\n").Root;

        Assert.Equal("x\ty", Member(root, "a").String);
        Assert.Equal("line one\nline two\n", Member(root, "b").String);
    }

    [Fact]
    public void An_alias_copies_its_anchor_with_the_alias_path_and_span()
    {
        const string text = "base: &b {x: 1, y: [2]}\ncopy: *b\nlist:\n  - *b\n";
        Instance root = Single(text).Root;

        Instance copy = Member(root, "copy");
        int copyStart = text.IndexOf("copy: *b", StringComparison.Ordinal);
        Assert.Equal(Path(new ItemStep(0), Key("copy")), copy.Node);
        Assert.Equal(copyStart, copy.Start);
        Assert.Equal(copyStart + "copy: *b".Length, copy.End);

        // Every node of the copy carries the alias's path, including the members and the items of the copy.
        Assert.Equal(Path(new ItemStep(0), Key("copy")), Member(copy, "x").Node);
        Assert.Equal(Path(new ItemStep(0), Key("copy")), Member(copy, "x").Node);
        Assert.Equal(Path(new ItemStep(0), Key("copy")), Member(copy, "y").Node);
        Assert.Equal(Path(new ItemStep(0), Key("copy")), Member(copy, "y").Items[0].Node);
        Assert.Equal(copyStart, copy.Members[0].KeyStart);

        // The anchored node keeps its own paths.
        Instance baseValue = Member(root, "base");
        Assert.Equal(Path(new ItemStep(0), Key("base")), baseValue.Node);
        Assert.Equal(Path(new ItemStep(0), Key("base"), Key("x")), Member(baseValue, "x").Node);

        // An alias in a sequence has the item's path.
        Instance listed = Member(root, "list").Items[0];
        Assert.Equal(Path(new ItemStep(0), Key("list"), new ItemStep(0)), listed.Node);
        Assert.Equal(Path(new ItemStep(0), Key("list"), new ItemStep(0)), Member(listed, "x").Node);
        Assert.Equal(Num("1"), Member(listed, "x").Number);
    }

    [Fact]
    public void A_later_alias_refers_to_the_latest_anchor_before_it()
    {
        Instance root = Single("a: &x one\nb: &x two\nc: *x\n").Root;

        Assert.Equal("two", Member(root, "c").String);
    }

    [Fact]
    public void Merge_keys_add_the_missing_members_after_the_own_ones_earlier_sources_first()
    {
        const string text = """
            a: &a {x: 1, z: 1}
            b: &b {x: 2, w: 2}
            m:
              <<: [*a, *b]
              x: 9
              q: 0
            """;
        Instance merged = Member(Single(text).Root, "m");

        Assert.Equal(new[] { "x", "q", "z", "w" }, merged.Keys.ToArray());
        Assert.Equal(Num("9"), Member(merged, "x").Number);
        Assert.Equal(Num("0"), Member(merged, "q").Number);
        Assert.Equal(Num("1"), Member(merged, "z").Number);
        Assert.Equal(Num("2"), Member(merged, "w").Number);

        // A merged member points at the merge key's node, and its key span is the merge key's. Its value is the copy of the source's
        // value, which carries the path of the alias it came through (the first item of the sequence).
        InstanceMember z = merged.Members.Single(member => member.Key == "z");
        Assert.Equal(Path(new ItemStep(0), Key("m"), Key("<<")), z.Node);
        Assert.Equal(Path(new ItemStep(0), Key("m"), Key("<<"), new ItemStep(0)), z.Value.Node);
        Assert.False(z.IsDuplicate);
        InstanceMember w = merged.Members.Single(member => member.Key == "w");
        Assert.Equal(Path(new ItemStep(0), Key("m"), Key("<<"), new ItemStep(1)), w.Value.Node);
    }

    [Fact]
    public void A_single_merge_alias_is_read_and_its_own_keys_win()
    {
        const string text = "base: &b {a: 1, b: 2}\nm:\n  <<: *b\n  a: 5\n";
        Instance merged = Member(Single(text).Root, "m");

        Assert.Equal(new[] { "a", "b" }, merged.Keys.ToArray());
        Assert.Equal(Num("5"), Member(merged, "a").Number);
        Assert.Equal(Num("2"), Member(merged, "b").Number);
    }

    [Fact]
    public void A_merge_key_whose_value_is_not_a_mapping_alias_is_an_ordinary_member()
    {
        const string text = """
            s: &s 5
            m1:
              <<: 5
            m2:
              <<: *s
            m3:
              <<: [*s]
            m4:
              <<: [{k: 1}]
            """;
        Instance root = Single(text).Root;

        foreach (string name in new[] { "m1", "m2", "m3", "m4" })
        {
            Assert.Equal(new[] { "<<" }, Member(root, name).Keys.ToArray());
        }

        Assert.Equal(Num("5"), Member(Member(root, "m1"), "<<").Number);
        Assert.Equal(Num("5"), Member(Member(root, "m2"), "<<").Number);
    }

    [Fact]
    public void A_quoted_merge_key_is_an_ordinary_member()
    {
        Instance root = Single("a: &a {x: 1}\nm:\n  \"<<\": *a\n").Root;

        Assert.Equal(new[] { "<<" }, Member(root, "m").Keys.ToArray());
        Assert.Equal(Num("1"), Member(Member(Member(root, "m"), "<<"), "x").Number);
    }

    [Fact]
    public void Each_document_of_a_stream_is_a_root_with_its_label_and_its_own_paths()
    {
        IReadOnlyList<InstanceRoot> roots = InstanceView.Roots(ModelTestSupport.Parse("---\na: 1\n---\nb: 2\n", EditTestSupport.Yaml));

        Assert.Equal(2, roots.Count);
        Assert.Equal("---[0]", roots[0].Label);
        Assert.Equal(Path(new ItemStep(0)), roots[0].DocumentNode);
        Assert.Equal(Path(new ItemStep(0), new ItemStep(0)), roots[0].Root.Node);
        Assert.Equal(new[] { "a" }, roots[0].Root.Keys.ToArray());

        Assert.Equal("---[1]", roots[1].Label);
        Assert.Equal(Path(new ItemStep(1)), roots[1].DocumentNode);
        Assert.Equal(Path(new ItemStep(1), new ItemStep(0)), roots[1].Root.Node);
        Assert.Equal(Path(new ItemStep(1), new ItemStep(0), Key("b")), Member(roots[1].Root, "b").Node);
    }

    [Fact]
    public void A_single_document_has_no_label_and_its_root_is_the_document_row()
    {
        InstanceRoot root = Single("a: 1\n");

        Assert.Null(root.Label);
        Assert.Equal(Path(new ItemStep(0)), root.DocumentNode);
        Assert.Equal(Path(new ItemStep(0)), root.Root.Node);
    }

    [Fact]
    public void A_stream_with_no_document_is_an_empty_object_root()
    {
        InstanceRoot root = Single("# only a comment\n");

        Assert.Equal(InstanceKind.Object, root.Root.Kind);
        Assert.Empty(root.Root.Members);
        Assert.Equal(Path(new ItemStep(0)), root.Root.Node);
    }

    [Fact]
    public void A_scalar_root_is_a_root_value()
    {
        Assert.Equal("hello", Single("hello\n").Root.String);
    }

    [Fact]
    public void Expansion_over_the_cap_skips_the_document_with_a_problem()
    {
        // Each level has nine aliases of the level below, so the expansion grows by nine times at each level.
        const string text = """
            a: &a [x, x, x, x, x, x, x, x, x]
            b: &b [*a, *a, *a, *a, *a, *a, *a, *a, *a]
            c: &c [*b, *b, *b, *b, *b, *b, *b, *b, *b]
            d: &d [*c, *c, *c, *c, *c, *c, *c, *c, *c]
            e: &e [*d, *d, *d, *d, *d, *d, *d, *d, *d]
            f: *e
            """;

        InstanceViews views = InstanceView.Collect(ModelTestSupport.Parse(text, EditTestSupport.Yaml));

        Assert.Empty(views.Roots);
        Assert.Equal(new[] { CapMessage }, views.Problems);
    }

    [Fact]
    public void A_billion_laughs_is_refused_quickly()
    {
        var lines = new List<string> { "a: &a [lol]" };
        for (int level = 1; level < 9; level++)
        {
            char name = (char)('a' + level);
            char below = (char)('a' + level - 1);
            lines.Add(name + ": &" + name + " [" + string.Join(", ", Enumerable.Repeat("*" + below, 9)) + "]");
        }

        lines.Add("z: *i");
        string text = string.Join("\n", lines) + "\n";

        var watch = Stopwatch.StartNew();
        InstanceViews views = InstanceView.Collect(ModelTestSupport.Parse(text, EditTestSupport.Yaml));
        watch.Stop();

        Assert.Empty(views.Roots);
        Assert.Equal(new[] { CapMessage }, views.Problems);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "the refusal took " + watch.Elapsed);
    }

    [Fact]
    public void A_number_outside_the_range_of_the_exact_numbers_skips_the_document()
    {
        InstanceViews views = InstanceView.Collect(ModelTestSupport.Parse("a: 1e1000000001\n", EditTestSupport.Yaml));

        Assert.Empty(views.Roots);
        Assert.Equal(new[] { "the number 1e1000000001 is outside the range that schema checks read" }, views.Problems);
    }

    [Fact]
    public void A_skipped_document_does_not_stop_the_other_documents_and_keeps_its_label_in_the_problem()
    {
        const string text = "---\na: 1\n---\nb: 1e1000000001\n---\nd: 4\n";
        InstanceViews views = InstanceView.Collect(ModelTestSupport.Parse(text, EditTestSupport.Yaml));

        Assert.Equal(new[] { "---[0]", "---[2]" }, views.Roots.Select(root => root.Label).ToArray());
        Assert.Equal(new[] { "the number 1e1000000001 is outside the range that schema checks read in ---[1]" }, views.Problems);
    }

    [Fact]
    public void A_duplicate_key_in_a_mapping_is_refused_by_the_parser()
    {
        // The parser refuses two keys that are the same, so an instance never has a repeated key from YAML.
        Assert.Throws<CfgeditException>(() => ModelTestSupport.Parse("a: 1\na: 2\n", EditTestSupport.Yaml));
    }

    [Fact]
    public void Plain_items_outside_any_expansion_are_not_counted_against_the_cap()
    {
        string text = string.Concat(Enumerable.Repeat("- 1\n", 100_005));

        InstanceRoot root = Single(text);

        Assert.Equal(100_005, root.Root.Items.Count);
    }
}
