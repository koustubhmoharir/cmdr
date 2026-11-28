using System.Xml;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The <see cref="XmlResolver"/> of an XSD set: it serves the documents that <c>xs:include</c>, <c>xs:import</c> and <c>xs:redefine</c> name, through
/// <see cref="SchemaResolver"/>, so that the same sources, caps and remote rule apply as for a schema the user named. Nothing else is resolved: a
/// document that no source has, or that is too large, is recorded in <see cref="Failures"/> and not served (the set then reports the reference as
/// unresolved, and the failure names the URI). A relative location is resolved against the including document.
/// </summary>
internal sealed class SchemaXmlResolver : XmlResolver
{
    private readonly SchemaResolver _resolver;

    /// <summary>Creates the resolver.</summary>
    /// <param name="resolver">The schema resolver of the session.</param>
    public SchemaXmlResolver(SchemaResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
    }

    /// <summary>The failures to load a referenced document, in the order they were met.</summary>
    public List<CfgeditException> Failures { get; } = [];

    /// <summary>Credentials are never sent: a schema is read from a source, not from the network.</summary>
    public override System.Net.ICredentials Credentials
    {
        set
        {
        }
    }

    /// <summary>Resolves a location against the including document's URI.</summary>
    public override Uri ResolveUri(Uri? baseUri, string? relativeUri)
    {
        if (relativeUri is null)
        {
            throw new CfgeditException("a schema location is missing") { Path = baseUri?.AbsoluteUri };
        }

        Uri? resolved = null;
        if (baseUri is null)
        {
            Uri.TryCreate(relativeUri, UriKind.Absolute, out resolved);
        }
        else
        {
            Uri.TryCreate(baseUri, relativeUri, out resolved);
        }

        return resolved ?? throw new CfgeditException($"'{relativeUri}' is not a valid schema location") { Path = baseUri?.AbsoluteUri };
    }

    /// <summary>The text of the referenced document, as a reader, or null (with the failure recorded) when it cannot be loaded.</summary>
    public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
    {
        ArgumentNullException.ThrowIfNull(absoluteUri);
        try
        {
            if (_resolver.TryLoadText(absoluteUri) is not { } loaded)
            {
                Failures.Add(new CfgeditException($"schema not found: {absoluteUri.AbsoluteUri}") { Path = absoluteUri.AbsoluteUri });
                return null;
            }

            return new StringReader(loaded.Text);
        }
        catch (CfgeditException ex)
        {
            Failures.Add(ex);
            return null;
        }
    }
}
