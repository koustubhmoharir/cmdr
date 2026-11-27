using System.Text;

namespace Cfgedit.Core.Schema;

/// <summary>
/// A path built one segment at a time and written as a JSON pointer only when a message or an error needs it. Used for both the
/// evaluation path (keyword names) and the instance location. Children share their parents, so a step costs one small object.
/// </summary>
internal sealed class JsonPath
{
    /// <summary>The empty path, which is the root.</summary>
    public static readonly JsonPath Root = new(null, null);

    private readonly JsonPath? _parent;
    private readonly string? _segment;

    private JsonPath(JsonPath? parent, string? segment)
    {
        _parent = parent;
        _segment = segment;
    }

    /// <summary>The path of one segment below this one.</summary>
    public JsonPath Child(string segment) => new(this, segment);

    /// <summary>The path of one array index below this one.</summary>
    public JsonPath Child(int index) => new(this, index.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>The JSON pointer of the path, escaped; <c>""</c> for the root.</summary>
    public override string ToString()
    {
        if (_parent is null)
        {
            return "";
        }

        var segments = new List<string>();
        for (JsonPath? current = this; current?._parent is not null; current = current._parent)
        {
            segments.Add(current._segment!);
        }

        var text = new StringBuilder();
        for (int index = segments.Count - 1; index >= 0; index--)
        {
            text.Append('/').Append(SchemaPointer.Escape(segments[index]));
        }

        return text.ToString();
    }
}
