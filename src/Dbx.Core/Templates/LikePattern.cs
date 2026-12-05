namespace Dbx.Core.Templates;

/// <summary>
/// Which wildcards a LIKE value gets. A template writes <c>%</c> beside a placeholder, and the
/// <c>%</c> moves into the value instead of the SQL text.
/// </summary>
public enum LikePattern
{
    /// <summary>A plain value with no wildcard.</summary>
    None,

    /// <summary>A <c>%</c> before the value (<c>%{{@p}}</c>): the value ends the match.</summary>
    Suffix,

    /// <summary>A <c>%</c> after the value (<c>{{@p}}%</c>): the value starts the match.</summary>
    Prefix,

    /// <summary>A <c>%</c> on both sides (<c>%{{@p}}%</c>): the value is contained.</summary>
    Contains,
}
