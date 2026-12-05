using Dbx.Core;
using Dbx.Core.Templates;

namespace Dbx.Core.Tests.Templates;

/// <summary>
/// Tests of the parameter values. The expected results are those of the Go <c>sqla</c> tests
/// (<c>TestParameterValues_Set</c>, <c>TestParameterValues_ArgsRequiresSet</c>,
/// <c>TestParameterValues_ArgsExplicitNil</c>) and of the rules in the design notes.
/// </summary>
public sealed class ParameterValuesTests
{
    private const string LikeTemplate = "SELECT * FROM t WHERE name LIKE %{{@q}} OR desc LIKE %{{@q}}% OR id = {{@q}} AND tag = {{@q}}";

    [Fact]
    public void Set_Postgres()
    {
        SqlRender render = SqlTemplate.Parse(LikeTemplate).Render(PostgresDialect.Instance, new Dictionary<string, string>());
        ParameterValues values = render.Parameters.New();

        values.Set("q", "hello%world");
        IReadOnlyList<BoundParameter> args = values.Bind();

        Assert.Equal(3, args.Count);
        Assert.Equal("%hello\\%world", args[0].Value);
        Assert.Equal("%hello\\%world%", args[1].Value);
        Assert.Equal("hello%world", args[2].Value);
        Assert.Equal(new[] { "q", "q_1", "q_2" }, args.Select(arg => arg.SqlName));
        Assert.Equal(new[] { 0, 1, 2 }, args.Select(arg => arg.Index));
    }

    [Fact]
    public void Set_SqlServer()
    {
        SqlRender render = SqlTemplate.Parse(LikeTemplate).Render(SqlServerDialect.Instance, new Dictionary<string, string>());
        ParameterValues values = render.Parameters.New();

        values.Set("q", "hello%world");
        IReadOnlyList<BoundParameter> args = values.Bind();

        Assert.Equal(3, args.Count);
        Assert.Equal("q", args[0].SqlName);
        Assert.Equal("%hello\\%world", args[0].Value);
        Assert.Equal("q_1", args[1].SqlName);
        Assert.Equal("%hello\\%world%", args[1].Value);
        Assert.Equal("q_2", args[2].SqlName);
        Assert.Equal("hello%world", args[2].Value);
    }

    [Fact]
    public void ArgsRequiresSet()
    {
        SqlRender render = SqlTemplate.Parse("SELECT {{@z}}, {{@a}}, {{@z}}").Render(PostgresDialect.Instance, new Dictionary<string, string>());
        ParameterValues values = render.Parameters.New();
        values.Set("z", "z");

        var ex = Assert.Throws<DbxException>(() => values.Bind());
        Assert.Equal("parameters not set: a", ex.Message);

        values.Set("a", "a");
        Assert.Equal(2, values.Bind().Count);
    }

    [Fact]
    public void ArgsExplicitNil()
    {
        SqlRender render = SqlTemplate.Parse("SELECT {{@value}}").Render(PostgresDialect.Instance, new Dictionary<string, string>());
        ParameterValues values = render.Parameters.New();

        values.Set("value", null);
        IReadOnlyList<BoundParameter> args = values.Bind();

        Assert.Single(args);
        Assert.Null(args[0].Value);
    }

    [Fact]
    public void Set_UnknownNameThrowsDbxException()
    {
        ParameterValues values = SqlTemplate.Parse("SELECT {{@a}}")
            .Render(PostgresDialect.Instance, new Dictionary<string, string>())
            .Parameters.New();

        var ex = Assert.Throws<DbxException>(() => values.Set("nope", 1));

        Assert.Equal("the query has no parameter 'nope'", ex.Message);
    }

    [Fact]
    public void Set_LikeParameterRejectsNull()
    {
        ParameterValues values = SqlTemplate.Parse("WHERE x LIKE %{{@q}}")
            .Render(PostgresDialect.Instance, new Dictionary<string, string>())
            .Parameters.New();

        var ex = Assert.Throws<DbxException>(() => values.Set("q", null));

        Assert.Equal("the value of parameter 'q' is used in a LIKE pattern and must be text", ex.Message);
    }

    [Fact]
    public void Set_LikeParameterRejectsNonText()
    {
        ParameterValues values = SqlTemplate.Parse("WHERE x LIKE {{@q}}%")
            .Render(PostgresDialect.Instance, new Dictionary<string, string>())
            .Parameters.New();

        var ex = Assert.Throws<DbxException>(() => values.Set("q", 42));

        Assert.Equal("the value of parameter 'q' is used in a LIKE pattern and must be text", ex.Message);
    }

    [Fact]
    public void Set_PlainParameterKeepsTheValueAsGiven()
    {
        ParameterValues values = SqlTemplate.Parse("WHERE n = {{@n}}")
            .Render(PostgresDialect.Instance, new Dictionary<string, string>())
            .Parameters.New();

        values.Set("n", 42);

        Assert.Equal(42, values.Bind()[0].Value);
    }

