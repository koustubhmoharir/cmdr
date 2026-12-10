using System.Text;
using Dbx.Core.Language;

namespace Dbx.Core.Catalog;

/// <summary>
/// The statements of a table, written from its details for the editor: a select, an insert, an update and a delete. Each value is a
/// <c>null</c> placeholder, and each column's type is in a comment beside it. The table is named with its schema when it has one, and
/// the names are spelled as <see cref="SqlNames.Identifier"/> gives them.
/// </summary>
/// <remarks>
/// The text is a dbx SQL template (<see cref="Templates.SqlTemplate"/>), so every <c>{{</c> in it is written <c>\{{</c>: a name or a
/// default expression that holds <c>{{</c> stays literal text. The statements have no trailing semicolon and no trailing line break.
/// </remarks>
public static class StatementScripts
{
    /// <summary>The indent of a statement's lines, in spaces.</summary>
    private const string Indent = "    ";

    /// <summary>
    /// A select of every column, from the table under an alias, with a commented where and order by on the primary key.
    /// </summary>
    /// <param name="details">The details of the table; its columns must be known.</param>
    /// <param name="dialect">The dialect of the text; null for a provider without a known dialect.</param>
    /// <returns>The statement's text.</returns>
    /// <exception cref="ArgumentException">The catalog did not list the table's columns.</exception>
    public static string Select(CatalogDetails details, SqlDialectKind? dialect)
    {
        IReadOnlyList<CatalogColumn> columns = Columns(details);
        IReadOnlyList<CatalogKeyColumn> key = CatalogPrimaryKey.Columns(details);
        string alias = Alias(details.Ref.Name, dialect);
        var lines = new List<string> { "select" };
        for (int i = 0; i < columns.Count; i++)
        {
            lines.Add(Indent + alias + "." + SqlNames.Identifier(columns[i].Name, dialect) + (i < columns.Count - 1 ? "," : string.Empty));
        }

        if (columns.Count == 0)
        {
            // A table with no column the catalog lists: select them all.
            lines.Add(Indent + "*");
        }

        lines.Add("from " + Table(details.Ref, dialect) + " " + alias);
        if (key.Count > 0)
        {
            lines.Add("-- where");
            for (int i = 0; i < key.Count; i++)
            {
                lines.Add("-- " + Indent + (i == 0 ? string.Empty : "and ") + alias + "." + SqlNames.Identifier(key[i].Name, dialect) + " = null");
            }

            lines.Add("-- order by");
            lines.Add("-- " + Indent + string.Join(", ", key.Select(column => alias + "." + SqlNames.Identifier(column.Name, dialect)
                + (column.Descending == true ? " desc" : string.Empty))));
        }

        return Finish(lines);
    }

    /// <summary>
    /// An insert of the columns that the database does not generate, with a <c>null</c> for each value and its column's type in a
    /// comment. A table whose columns are all generated gets <c>default values</c>.
    /// </summary>
    /// <param name="details">The details of the table; its columns must be known.</param>
    /// <param name="dialect">The dialect of the text; null for a provider without a known dialect.</param>
    /// <returns>The statement's text.</returns>
    /// <exception cref="ArgumentException">The catalog did not list the table's columns.</exception>
    public static string Insert(CatalogDetails details, SqlDialectKind? dialect)
    {
        IReadOnlyList<CatalogColumn> columns = Columns(details);
        string table = Table(details.Ref, dialect);
        List<CatalogColumn> inserted = columns.Where(column => column.Generation is null).ToList();
        if (inserted.Count == 0)
        {
            return Finish(["insert into " + table + " default values"]);
        }

        var lines = new List<string> { "insert into " + table + " (" };
        for (int i = 0; i < inserted.Count; i++)
        {
            lines.Add(Indent + SqlNames.Identifier(inserted[i].Name, dialect) + (i < inserted.Count - 1 ? "," : string.Empty));
        }

        lines.Add(") values (");
        for (int i = 0; i < inserted.Count; i++)
        {
            // The comments line up after "null," (the last value has a space where the comma is).
            string value = i < inserted.Count - 1 ? "null, -- " : "null  -- ";
            lines.Add(Indent + value + Describe(inserted[i], includeName: true));
        }

        lines.Add(")");
        return Finish(lines);
    }

