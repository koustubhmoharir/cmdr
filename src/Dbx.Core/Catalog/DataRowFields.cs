using System.Data;
using System.Globalization;

namespace Dbx.Core.Catalog;

/// <summary>
/// Reads the fields of the rows of a schema collection. Providers name the same field differently (<c>TABLE_SCHEMA</c>,
/// <c>table_schema</c>, the ODBC <c>TABLE_SCHEM</c>), so a field is found by a list of spellings: the first spelling that names a
/// column wins, ignoring case. A missing column gives null, and a database null gives null.
/// </summary>
internal static class DataRowFields
{
    /// <summary>The column of the table with the first of the given spellings, ignoring case; null when none has one.</summary>
    /// <param name="table">The table to search.</param>
    /// <param name="spellings">The spellings, most preferred first.</param>
    public static DataColumn? Find(DataTable table, params string[] spellings)
    {
        foreach (string spelling in spellings)
        {
            foreach (DataColumn column in table.Columns)
            {
                if (column.ColumnName.Equals(spelling, StringComparison.OrdinalIgnoreCase))
                {
                    return column;
                }
            }
        }

        return null;
    }

    /// <summary>The field as text; a value that is not text is written in invariant culture. Null for a missing column or a database null.</summary>
    /// <param name="row">The row.</param>
    /// <param name="column">The column, from <see cref="Find"/>; null when the table has no such field.</param>
    public static string? Text(DataRow row, DataColumn? column)
    {
        if (column is null)
        {
            return null;
        }

        object value = row[column];
        return value switch
        {
            DBNull => null,
            string text => text,
            _ => Convert.ToString(value, CultureInfo.InvariantCulture),
        };
    }

    /// <summary>
    /// The field only when the database stores it as text. ODBC's <c>DATA_TYPE</c> is a number, which is not a type name.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="column">The column; null when the table has no such field.</param>
    public static string? TextOnly(DataRow row, DataColumn? column) => column is null ? null : row[column] as string;

    /// <summary>The field as an integer, or null for a missing column, a database null or a value that is not a whole number.</summary>
    /// <param name="row">The row.</param>
    /// <param name="column">The column; null when the table has no such field.</param>
    public static long? Integer(DataRow row, DataColumn? column)
    {
        if (column is null)
        {
            return null;
        }

        object value = row[column];
        switch (value)
        {
            case DBNull:
                return null;
            case string text:
                return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) ? parsed : null;
            case byte or sbyte or short or ushort or int or uint or long:
                return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            default:
                return null;
        }
    }

    /// <summary>
    /// The field as a truth value: a bool as it is, <c>YES</c> or <c>NO</c> as text, and 0 or 1 as the ODBC integers. Other values
    /// (ODBC's 2, unknown) give null.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="column">The column; null when the table has no such field.</param>
    public static bool? Flag(DataRow row, DataColumn? column)
    {
        if (column is null)
        {
            return null;
        }

        object value = row[column];
        if (value is bool flag)
        {
            return flag;
        }

        if (value is string text)
        {
            if (text.Equals("YES", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (text.Equals("NO", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        long? number = Integer(row, column);
        if (number == 0)
        {
            return false;
        }

        return number == 1 ? true : null;
    }

    /// <summary>The rows of a table that belong to an object: the name matches, and the schema too when both sides have one.</summary>
    /// <param name="table">The table, such as <c>Columns</c>.</param>
    /// <param name="obj">The object.</param>
    /// <returns>The matching rows, in the table's order.</returns>
    public static List<DataRow> ForObject(DataTable table, CatalogObjectRef obj)
    {
        DataColumn? schema = Find(table, "TABLE_SCHEMA", "TABLE_SCHEM", "TABLE_OWNER", "OWNER", "SCHEMA_NAME");
        DataColumn? name = Find(table, "TABLE_NAME");
        var rows = new List<DataRow>();
        if (name is null)
        {
            return rows;
        }

        foreach (DataRow row in table.Rows)
        {
            if (!string.Equals(Text(row, name), obj.Name, StringComparison.Ordinal))
            {
                continue;
            }

            if (obj.Schema is null || schema is null || string.Equals(Text(row, schema), obj.Schema, StringComparison.Ordinal))
            {
                rows.Add(row);
            }
        }

        return rows;
    }
}
