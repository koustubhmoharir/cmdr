namespace Dbx.Core.Secrets;

/// <summary>A parsed <c>${aws-secret:id#key}</c> placeholder.</summary>
internal sealed class AwsSecretRef
{
    /// <summary>Creates a reference from the parsed parts.</summary>
    /// <param name="secretId">The secret name or ARN, as written.</param>
    /// <param name="jsonKey">The JSON key after '#', or null for the whole secret string.</param>
    /// <param name="arnRegion">The region in the ARN, or null when the secret is given by name.</param>
    public AwsSecretRef(string secretId, string? jsonKey, string? arnRegion)
    {
        SecretId = secretId;
        JsonKey = jsonKey;
        ArnRegion = arnRegion;
    }

    /// <summary>The secret name or ARN.</summary>
    public string SecretId { get; }

    /// <summary>The JSON key, or null when the whole secret string is used.</summary>
    public string? JsonKey { get; }

    /// <summary>The region in the ARN, or null for a secret given by name.</summary>
    public string? ArnRegion { get; }

    /// <summary>Names the secret (and key) for error messages. Never includes a value.</summary>
    public string Describe() => JsonKey == null ? $"secret '{SecretId}'" : $"key '{JsonKey}' of secret '{SecretId}'";
}

/// <summary>A piece of a parsed value: either literal text or a secret reference (exactly one of the two is set).</summary>
internal readonly struct AwsSecretPart
{
    /// <summary>Creates a literal piece.</summary>
    /// <param name="literal">The text, copied as written.</param>
    public AwsSecretPart(string literal)
    {
        Literal = literal;
        Ref = null;
    }

    /// <summary>Creates a secret piece.</summary>
    /// <param name="secretRef">The placeholder to expand.</param>
    public AwsSecretPart(AwsSecretRef secretRef)
    {
        Literal = null;
        Ref = secretRef;
    }

    /// <summary>The literal text, or null for a secret piece.</summary>
    public string? Literal { get; }

    /// <summary>The secret reference, or null for a literal piece.</summary>
    public AwsSecretRef? Ref { get; }
}