    /// <summary>
    /// An update that sets each column that is neither a key column nor generated, with the key columns in the where. The set
    /// values and their comments are aligned.
    /// </summary>
    /// <param name="details">The details of the table; its columns must be known.</param>
    /// <param name="dialect">The dialect of the text; null for a provider without a known dialect.</param>
    /// <returns>The statement's text.</returns>
    /// <exception cref="ArgumentException">The catalog did not list the table's columns.</exception>
    public static string Update(CatalogDetails details, SqlDialectKind? dialect)
    {
        IReadOnlyList<CatalogColumn> columns = Columns(details);
        IReadOnlyList<CatalogKeyColumn> key = CatalogPrimaryKey.Columns(details);
        List<CatalogColumn> settable = columns.Where(column => !IsKeyColumn(column, key) && column.Generation is null).ToList();
        var lines = new List<string> { "update " + Table(details.Ref, dialect), "set" };
        if (settable.Count == 0)
        {
            lines.Add(Indent + "-- no column to set");
        }
        else
        {
            var items = new List<(string Text, string Comment)>();
            for (int i = 0; i < settable.Count; i++)
            {
                string text = SqlNames.Identifier(settable[i].Name, dialect) + " = null" + (i < settable.Count - 1 ? "," : string.Empty);
                items.Add((text, Describe(settable[i], includeName: false)));
            }

            int width = items.Max(item => item.Text.Length);
            foreach ((string text, string comment) in items)
            {
                lines.Add(Indent + text.PadRight(width) + " -- " + comment);
            }
        }

        AddWhere(lines, key, columns, dialect);
        return Finish(lines);
    }

    /// <summary>
    /// A delete of the rows that the primary key gives, with the key columns in the where.
    /// </summary>
    /// <param name="details">The details of the table; its columns must be known.</param>
    /// <param name="dialect">The dialect of the text; null for a provider without a known dialect.</param>
    /// <returns>The statement's text.</returns>
    /// <exception cref="ArgumentException">The catalog did not list the table's columns.</exception>
    public static string Delete(CatalogDetails details, SqlDialectKind? dialect)
    {
        IReadOnlyList<CatalogColumn> columns = Columns(details);
        IReadOnlyList<CatalogKeyColumn> key = CatalogPrimaryKey.Columns(details);
        var lines = new List<string> { "delete from " + Table(details.Ref, dialect) };
        AddWhere(lines, key, columns, dialect);
        return Finish(lines);
    }

    /// <summary>
    /// Adds the where clause on the key columns: one condition per key column with its type in a comment, the comments aligned. With
    /// no primary key, a condition that the author writes.
    /// </summary>
    /// <param name="lines">The lines of the statement, to which the clause is added.</param>
    /// <param name="key">The primary key's columns.</param>
    /// <param name="columns">The table's columns, which give the types.</param>
    /// <param name="dialect">The dialect of the text.</param>
    private static void AddWhere(List<string> lines, IReadOnlyList<CatalogKeyColumn> key, IReadOnlyList<CatalogColumn> columns, SqlDialectKind? dialect)
    {
        lines.Add("where");
        if (key.Count == 0)
        {
            lines.Add(Indent + "1 = 0 -- no primary key: write the condition");
            return;
        }

        var items = new List<(string Text, string? Comment)>();
        for (int i = 0; i < key.Count; i++)
        {
            CatalogColumn? column = columns.FirstOrDefault(found => found.Name == key[i].Name);
            string text = (i == 0 ? string.Empty : "and ") + SqlNames.Identifier(key[i].Name, dialect) + " = null";
            items.Add((text, column is null ? null : OneLine(column.DataType)));
        }

        // A key column the columns do not list has no comment, so it is not aligned.
        int width = items.Where(item => item.Comment is not null).Select(item => item.Text.Length).DefaultIfEmpty(0).Max();
        foreach ((string text, string? comment) in items)
        {
            lines.Add(Indent + (comment is null ? text : text.PadRight(width) + " -- " + comment));
        }
    }

    /// <summary>
    /// The columns of the table, which every statement needs.
    /// </summary>
    /// <param name="details">The details of the table.</param>
    /// <returns>The columns in ordinal order.</returns>
    /// <exception cref="ArgumentException">The catalog did not list the table's columns.</exception>
    private static IReadOnlyList<CatalogColumn> Columns(CatalogDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        return details.Columns ?? throw new ArgumentException("The catalog did not list the table's columns, so no statement can be written.", nameof(details));
    }

