using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// A folder of schema files for one test, removed when it is disposed, and the schema texts the XSD tests share. The texts are written out in the
/// tests; nothing here computes an expected result.
/// </summary>
internal sealed class XsdFolder : IDisposable
{
    public XsdFolder()
    {
        Folder = Path.Combine(Path.GetTempPath(), "cfgedit-xsd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
    }

    /// <summary>The folder's path.</summary>
    public string Folder { get; }

    /// <summary>Writes a file in the folder and returns its path.</summary>
    public string Write(string name, string text)
    {
        string path = Path.Combine(Folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>The file URI of a file in the folder.</summary>
    public Uri Uri(string name) => new(Path.Combine(Folder, name));

    /// <summary>A resolver over the embedded documents and the files, as a session has.</summary>
    public static SchemaResolver Resolver() => new([new EmbeddedSchemaSource(), new FileSchemaSource()]);

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(Folder))
        {
            Directory.Delete(Folder, recursive: true);
        }
    }
}

/// <summary>The schema texts and the XML format the XSD tests use.</summary>
internal static class XsdTestSupport
{
    /// <summary>The XML format.</summary>
    public static readonly IConfigFormat Xml = Formats.FromName("xml")!;

    /// <summary>The JSON format, for the mismatch tests.</summary>
    public static readonly IConfigFormat Json = Formats.FromName("json")!;

    /// <summary>
    /// A schema with no target namespace. <c>config</c> has a <c>server</c> with a required <c>port</c> (an int of at most 65535), an optional
    /// <c>name</c> (a string), an optional <c>count</c> (an int, text-only) and an optional <c>extra</c> whose content is lax.
    /// </summary>
    public const string ConfigSchema = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" elementFormDefault="qualified">
          <xs:element name="config">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="server">
                  <xs:complexType>
                    <xs:attribute name="port" use="required">
                      <xs:simpleType>
                        <xs:restriction base="xs:int">
                          <xs:maxInclusive value="65535"/>
                        </xs:restriction>
                      </xs:simpleType>
                    </xs:attribute>
                  </xs:complexType>
                </xs:element>
                <xs:element name="name" type="xs:string" minOccurs="0"/>
                <xs:element name="count" type="xs:int" minOccurs="0"/>
                <xs:element name="extra" minOccurs="0">
                  <xs:complexType>
                    <xs:sequence>
                      <xs:any processContents="lax" minOccurs="0" maxOccurs="unbounded"/>
                    </xs:sequence>
                  </xs:complexType>
                </xs:element>
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    /// <summary>A schema that is not an XSD: a JSON Schema, for the mismatch tests.</summary>
    public const string JsonSchemaText = "{ \"type\": \"object\" }";
}
