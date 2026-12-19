using System.Collections.Frozen;
using System.Text;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The schemas cfgedit embeds: the JSON Schema meta-schemas of draft-04, -06, -07, 2019-09 and 2020-12, with the vocabulary
/// meta-schemas of 2019-09 and 2020-12, the W3C XML namespace schema (<c>xml.xsd</c>), and the repository's cfgedit settings, cmdr
/// configuration, logvu configuration, dbx configuration and cleanup configuration schemas under their <c>$id</c>. They are read from this assembly's
/// resources and never touch the network. A URI is
/// served only in its canonical spelling (with or without the empty fragment); other spellings are not embedded.
/// </summary>
public sealed class EmbeddedSchemaSource : ISchemaSource
{
    // Canonical document URI → the file name of its resource (LogicalName Cfgedit.Core.Schema.Embedded.<file name>).
    private static readonly FrozenDictionary<string, string> ResourceByUri = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["http://json-schema.org/draft-04/schema"] = "draft-04.json",
        ["http://json-schema.org/draft-06/schema"] = "draft-06.json",
        ["http://json-schema.org/draft-07/schema"] = "draft-07.json",
        ["https://json-schema.org/draft/2019-09/schema"] = "2019-09.json",
        ["https://json-schema.org/draft/2019-09/meta/core"] = "2019-09-meta-core.json",
        ["https://json-schema.org/draft/2019-09/meta/applicator"] = "2019-09-meta-applicator.json",
        ["https://json-schema.org/draft/2019-09/meta/validation"] = "2019-09-meta-validation.json",
        ["https://json-schema.org/draft/2019-09/meta/meta-data"] = "2019-09-meta-meta-data.json",
        ["https://json-schema.org/draft/2019-09/meta/format"] = "2019-09-meta-format.json",
        ["https://json-schema.org/draft/2019-09/meta/content"] = "2019-09-meta-content.json",
        ["https://json-schema.org/draft/2020-12/schema"] = "2020-12.json",
        ["https://json-schema.org/draft/2020-12/meta/core"] = "2020-12-meta-core.json",
        ["https://json-schema.org/draft/2020-12/meta/applicator"] = "2020-12-meta-applicator.json",
        ["https://json-schema.org/draft/2020-12/meta/unevaluated"] = "2020-12-meta-unevaluated.json",
        ["https://json-schema.org/draft/2020-12/meta/validation"] = "2020-12-meta-validation.json",
        ["https://json-schema.org/draft/2020-12/meta/meta-data"] = "2020-12-meta-meta-data.json",
        ["https://json-schema.org/draft/2020-12/meta/format-annotation"] = "2020-12-meta-format-annotation.json",
        ["https://json-schema.org/draft/2020-12/meta/format-assertion"] = "2020-12-meta-format-assertion.json",
        ["https://json-schema.org/draft/2020-12/meta/content"] = "2020-12-meta-content.json",
        ["http://www.w3.org/2001/xml.xsd"] = "xml.xsd",
        ["https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cfgedit-settings.schema.json"] = "cfgedit-settings.schema.json",
        ["https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cmdr-config.schema.json"] = "cmdr-config.schema.json",
        ["https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/logvu-config.schema.json"] = "logvu-config.schema.json",
        ["https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/dbx-config.schema.json"] = "dbx-config.schema.json",
        ["https://raw.githubusercontent.com/koustubhmoharir/cmdr/main/schemas/cleanup-config.schema.json"] = "cleanup-config.schema.json",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private const string ResourcePrefix = "Cfgedit.Core.Schema.Embedded.";

    /// <summary>The text of an embedded schema, or null when the URI is not one of the embedded documents.</summary>
    /// <param name="uri">The absolute URI of the document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="uri"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="uri"/> is not absolute.</exception>
    public string? Load(Uri uri)
    {
        Uri key = SchemaUris.DocumentKey(uri);
        if (!ResourceByUri.TryGetValue(key.AbsoluteUri, out string? fileName))
        {
            return null;
        }

        using Stream stream = typeof(EmbeddedSchemaSource).Assembly.GetManifestResourceStream(ResourcePrefix + fileName)
            ?? throw new InvalidOperationException($"The embedded schema resource '{fileName}' is missing from the assembly.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
