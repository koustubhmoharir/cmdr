using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Schema;
using Shared.Core;

namespace Cfgedit.Core.Schema;

/// <summary>
/// The XSD (XML Schema 1.0) documents of an XML document, read through the resolver and compiled once as one <see cref="XmlSchemaSet"/> by
/// .NET's <c>System.Xml.Schema</c>. The schema documents are parsed with DTD processing ignored (the W3C schemas carry a DOCTYPE that is not
/// needed), and nothing is resolved except through the resolver: <c>xs:include</c>, <c>xs:import</c> and <c>xs:redefine</c> are served by
/// <see cref="SchemaXmlResolver"/>. Compile errors make the set a <see cref="CfgeditException"/> with the URI of the document and the line and
/// column of the error. Warnings (a target namespace that is not the one the document asks for, and the schema warnings of .NET) are kept.
/// </summary>
public sealed class XsdSchemaSet
{
    // The limit on characters that entity expansion may produce while a schema is read (as for the well-formedness pass).
    private const int MaxEntityCharacters = 1_000_000;

    // The position XmlException and the schema exceptions add to their messages, and that cfgedit shows with the position of its own.
    internal static readonly Regex PositionSuffix = new(@" ?Line \d+, position \d+\.$", RegexOptions.CultureInvariant);

    private readonly List<SchemaWarning> _warnings;

    private XsdSchemaSet(XmlSchemaSet set, Uri root, List<SchemaWarning> warnings, List<string?> targetNamespaces)
    {
        Set = set;
        Root = root;
        _warnings = warnings;
        TargetNamespaces = targetNamespaces.AsReadOnly();
    }

    /// <summary>The compiled set. Validation reads it; it is not changed after compilation.</summary>
    internal XmlSchemaSet Set { get; }

    /// <summary>The URI of the first location.</summary>
    public Uri Root { get; }

    /// <summary>
    /// The target namespace of each location's schema, in load order: null for a schema with no target namespace, its namespace otherwise. Only the
    /// locations are listed, not the schemas they include or import.
    /// </summary>
    public IReadOnlyList<string?> TargetNamespaces { get; }

    /// <summary>The warnings of loading and compiling: a target namespace that is not the one the document asks for, and .NET's schema warnings.</summary>
    public IReadOnlyList<SchemaWarning> Warnings => _warnings;

    /// <summary>
    /// True when a schema text is an XML document, which is an XSD here: its first character after a byte order mark and white space is <c>&lt;</c>.
    /// Any other text is a JSON Schema (or not a schema at all).
    /// </summary>
    /// <param name="text">The schema's text, as the resolver gives it.</param>
    internal static bool IsXsdText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (char ch in text)
        {
            if (ch is '﻿' or ' ' or '\t' or '\r' or '\n')
            {
                continue;
            }

            return ch == '<';
        }

