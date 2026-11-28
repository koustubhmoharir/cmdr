using System.Xml;
using System.Xml.Schema;
using Cfgedit.Core.Model;
using Shared.Core;

namespace Cfgedit.Core.Schema;

/// <summary>
/// Checks an XML document against its <see cref="XsdSchemaSet"/> with <see cref="XmlReader"/> in schema validation, and places each
/// <see cref="ValidationEventArgs"/> on the document tree. The reader gets the set and nothing else: <c>ProcessSchemaLocation</c> and
/// <c>ProcessInlineSchema</c> are off, so schemas come only from the association, and external resolution is off, as in the well-formedness pass.
/// </summary>
/// <remarks>
/// <para>
/// Placement. .NET reports an event at the position of the node it is about: an element at its name, an attribute at its name, text at its first
/// character, an end tag at its name. The index maps every such position in the tree (element name, end name, attribute name and value, text) to its
/// node and part. A position that starts such a part is that part. Otherwise the event goes to the closest part that starts before it: an error in a
/// text-only element's content, which .NET reports at the end tag, is on the element's text. One rule moves an event from an attribute's name to its
/// value: an event whose message is <c>The 'x' attribute is invalid</c> is about the value, which is what is invalid. Every other event stays where
/// .NET reports it.
/// </para>
/// <para>
/// Messages are .NET's, with the position suffix and the final period removed. Diagnostics come in document order (the start of the placed part),
/// errors before warnings at one place, then by message, as for JSON. Each one has an empty instance and keyword location: XSD has neither.
/// </para>
/// </remarks>
internal static class XsdValidation
{
    /// <summary>The diagnostics of a document, in document order, placed on its tree.</summary>
    /// <param name="document">The parsed document. Its text is the one the reader reads.</param>
    /// <param name="schemas">The compiled schemas.</param>
    /// <exception cref="CfgeditException">The reader fails on the text, which the well-formedness pass has already read: this is an internal error.</exception>
    public static IReadOnlyList<SchemaDiagnostic> Validate(ConfigDocument document, XsdSchemaSet schemas)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(schemas);
        var events = new List<ValidationEventArgs>();
        var settings = new XmlReaderSettings
        {
            ValidationType = ValidationType.Schema,
            ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings | XmlSchemaValidationFlags.ProcessIdentityConstraints,
            Schemas = schemas.Set,
            DtdProcessing = DtdProcessing.Parse,
            XmlResolver = null,
            MaxCharactersFromEntities = 1_000_000,
            IgnoreWhitespace = false,
            IgnoreComments = false,
            IgnoreProcessingInstructions = false,
            CheckCharacters = true,
        };
        settings.ValidationEventHandler += (_, args) => events.Add(args);

        try
        {
            using XmlReader reader = XmlReader.Create(new StringReader(document.Source.Text), settings);
            while (reader.Read())
            {
            }
        }
        catch (XmlException ex)
        {
            throw new CfgeditException(XsdSchemaSet.PositionSuffix.Replace(ex.Message, string.Empty), ex)
            {
                Path = schemas.Root.AbsoluteUri,
                Line = ex.LineNumber > 0 ? ex.LineNumber : null,
                Column = ex.LinePosition > 0 ? ex.LinePosition : null,
            };
        }

        var index = PlacementIndex.Build(document);
        var placed = new List<(int Offset, SchemaDiagnostic Diagnostic)>();
        foreach (ValidationEventArgs args in events)
        {
            placed.Add(Place(args, index));
        }

