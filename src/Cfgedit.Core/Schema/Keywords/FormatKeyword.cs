namespace Cfgedit.Core.Schema.Keywords;

/// <summary>
/// <c>format</c> for the formats cfgedit checks (<see cref="FormatChecks"/>). A string that does not have the format is a warning, because
/// the format is an annotation there, and an error when the schema's format-assertion vocabulary is active. A format cfgedit does not know is
/// not checked, so the keyword is not compiled. Only strings are checked; other values pass.
/// </summary>
internal sealed class FormatKeyword : SchemaKeyword
{
    private readonly string _name;
    private readonly FormatCheck _check;

    private FormatKeyword(string name, FormatCheck check) : base("format")
    {
        _name = name;
        _check = check;
    }

    public static SchemaKeyword? Compile(CompileContext context, Instance value)
    {
        if (value.Kind != InstanceKind.String)
        {
            throw context.Error("format", "must be a string");
        }

        return FormatChecks.TryGet(value.String!, out FormatCheck? check) ? new FormatKeyword(value.String!, check!) : null;
    }

    public override bool Evaluate(Site site)
    {
        if (site.Instance.Kind != InstanceKind.String || _check(site.Instance.String!))
        {
            return true;
        }

        var detail = new SchemaErrorDetail { Format = _name };
        bool asserted = (site.Node.Location.Vocabularies & Vocabularies.FormatAssertion) != 0;
        return asserted ? site.Fail(this, detail) : site.Warn(this, detail);
    }
}