    [Fact]
    public void Bind_UnsetNamesAreSortedOrdinal()
    {
        ParameterValues values = SqlTemplate.Parse("{{@b}} {{@a}} {{@B}}")
            .Render(PostgresDialect.Instance, new Dictionary<string, string>())
            .Parameters.New();

        var ex = Assert.Throws<DbxException>(() => values.Bind());

        Assert.Equal("parameters not set: B, a, b", ex.Message);
    }

    [Fact]
    public void Set_RejectedValueLeavesThePreviousStateUnchanged()
    {
        // The plain slot and the LIKE slot share the name. The LIKE slot rejects 5, and the plain
        // slot must keep "ok" as well: the assignment is checked before it is written.
        ParameterValues values = SqlTemplate.Parse("WHERE {{@x}} AND %{{@x}}")
            .Render(PostgresDialect.Instance, new Dictionary<string, string>())
            .Parameters.New();
        values.Set("x", "ok");

        Assert.Throws<DbxException>(() => values.Set("x", 5));

        IReadOnlyList<BoundParameter> args = values.Bind();
        Assert.Equal("ok", args[0].Value);
        Assert.Equal("%ok", args[1].Value);
    }

    [Fact]
    public void Set_NameUsedInSeveralFormsIsSetOnEachSlot()
    {
        // The two plain uses share one slot; the LIKE use has its own.
        ParameterValues values = SqlTemplate.Parse("{{@x}} {{@x}} %{{@x}}")
            .Render(SqlServerDialect.Instance, new Dictionary<string, string>())
            .Parameters.New();

        values.Set("x", "v");
        IReadOnlyList<BoundParameter> args = values.Bind();

        Assert.Equal(new object?[] { "v", "%v" }, args.Select(arg => arg.Value));
    }

    [Fact]
    public void Set_LikeValueIsEscapedForTheDialect()
    {
        ParameterValues values = SqlTemplate.Parse("WHERE x LIKE %{{@q}}")
            .Render(SqlServerDialect.Instance, new Dictionary<string, string>())
            .Parameters.New();

        values.Set("q", "[a]_%\\");

        Assert.Equal(@"%\[a\]\_\%\\", values.Bind()[0].Value);
    }

    [Fact]
    public void Set_LikeValueKeepsSurrogatePairsAndNul()
    {
        ParameterValues values = SqlTemplate.Parse("WHERE x LIKE %{{@q}}")
            .Render(PostgresDialect.Instance, new Dictionary<string, string>())
            .Parameters.New();

        values.Set("q", "\U0001F600\0%");

        Assert.Equal("%\U0001F600\0\\%", values.Bind()[0].Value);
    }

    [Fact]
    public void Set_LikeValueKeepsSingleQuote()
    {
        // Deliberately unlike the Go original, which drops the apostrophe from a bound value.
        ParameterValues values = SqlTemplate.Parse("WHERE x LIKE %{{@q}}")
            .Render(PostgresDialect.Instance, new Dictionary<string, string>())
            .Parameters.New();

        values.Set("q", "O'Brien");

        Assert.Equal("%O'Brien", values.Bind()[0].Value);
    }

    [Fact]
    public void Bind_SlotsAreInIndexOrderAndARepeatedPlainUseSharesOneSlot()
    {
        ParameterValues values = SqlTemplate.Parse("{{@b}} {{@a}} {{@b}}")
            .Render(PostgresDialect.Instance, new Dictionary<string, string>())
            .Parameters.New();
        values.Set("b", "bee");
        values.Set("a", "ay");

        IReadOnlyList<BoundParameter> args = values.Bind();

        Assert.Equal(new[] { 0, 1 }, args.Select(arg => arg.Index));
        Assert.Equal(new[] { "b", "a" }, args.Select(arg => arg.SqlName));
        Assert.Equal(new object?[] { "bee", "ay" }, args.Select(arg => arg.Value));
    }

    [Fact]
    public void Names_AndRenderedNames_AreExposed()
    {
        TemplateParameters parameters = SqlTemplate.Parse(LikeTemplate)
            .Render(SqlServerDialect.Instance, new Dictionary<string, string>())
            .Parameters;

        Assert.Equal(new[] { "q" }, parameters.Names);
        Assert.Equal(new[] { "q", "q_1", "q_2" }, parameters.RenderedNames);
        Assert.Equal(
            new[]
            {
                new ParameterSlot("q", "q", 0, LikePattern.Suffix),
                new ParameterSlot("q", "q_1", 1, LikePattern.Contains),
                new ParameterSlot("q", "q_2", 2, LikePattern.None),
            },
            parameters.Slots);
    }

    [Fact]
    public void Bind_IsRepeatableAndDoesNotChangeTheValues()
    {
        ParameterValues values = SqlTemplate.Parse("{{@a}}")
            .Render(PostgresDialect.Instance, new Dictionary<string, string>())
            .Parameters.New();
        values.Set("a", "v");

        Assert.Equal("v", values.Bind()[0].Value);
        Assert.Equal("v", values.Bind()[0].Value);
    }

    [Fact]
    public void Set_NullNameThrows()
    {
        ParameterValues values = SqlTemplate.Parse("{{@a}}")
            .Render(PostgresDialect.Instance, new Dictionary<string, string>())
            .Parameters.New();

        Assert.Throws<ArgumentNullException>(() => values.Set(null!, "v"));
    }
}
