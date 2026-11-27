using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>JSON equality, key order and member lookup on instances built without a document.</summary>
public sealed class InstanceTests
{
    private static Instance N(string text)
    {
        return Instance.CreateNumber(text);
    }

    private static Instance S(string text)
    {
        return Instance.CreateString(text);
    }

    private static Instance B(bool value)
    {
        return Instance.CreateBoolean(value);
    }

    private static Instance Nul()
    {
        return Instance.CreateNull();
    }

    private static Instance Arr(params Instance[] items)
    {
        return Instance.CreateArray(items);
    }

    private static Instance Obj(params InstanceMember[] members)
    {
        return Instance.CreateObject(members);
    }

    private static InstanceMember M(string key, Instance value)
    {
        return new InstanceMember(key, value, null, 0, 0, false);
    }

    private static bool Equal(Instance a, Instance b)
    {
        return Instance.JsonEquals(a, b);
    }

    // ----- Kinds and factories -----

    [Fact]
    public void Each_factory_sets_its_kind_and_only_its_own_data()
    {
        Instance number = N("1.50");
        Assert.Equal(InstanceKind.Number, number.Kind);
        Assert.True(JsonNumber.TryParse("1.5", out JsonNumber expected));
        Assert.Equal(expected, number.Number);
        Assert.Equal("1.50", number.NumberText);
        Assert.Null(number.String);
        Assert.Empty(number.Members);
        Assert.Empty(number.Items);

        Instance text = S("abc");
        Assert.Equal(InstanceKind.String, text.Kind);
        Assert.Equal("abc", text.String);
        Assert.Null(text.NumberText);

        Assert.Equal(InstanceKind.Boolean, B(true).Kind);
        Assert.True(B(true).Boolean);
        Assert.False(B(false).Boolean);
        Assert.Equal(InstanceKind.Null, Nul().Kind);
        Assert.Equal(InstanceKind.Array, Arr(N("1")).Kind);
        Assert.Single(Arr(N("1")).Items);
        Assert.Equal(InstanceKind.Object, Obj().Kind);
    }

    [Fact]
    public void Factories_keep_the_node_path_and_the_offsets_they_are_given()
    {
        var path = new NodePath([new ItemStep(0), new MemberStep("a", 0)]);

        Instance value = Instance.CreateString("x", path, 3, 6);

        Assert.Equal(path, value.Node);
        Assert.Equal(3, value.Start);
        Assert.Equal(6, value.End);
        Assert.Null(Instance.CreateNull().Node);
    }

    [Fact]
    public void CreateNumber_refuses_text_that_is_not_a_number()
    {
        Assert.Throws<ArgumentException>(() => Instance.CreateNumber("1,5"));
    }

    // ----- JsonEquals -----

    [Fact]
    public void One_equals_one_point_zero()
    {
        Assert.True(Equal(N("1"), N("1.0")));
        Assert.True(Equal(N("1e2"), N("100")));
        Assert.False(Equal(N("1"), N("1.5")));
    }

    [Fact]
    public void Numbers_compare_by_value_and_non_finite_values_by_their_class()
    {
        Assert.True(Equal(N("NaN"), N("-NaN")));
        Assert.False(Equal(N("Infinity"), N("NaN")));
        Assert.False(Equal(N("-Infinity"), N("Infinity")));
        Assert.True(Equal(N("Infinity"), N("+Infinity")));
    }

    [Fact]
    public void Strings_compare_ordinally()
    {
        Assert.True(Equal(S("a"), S("a")));
        Assert.False(Equal(S("a"), S("A")));
        // Precomposed e-acute and e followed by a combining acute are different strings.
        Assert.False(Equal(S("é"), S("é")));
        Assert.True(Equal(S(""), S("")));
    }

    [Fact]
    public void Object_key_order_does_not_matter()
    {
        Instance ab = Obj(M("a", N("1")), M("b", N("2")));
        Instance ba = Obj(M("b", N("2")), M("a", N("1")));

        Assert.True(Equal(ab, ba));
    }

    [Fact]
    public void Objects_with_different_key_sets_are_not_equal()
    {
        Assert.False(Equal(Obj(M("a", N("1"))), Obj(M("a", N("1")), M("b", N("2")))));
        Assert.False(Equal(Obj(M("a", N("1")), M("b", N("2"))), Obj(M("a", N("1")))));
        Assert.False(Equal(Obj(M("a", N("1"))), Obj(M("b", N("1")))));
    }

    [Fact]
    public void A_duplicate_key_compares_by_its_last_member()
    {
        // {"a":1,"a":2} is {"a":2}, because the last member wins.
        Instance duplicated = Obj(M("a", N("1")), M("a", N("2")));

        Assert.True(Equal(duplicated, Obj(M("a", N("2")))));
        Assert.False(Equal(duplicated, Obj(M("a", N("1")))));
        Assert.True(Equal(duplicated, Obj(M("a", N("2")), M("a", N("2")))));
    }