        return false;
    }

    /// <summary>
    /// Reads the locations through <paramref name="resolver"/> and compiles them as one set. A location is an XSD document; a text that is not one
    /// is refused ("an XML document needs an XSD schema").
    /// </summary>
    /// <param name="schemas">
    /// The locations, in order, each with the namespace the document asks for: the empty string for a document with no namespace (an
    /// <c>xsi:noNamespaceSchemaLocation</c>), the namespace of an <c>xsi:schemaLocation</c> pair, the root element's namespace for a schema the user
    /// picked or a catalog gave. Null when the namespace is not known, which gives no namespace warning.
    /// </param>
    /// <param name="resolver">Where the documents come from.</param>
    /// <returns>The compiled set.</returns>
    /// <exception cref="CfgeditException">
    /// A document is missing, too large or not an XSD; a document does not parse; or the set does not compile. <see cref="CfgeditException.Path"/> is
    /// the URI of the document, and Line and Column say where the error is when it is known.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="schemas"/> is empty.</exception>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static XsdSchemaSet Load(IReadOnlyList<(string? Namespace, Uri Location)> schemas, SchemaResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(schemas);
        ArgumentNullException.ThrowIfNull(resolver);
        if (schemas.Count == 0)
        {
            throw new ArgumentException("No schema location is given.", nameof(schemas));
        }

        var bridge = new SchemaXmlResolver(resolver);
        var set = new XmlSchemaSet { XmlResolver = bridge };
        var errors = new List<CfgeditException>();
        var warnings = new List<SchemaWarning>();
        var targetNamespaces = new List<string?>();
        Uri root = resolver.LoadText(schemas[0].Location).Uri;
        set.ValidationEventHandler += (_, args) => Collect(args, root, errors, warnings);

        foreach ((string? asked, Uri location) in schemas)
        {
            (Uri key, string text) = resolver.LoadText(location);
            if (!IsXsdText(text) || key.AbsolutePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                throw new CfgeditException("an XML document needs an XSD schema") { Path = key.AbsoluteUri };
            }

            XmlSchema schema = Read(key, text, errors, warnings);
            string? target = string.IsNullOrEmpty(schema.TargetNamespace) ? string.Empty : schema.TargetNamespace;
            targetNamespaces.Add(target.Length == 0 ? null : target);
            if (asked is not null && asked != target)
            {
                warnings.Add(new SchemaWarning(
                    key,
                    null,
                    null,
                    $"the schema's target namespace is {ShowNamespace(target)}, the file asks for {ShowNamespace(asked)}"));
            }

            try
            {
                set.Add(schema);
            }
            catch (XmlSchemaException ex)
            {
                errors.Add(ToException(ex, key));
            }
        }

        try
        {
            set.Compile();
        }
        catch (XmlSchemaException ex)
        {
            errors.Add(ToException(ex, root));
        }

        if (bridge.Failures.Count > 0)
        {
            throw bridge.Failures[0];
        }

        if (errors.Count > 0)
        {
            throw errors[0];
        }

        return new XsdSchemaSet(set, root, warnings, targetNamespaces);
    }

    // The schema document, read with DTD processing ignored and the entity cap. A document that does not parse is a CfgeditException at its position.
    private static XmlSchema Read(Uri key, string text, List<CfgeditException> errors, List<SchemaWarning> warnings)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersFromEntities = MaxEntityCharacters,
            CheckCharacters = true,
        };
        try
        {
            using XmlReader reader = XmlReader.Create(new StringReader(text), settings, key.AbsoluteUri);
            XmlSchema? schema = XmlSchema.Read(reader, (_, args) => Collect(args, key, errors, warnings));
            return schema ?? throw new CfgeditException("the schema cannot be read") { Path = key.AbsoluteUri };
        }
        catch (XmlException ex)
        {
            throw new CfgeditException(PositionSuffix.Replace(ex.Message, string.Empty), ex)
            {
                Path = key.AbsoluteUri,
                Line = ex.LineNumber > 0 ? ex.LineNumber : null,
                Column = ex.LinePosition > 0 ? ex.LinePosition : null,
            };
        }
    }

    // A schema event: an error is kept for the load to throw, a warning is kept as a warning. The URI is the document the event is about.
    private static void Collect(ValidationEventArgs args, Uri fallback, List<CfgeditException> errors, List<SchemaWarning> warnings)
    {
        Uri location = SourceOf(args, fallback);
        int? line = args.Exception is { LineNumber: > 0 } ex ? ex.LineNumber : null;
        int? column = args.Exception is { LinePosition: > 0 } pos ? pos.LinePosition : null;
        string message = PositionSuffix.Replace(args.Message, string.Empty);
        if (args.Severity == XmlSeverityType.Warning)
        {
            warnings.Add(new SchemaWarning(location, line, column, message));
            return;
        }

        errors.Add(new CfgeditException(message, args.Exception) { Path = location.AbsoluteUri, Line = line, Column = column });
    }

    private static CfgeditException ToException(XmlSchemaException ex, Uri fallback)
    {
        Uri location = SourceOf(ex, fallback);
        return new CfgeditException(PositionSuffix.Replace(ex.Message, string.Empty), ex)
        {
            Path = location.AbsoluteUri,
            Line = ex.LineNumber > 0 ? ex.LineNumber : null,
            Column = ex.LinePosition > 0 ? ex.LinePosition : null,
        };
    }

    private static Uri SourceOf(ValidationEventArgs args, Uri fallback) =>
        args.Exception is { } ex ? SourceOf(ex, fallback) : fallback;

    private static Uri SourceOf(XmlSchemaException ex, Uri fallback) =>
        !string.IsNullOrEmpty(ex.SourceUri) && Uri.TryCreate(ex.SourceUri, UriKind.Absolute, out Uri? source) ? source : fallback;

    private static string ShowNamespace(string ns) => ns.Length == 0 ? "no namespace" : ns;
}
