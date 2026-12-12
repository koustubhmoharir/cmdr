using Dbx.Core.Schema;

namespace Dbx.Core.Language;

/// <summary>Resolves an editor identifier using the same scanner and search path as completion.</summary>
public static class SqlDefinition
{
    public static SchemaObject? At(string text, int caret, SqlDialectKind dialect, ISchemaInfo schema)
    {
        var tokens = SqlScanner.TokenList(text, dialect);
        bool Name(int i) => i >= 0 && i < tokens.Count && tokens[i].Kind is SqlTokenKind.Word or SqlTokenKind.QuotedName;
        bool Dot(int i) => i >= 0 && i < tokens.Count && tokens[i].Kind == SqlTokenKind.Dot;

        int at = tokens.FindIndex(t => t.Start <= caret && caret <= t.End &&
            t.Kind is SqlTokenKind.Word or SqlTokenKind.QuotedName);
        if (at < 0) return null;

        // On either half of schema.table, prefer the qualified match. Never silently
        // substitute a table from another schema for a missing qualified name.
        if (Dot(at - 1) && Name(at - 2))
            return schema.FindObject(tokens[at - 2].Value, tokens[at].Value);
        if (Dot(at + 1) && Name(at + 2))
        {
            bool tableReference = SqlStatement.Analyze(text, tokens, caret, dialect).References.Any(r =>
                r.Kind == SqlReferenceKind.Table && r.Schema is not null && r.Start == tokens[at].Start);
            if (tableReference || schema.SchemaNamed(tokens[at].Value) is not null)
                return schema.FindObject(tokens[at].Value, tokens[at + 2].Value);
        }
        return schema.ResolveObject(tokens[at].Value);
    }
}