    [Fact]
    public void Arrays_compare_in_order_and_by_length()
    {
        Assert.False(Equal(Arr(N("1"), N("2")), Arr(N("2"), N("1"))));
        Assert.True(Equal(Arr(N("1"), N("2")), Arr(N("1.0"), N("2.0"))));
        Assert.False(Equal(Arr(N("1")), Arr(N("1"), N("2"))));
        Assert.True(Equal(Arr(), Arr()));
    }

    [Fact]
    public void Different_kinds_are_never_equal()
    {
        Assert.False(Equal(N("1"), S("1")));
        Assert.False(Equal(B(true), B(false)));
        Assert.True(Equal(B(true), B(true)));
        Assert.True(Equal(Nul(), Nul()));
        Assert.False(Equal(Nul(), B(false)));
        Assert.False(Equal(Obj(), Arr()));
        Assert.False(Equal(Obj(), Nul()));
    }

    [Fact]
    public void Nested_values_compare_all_the_way_down()
    {
        Instance left = Obj(M("a", Arr(N("1"), Obj(M("b", Nul())))));
        Instance same = Obj(M("a", Arr(N("1.0"), Obj(M("b", Nul())))));
        Instance differs = Obj(M("a", Arr(N("1"), Obj(M("b", B(false))))));

        Assert.True(Equal(left, same));
        Assert.False(Equal(left, differs));
    }

    [Fact]
    public void Equality_is_symmetric_across_a_large_object()
    {
        var forward = new List<InstanceMember>();
        var backward = new List<InstanceMember>();
        for (int index = 0; index < 20; index++)
        {
            forward.Add(M("k" + index, N(index.ToString())));
        }

        for (int index = 19; index >= 0; index--)
        {
            backward.Add(M("k" + index, N(index.ToString())));
        }

        Assert.True(Equal(Instance.CreateObject(forward), Instance.CreateObject(backward)));
        Assert.True(Equal(Instance.CreateObject(backward), Instance.CreateObject(forward)));
    }

    // ----- Keys and lookup -----

    [Fact]
    public void Keys_are_distinct_in_first_occurrence_order()
    {
        Instance value = Obj(M("b", N("1")), M("a", N("2")), M("b", N("3")));

        Assert.Equal(new[] { "b", "a" }, value.Keys.ToArray());
        Assert.Equal(3, value.Members.Count);
    }

    [Fact]
    public void TryGetMember_returns_the_last_member_with_the_key()
    {
        Instance value = Obj(M("a", N("1")), M("b", N("2")), M("a", N("3")));

        Assert.True(value.TryGetMember("a", out Instance? found));
        Assert.Equal("3", found!.NumberText);
        Assert.True(value.TryGetMember("b", out Instance? second));
        Assert.Equal("2", second!.NumberText);
        Assert.False(value.TryGetMember("c", out _));
    }

    [Fact]
    public void TryGetMember_on_a_large_object_returns_the_last_member_with_the_key()
    {
        // More than eight members, so the lookup uses the dictionary. "k3" occurs at 3 and at the end.
        var members = new List<InstanceMember>();
        for (int index = 0; index < 20; index++)
        {
            members.Add(M("k" + index, N((index * 10).ToString())));
        }

        members.Add(M("k3", N("999")));
        Instance value = Instance.CreateObject(members);

        Assert.True(value.TryGetMember("k3", out Instance? last));
        Assert.Equal("999", last!.NumberText);
        Assert.True(value.TryGetMember("k19", out Instance? nineteen));
        Assert.Equal("190", nineteen!.NumberText);
        Assert.True(value.TryGetMember("k0", out Instance? zero));
        Assert.Equal("0", zero!.NumberText);
        Assert.False(value.TryGetMember("k20", out _));
        Assert.Equal(20, value.Keys.Count());
    }

    [Fact]
    public void TryGetMember_on_a_large_object_is_repeatable_after_the_dictionary_is_built()
    {
        var members = new List<InstanceMember>();
        for (int index = 0; index < 12; index++)
        {
            members.Add(M("key" + index, N(index.ToString())));
        }

        Instance value = Instance.CreateObject(members);

        for (int round = 0; round < 3; round++)
        {
            Assert.True(value.TryGetMember("key11", out Instance? found));
            Assert.Equal("11", found!.NumberText);
        }
    }

    [Fact]
    public void TryGetMember_is_false_for_a_kind_that_is_not_an_object()
    {
        Assert.False(Arr(N("1")).TryGetMember("0", out _));
        Assert.False(S("a").TryGetMember("a", out _));
    }

    [Fact]
    public void TryGetMember_refuses_a_null_key()
    {
        Assert.Throws<ArgumentNullException>(() => Obj().TryGetMember(null!, out _));
    }

    [Fact]
    public void A_key_is_compared_ordinally_when_it_is_looked_up()
    {
        Instance value = Obj(M("a", N("1")));

        Assert.False(value.TryGetMember("A", out _));
        Assert.False(value.TryGetMember("a ", out _));
    }
}
