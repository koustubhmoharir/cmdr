using System.Globalization;
using System.Text;

namespace Cfgedit.Core.Schema;

/// <summary>Writes an <see cref="Instance"/> as compact JSON text.</summary>
public static class InstanceWriter
{
    /// <summary>
    /// The compact JSON of the value. Strings escape only what JSON requires: <c>"</c>, <c>\</c> and the control characters (<c>\b \f \n \r \t</c>,
    /// and <c>\u00XX</c> for the rest). Every other character is written as it is. An object writes every member, duplicates included,
    /// in document order.
    /// </summary>
    /// <remarks>
    /// A number is written as its source text when that text is strict JSON. A JSON5 form (hex, a leading <c>+</c>, a leading or trailing
    /// <c>.</c>) is written as <see cref="JsonNumber.ToString"/>, which is strict JSON. A non-finite number has no JSON form at all, so
    /// writing it throws; the instances this writer serves are schemas and values from documents, and a JSON document cannot hold
    /// <c>Infinity</c> or <c>NaN</c>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The value contains a non-finite number, which JSON cannot write.</exception>
    public static string ToJson(Instance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var text = new StringBuilder();
        Write(text, instance);
        return text.ToString();
    }

    // Recursion follows the nesting of the instance, which the parser caps at JsonDocument.MaxDepth.
    private static void Write(StringBuilder text, Instance value)
    {
        switch (value.Kind)
        {
            case InstanceKind.Object:
                text.Append('{');
                for (int index = 0; index < value.Members.Count; index++)
                {
                    if (index > 0)
                    {
                        text.Append(',');
                    }

                    WriteString(text, value.Members[index].Key);
                    text.Append(':');
                    Write(text, value.Members[index].Value);
                }

                text.Append('}');
                break;
            case InstanceKind.Array:
                text.Append('[');
                for (int index = 0; index < value.Items.Count; index++)
                {
                    if (index > 0)
                    {
                        text.Append(',');
                    }

                    Write(text, value.Items[index]);
                }

                text.Append(']');
                break;
            case InstanceKind.String:
                WriteString(text, value.String!);
                break;
            case InstanceKind.Number:
                text.Append(NumberText(value));
                break;
            case InstanceKind.Boolean:
                text.Append(value.Boolean ? "true" : "false");
                break;
            case InstanceKind.Null:
                text.Append("null");
                break;
            default:
                throw new InvalidOperationException("Unknown instance kind: " + value.Kind);
        }
    }

    private static string NumberText(Instance value)
    {
        string source = value.NumberText!;
        if (IsStrictJsonNumber(source))
        {
            return source;
        }

        if (!value.Number.IsFinite)
        {
            throw new InvalidOperationException($"The number {source} has no JSON form.");
        }

        return value.Number.ToString();
    }

    // The JSON grammar for a number: -? (0 | [1-9][0-9]*) (. [0-9]+)? ([eE] [+-]? [0-9]+)?
    private static bool IsStrictJsonNumber(string text)
    {
        int index = 0;
        if (index < text.Length && text[index] == '-')
        {
            index++;
        }

        if (index >= text.Length || !char.IsAsciiDigit(text[index]))
        {
            return false;
        }

        if (text[index] == '0')
        {
            index++;
        }
        else
        {
            while (index < text.Length && char.IsAsciiDigit(text[index]))
            {
                index++;
            }
        }

        if (index < text.Length && text[index] == '.')
        {
            index++;
            if (index >= text.Length || !char.IsAsciiDigit(text[index]))
            {
                return false;
            }

            while (index < text.Length && char.IsAsciiDigit(text[index]))
            {
                index++;
            }
        }

        if (index < text.Length && (text[index] == 'e' || text[index] == 'E'))
        {
            index++;
            if (index < text.Length && (text[index] == '+' || text[index] == '-'))
            {
                index++;
            }

            if (index >= text.Length || !char.IsAsciiDigit(text[index]))
            {
                return false;
            }

            while (index < text.Length && char.IsAsciiDigit(text[index]))
            {
                index++;
            }
        }

        return index == text.Length;
    }

    private static void WriteString(StringBuilder text, string value)
    {
        text.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"':
                    text.Append("\\\"");
                    break;
                case '\\':
                    text.Append("\\\\");
                    break;
                case '\b':
                    text.Append("\\b");
                    break;
                case '\f':
                    text.Append("\\f");
                    break;
                case '\n':
                    text.Append("\\n");
                    break;
                case '\r':
                    text.Append("\\r");
                    break;
                case '\t':
                    text.Append("\\t");
                    break;
                default:
                    if (c < 0x20)
                    {
                        text.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        text.Append(c);
                    }

                    break;
            }
        }

        text.Append('"');
    }
}