    /// <summary>
    /// Whether a column is one of the primary key's columns, matched by its exact name.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <param name="key">The primary key's columns.</param>
    /// <returns>True when the column is a key column.</returns>
    private static bool IsKeyColumn(CatalogColumn column, IReadOnlyList<CatalogKeyColumn> key) => key.Any(found => found.Name == column.Name);

    /// <summary>
    /// The table's name, with its schema when it has one, each part quoted on its own.
    /// </summary>
    /// <param name="reference">The table.</param>
    /// <param name="dialect">The dialect of the text.</param>
    /// <returns>The table's text.</returns>
    private static string Table(CatalogObjectRef reference, SqlDialectKind? dialect)
    {
        string name = SqlNames.Identifier(reference.Name, dialect);
        return string.IsNullOrEmpty(reference.Schema) ? name : SqlNames.Identifier(reference.Schema, dialect) + "." + name;
    }

    /// <summary>
    /// The alias of the table in a select: the first letter of each part of its name, in lower case. The parts are split at a character
    /// that is not a letter or digit, and at a capital that starts a camel-case word (<c>OrderItems</c> is <c>oi</c>, <c>ORDERS</c> is
    /// <c>o</c>). The alias is <c>t</c> when the parts give no alias, or the alias is not a plain word (or is a keyword of the dialect).
    /// </summary>
    /// <param name="name">The table's name.</param>
    /// <param name="dialect">The dialect of the text.</param>
    /// <returns>The alias, unquoted.</returns>
    private static string Alias(string name, SqlDialectKind? dialect)
    {
        var alias = new StringBuilder();
        bool startsPart = true;
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (!char.IsLetterOrDigit(c))
            {
                startsPart = true;
                continue;
            }

            if (startsPart || (char.IsUpper(c) && StartsCamelWord(name, i)))
            {
                alias.Append(char.ToLowerInvariant(c));
            }

            startsPart = false;
        }

        string text = alias.ToString();
        return text.Length > 0 && SqlNames.Identifier(text, dialect) == text ? text : "t";
    }

    /// <summary>
    /// Whether the capital at an index starts a word of a camel-case name: it follows a lower-case letter or a digit, or it ends an
    /// upper-case run before a lower-case letter (<c>HTTPRequests</c> has the parts <c>HTTP</c> and <c>Requests</c>).
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="index">The index of the capital.</param>
    /// <returns>True when the capital starts a word.</returns>
    private static bool StartsCamelWord(string name, int index)
    {
        if (index == 0)
        {
            return false;
        }

        char previous = name[index - 1];
        if (char.IsLower(previous) || char.IsDigit(previous))
        {
            return true;
        }

        return char.IsUpper(previous) && index + 1 < name.Length && char.IsLower(name[index + 1]);
    }

    /// <summary>
    /// A column's type as a comment: its type, then <c>not null</c> when it does not accept null, then <c>default</c> and its
    /// expression when it has one.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <param name="includeName">Whether the column's name comes first.</param>
    /// <returns>The comment's text, on one line.</returns>
    private static string Describe(CatalogColumn column, bool includeName)
    {
        var parts = new List<string>();
        if (includeName)
        {
            parts.Add(column.Name);
        }

        parts.Add(column.DataType);
        if (column.Nullable == false)
        {
            parts.Add("not null");
        }

        if (column.Default is not null)
        {
            parts.Add("default " + column.Default);
        }

        return OneLine(string.Join(" ", parts));
    }

    /// <summary>
    /// The text on one line, so that a name or expression with a line break cannot leave a comment.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The text with each line break replaced by a space.</returns>
    private static string OneLine(string text) => text.ReplaceLineEndings(" ");

    /// <summary>
    /// Joins the lines, and escapes every <c>{{</c> as the template's <c>\{{</c> so that the text is kept literal when it is parsed as a
    /// template.
    /// </summary>
    /// <param name="lines">The lines of the statement.</param>
    /// <returns>The statement's text.</returns>
    private static string Finish(IEnumerable<string> lines) => string.Join("\n", lines).Replace("{{", "\\{{", StringComparison.Ordinal);
}
