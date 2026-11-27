namespace Cfgedit.Core.Schema.Keywords;

/// <summary>
/// One compiled keyword of a schema object. <see cref="Evaluate"/> runs the check, reports each failure through the <see cref="Site"/>,
/// and returns whether it passed. Keywords that apply subschemas evaluate them through <see cref="Site.Run"/>, so the recursion, step and
/// depth bounds apply to every subschema.
/// </summary>
internal abstract class SchemaKeyword
{
    /// <summary>Creates the keyword with its name, which is the keyword's name in the schema and in errors.</summary>
    protected SchemaKeyword(string name)
    {
        Name = name;
    }

    /// <summary>The keyword's name.</summary>
    public string Name { get; }

    /// <summary>True when the keyword reads the annotations of its value, so its schema place needs a collector. Only <c>unevaluated*</c> does.</summary>
    public virtual bool ReadsAnnotations => false;

    /// <summary>Runs the check on the site's instance.</summary>
    public abstract bool Evaluate(Site site);
}