        // Errors (severity 0) come before warnings (1) at one place. The sort is stable, so equal items keep the reader's order.
        return placed
            .OrderBy(item => item.Offset)
            .ThenBy(item => item.Diagnostic.Severity)
            .ThenBy(item => item.Diagnostic.Message, StringComparer.Ordinal)
            .Select(item => item.Diagnostic)
            .ToList();
    }

    // The diagnostic of one event, and the offset of the part it is placed on (0 when it is not placed on any node).
    private static (int Offset, SchemaDiagnostic Diagnostic) Place(ValidationEventArgs args, PlacementIndex index)
    {
        string message = XsdSchemaSet.PositionSuffix.Replace(args.Message, string.Empty);
        if (message.EndsWith('.'))
        {
            message = message[..^1];
        }

        SchemaSeverity severity = args.Severity == XmlSeverityType.Warning ? SchemaSeverity.Warning : SchemaSeverity.Error;
        Site? site = args.Exception is { LineNumber: > 0 } ex ? index.Find(ex.LineNumber, ex.LinePosition) : null;
        if (site is { Part: PartKind.AttributeName } attribute && message.StartsWith($"The '{attribute.Name}' attribute is invalid", StringComparison.Ordinal))
        {
            site = attribute.Alternate ?? site;
        }

        var diagnostic = new SchemaDiagnostic(
            site?.Node,
            site?.Part,
            severity,
            message,
            string.Empty,
            string.Empty,
            site?.AttributeIndex ?? -1);
        return (site?.Offset ?? 0, diagnostic);
    }

    /// <summary>A part of the tree that a reader position can name: its node, its kind, its attribute index, its start and the part it moves to.</summary>
    /// <param name="Name">The element's or the attribute's name, as the document writes it.</param>
    /// <param name="Offset">The offset of the part's first character in the text.</param>
    /// <param name="Line">The 1-based line of the offset.</param>
    /// <param name="Column">The 1-based UTF-16 column of the offset.</param>
    /// <param name="Node">The node.</param>
    /// <param name="Part">The part's kind.</param>
    /// <param name="AttributeIndex">The attribute's index for an attribute part, else -1.</param>
    /// <param name="Alternate">The part an event on this one moves to (an attribute's value for an attribute's name), or null.</param>
    private sealed record Site(string Name, int Offset, int Line, int Column, NodePath Node, PartKind Part, int AttributeIndex, Site? Alternate);

    /// <summary>The sites of a document, looked up by a reader position: the exact site, else the closest one before the position.</summary>
    private sealed class PlacementIndex
    {
        private readonly Dictionary<(int Line, int Column), Site> _exact;
        private readonly List<Site> _sorted;

        private PlacementIndex(List<Site> sites)
        {
            _sorted = sites;
            _exact = [];
            foreach (Site site in sites)
            {
                _exact.TryAdd((site.Line, site.Column), site);
            }
        }

        public static PlacementIndex Build(ConfigDocument document)
        {
            var sites = new List<Site>();
            foreach (DocNode child in document.Root.Children)
            {
                Collect(document, child, sites);
            }

            sites.Sort((left, right) => left.Offset.CompareTo(right.Offset));
            return new PlacementIndex(sites);
        }

        /// <summary>The site at a 1-based line and column: the exact one, else the closest one that starts before it, else null.</summary>
        public Site? Find(int line, int column)
        {
            if (_exact.TryGetValue((line, column), out Site? exact))
            {
                return exact;
            }

            // The last site that starts before the position: a binary search over the sites in document order.
            int low = 0;
            int high = _sorted.Count - 1;
            Site? found = null;
            while (low <= high)
            {
                int middle = low + ((high - low) / 2);
                Site site = _sorted[middle];
                if (site.Line < line || (site.Line == line && site.Column < column))
                {
                    found = site;
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }

            return found;
        }

        private static void Collect(ConfigDocument document, DocNode node, List<Site> sites)
        {
            var attributeValues = new Dictionary<int, Site>();
            foreach (DocPart part in node.Parts)
            {
                if (part.Kind is PartKind.Text)
                {
                    sites.Add(Make(document, part.Value, part.Start, node, PartKind.Text, -1, null));
                }
                else if (part.Kind is PartKind.AttributeValue)
                {
                    Site value = Make(document, part.Value, part.Start, node, PartKind.AttributeValue, part.AttributeIndex, null);
                    attributeValues[part.AttributeIndex] = value;
                    sites.Add(value);
                }
            }

            foreach (DocPart part in node.Parts)
            {
                if (part.Kind is PartKind.ElementName)
                {
                    sites.Add(Make(document, part.Value, part.Start, node, PartKind.ElementName, -1, null));
                }
                else if (part.Kind is PartKind.AttributeName)
                {
                    attributeValues.TryGetValue(part.AttributeIndex, out Site? value);
                    sites.Add(Make(document, part.Value, part.Start, node, PartKind.AttributeName, part.AttributeIndex, value));
                }
            }

            foreach (DocPart part in node.EndParts)
            {
                if (part.Kind is PartKind.EndName)
                {
                    sites.Add(Make(document, part.Value, part.Start, node, PartKind.EndName, -1, null));
                }
            }

            foreach (DocNode child in node.Children)
            {
                Collect(document, child, sites);
            }
        }

        private static Site Make(ConfigDocument document, string name, int offset, DocNode node, PartKind part, int attributeIndex, Site? alternate)
        {
            LinePosition position = document.Source.GetPosition(offset);
            return new Site(name, offset, position.Line, position.Column, node.Path, part, attributeIndex, alternate);
        }
    }
}
