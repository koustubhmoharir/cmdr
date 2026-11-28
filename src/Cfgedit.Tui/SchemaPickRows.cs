using Cfgedit.Core.Schema;
using Shared.Tui;

namespace Cfgedit.Tui;

/// <summary>What a row of the schema picker does when it is chosen.</summary>
internal enum PickKind
{
    /// <summary>Removes the file's pick, so that the file follows its reference or the catalogs.</summary>
    Automatic,

    /// <summary>Picks no schema for the file.</summary>
    None,

    /// <summary>Picks a schema file, chosen in a file dialog.</summary>
    ChooseFile,

    /// <summary>Picks the schema of a catalog entry.</summary>
    Catalog,

    /// <summary>Picks a schema from the recent list, or the file's current pick when it is not listed.</summary>
    Recent,

    /// <summary>Picks a schema by its URI or path, typed in a prompt.</summary>
    Url,
}

/// <summary>One row of the schema picker: its text, what choosing it does, and the reference it picks (null for the rows that pick none).</summary>
/// <param name="Text">The text, as the row shows it.</param>
/// <param name="Kind">What choosing the row does.</param>
/// <param name="Schema">The reference text the row picks, for a schema row; null for Automatic, None, the file dialog and the prompt.</param>
internal sealed record PickRow(string Text, PickKind Kind, string? Schema);

/// <summary>The rows of the schema picker, and the row that starts selected.</summary>
/// <param name="Rows">The rows, in order.</param>
/// <param name="Initial">The index of the row that is the file's current pick.</param>
internal sealed record PickList(IReadOnlyList<PickRow> Rows, int Initial);

/// <summary>
/// The schema picker's rows, as data: <c>Automatic</c> with what it would pick and why, <c>None</c>, <c>Choose file…</c>, the catalog entries
/// (<c>name — description</c>, cut to the width), the recent schemas (their reference texts), and <c>URL…</c>. The file's current pick is selected;
/// when it is not among the rows, a <c>Current</c> row is added for it. Pure: no Terminal.Gui types.
/// </summary>
internal static class SchemaPickRows
{
    /// <summary>The text of the row that picks no schema.</summary>
    public const string NoneText = "None";

    /// <summary>The text of the row that opens the file dialog.</summary>
    public const string ChooseFileText = "Choose file…";

    /// <summary>The text of the row that asks for a URI or path.</summary>
    public const string UrlText = "URL…";

    /// <summary>
    /// The rows for a file: <paramref name="automatic"/> is the choice the file gets with no pick, <paramref name="pick"/> the file's pick (null
    /// for none), <paramref name="catalog"/> the entries of the settings' catalogs, and <paramref name="recent"/> the recent schemas, most recent
    /// first. <paramref name="width"/> is the width the catalog rows are cut to.
    /// </summary>
    public static PickList Build(
        SchemaChoice automatic,
        SchemaPick? pick,
        IReadOnlyList<CatalogEntry> catalog,
        IReadOnlyList<string> recent,
        int width)
    {
        ArgumentNullException.ThrowIfNull(automatic);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(recent);

        var rows = new List<PickRow>
        {
            new(AutomaticText(automatic), PickKind.Automatic, null),
            new(NoneText, PickKind.None, null),
            new(ChooseFileText, PickKind.ChooseFile, null),
        };

        if (pick?.Schema is { } current && !catalog.Any(entry => StoredText(entry.Url) == current) && !recent.Contains(current))
        {
            rows.Add(new PickRow(TextWidth.Truncate("Current: " + current, width), PickKind.Recent, current));
        }

        foreach (CatalogEntry entry in catalog)
        {
            string text = string.IsNullOrEmpty(entry.Description) ? entry.Name : $"{entry.Name} — {entry.Description}";
            rows.Add(new PickRow(TextWidth.Truncate(text, width), PickKind.Catalog, StoredText(entry.Url)));
        }

        rows.AddRange(recent.Select(schema => new PickRow(schema, PickKind.Recent, schema)));
        rows.Add(new PickRow(UrlText, PickKind.Url, null));

        return new PickList(rows, InitialOf(rows, pick));
    }

    /// <summary>
    /// The reference text a catalog entry or a chosen schema is stored as: a file's full path (not its <c>file:</c> URI), otherwise the URI as it
    /// is.
    /// </summary>
    /// <param name="uri">The schema's URI.</param>
    public static string StoredText(Uri uri) => uri.IsFile ? uri.LocalPath : uri.AbsoluteUri;

    // The text of the Automatic row: what it would pick, and why.
    private static string AutomaticText(SchemaChoice automatic) => automatic.Origin switch
    {
        SchemaOrigin.File => $"Automatic — {automatic.Name} (from $schema)",
        SchemaOrigin.Catalog => $"Automatic — {automatic.Name} (catalog {automatic.Name})",
        SchemaOrigin.CommandLine => $"Automatic — {automatic.Name} (--schema)",
        _ => "Automatic — (none found)",
    };

    // The row that is the current pick: None for a pick of none, the row with the same reference for a schema, and Automatic when there is no pick.
    private static int InitialOf(IReadOnlyList<PickRow> rows, SchemaPick? pick)
    {
        if (pick is null)
        {
            return 0;
        }

        if (pick.Schema is null)
        {
            return rows.ToList().FindIndex(row => row.Kind == PickKind.None);
        }

        return rows.ToList().FindIndex(row => row.Schema == pick.Schema);
    }
}
