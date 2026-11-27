namespace Cfgedit.Core.Schema;

/// <summary>Builds the schema compile errors: a <see cref="CfgeditException"/> with the document URI and the keyword's line and column.</summary>
internal static class SchemaFailure
{
    /// <summary>
    /// The error for a bad keyword of <paramref name="schemaObject"/>. The position is the keyword's key (the last member with that key),
    /// or the object's start when the object has no such key.
    /// </summary>
    public static CfgeditException At(SchemaDocument document, Instance schemaObject, string keyword, string message)
    {
        int offset = KeyOffset(schemaObject, keyword);
        (int line, int column) = document.PositionOf(offset);
        return new CfgeditException($"{keyword} {message}")
        {
            Path = document.Uri.AbsoluteUri,
            Line = line,
            Column = column,
        };
    }

    /// <summary>
    /// The warning for a keyword of <paramref name="schemaObject"/>, which sits at <paramref name="pointer"/> in <paramref name="document"/>.
    /// The position is the keyword's key, as for <see cref="At"/>.
    /// </summary>
    public static SchemaWarning Warning(SchemaDocument document, string pointer, Instance schemaObject, string keyword, string message)
    {
        int offset = KeyOffset(schemaObject, keyword);
        (int line, int column) = document.PositionOf(offset);
        var location = new Uri(document.Uri.AbsoluteUri + "#" + SchemaPointer.ToUriFragment(SchemaPointer.Append(pointer, keyword)));
        return new SchemaWarning(location, line, column, $"{keyword} {message}");
    }

    /// <summary>The error for a reference that names nothing in a document.</summary>
    public static CfgeditException NotFound(string uri) =>
        new($"schema reference not found: {uri}") { Path = uri };

    private static int KeyOffset(Instance schemaObject, string keyword)
    {
        if (schemaObject.Kind == InstanceKind.Object)
        {
            IReadOnlyList<InstanceMember> members = schemaObject.Members;
            for (int index = members.Count - 1; index >= 0; index--)
            {
                if (members[index].Key == keyword)
                {
                    return members[index].KeyStart;
                }
            }
        }

        return schemaObject.Start;
    }
}
