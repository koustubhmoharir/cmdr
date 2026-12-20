using Dbx.Core.Catalog;
using Dbx.Core.Language;
using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.Views;
using Point = System.Drawing.Point;

namespace Dbx.Tui;

/// <summary>
/// Alt+S previews SQL in a new query tab. Tables offer CRUD and supported DDL scripts, with Select first.
/// Views open their select directly. Requests for unloaded details expand the object and wait for the catalog.
/// </summary>
/// <remarks>
/// The pending request is one: a newer Alt+S replaces it. It is dropped when its object is collapsed, when the listing is refreshed, or when the
/// tab is shut. A request whose details fail, or whose object the database no longer has, shows the reason and is dropped.
/// </remarks>
internal sealed partial class TablesAndViewsView
{
    /// <summary>The message of a table whose details the provider gave with no columns.</summary>
    private const string NoColumnsMessage = "The provider does not list this table's columns.";

    /// <summary>The statements, in the order the menu shows them: its first entry is the default.</summary>
    private enum StatementKind
    {
        Select,
        Insert,
        Update,
        Delete,
        RecreateTable,
        RecreatePrimaryKey,
        RecreateIndex,
        NewTableDraft,
    }

    /// <summary>A statement asked for, of an object whose details are not loaded yet.</summary>
    /// <param name="Object">The object.</param>
    /// <param name="Kind">The kind of statement.</param>
    /// <param name="Anchor">The menu anchor in screen coordinates.</param>
    private sealed record PendingStatement(CatalogObjectRef Object, StatementKind Kind, Point Anchor);

    // The statement request waiting for its object's details, or null when none waits.
    private PendingStatement? _pending;

    // The keys of the statements: Alt+S writes the statement of the cursor's object. Returns true for the key.
    private bool OnStatementKey(Key key)
    {
        if (key != Key.S.WithAlt && (key != Key.F10.WithShift || _definitionsOnly))
        {
            return false;
        }

        Statement(_cursor, tablesOnly: key == Key.F10.WithShift);
        return true;
    }

    // Alt+S: on an object's line, a table opens the menu of its statements (Select is the first entry), and a view writes its select. A line
    // with no object does nothing.
    private void Statement(int row, bool tablesOnly)
    {
        IReadOnlyList<OutlineLine> lines = Lines();
        if (row < 0 || row >= lines.Count || lines[row].Object is not { } obj)
        {
            return;
        }

        CatalogObject? listed = _outline.Listing?.Objects.FirstOrDefault(candidate => candidate.Ref == obj);
        if (listed is null)
        {
            return;
        }

        bool isTable = listed.Kind is CatalogObjectKind.Table or CatalogObjectKind.PartitionedTable or CatalogObjectKind.ForeignTable;
        if (tablesOnly && !isTable) return;

        Point anchor = StatementMenuPosition(lines, obj, row);

        // Details that were loaded without columns say so at once: there is no statement to ask about.
        if (_outline.DetailsOf(obj) is { State: DetailsState.Loaded, Details.Columns: null })
        {
            _showMessage(NoColumnsMessage);
            return;
        }

        if (isTable)
        {
            var items = StatementItems(obj, anchor);
            var ddl = DdlItems(listed, anchor);
            if (!_definitionsOnly) ddl.Add(new PaletteCommand("New table from this table…", () => Request(obj, StatementKind.NewTableDraft, anchor)));
            CommandPalette.ShowContext(_app, new System.Drawing.Rectangle(anchor, new System.Drawing.Size(1, 1)), items, ddl);
            return;
        }

        Request(obj, StatementKind.Select, anchor);
    }

    // CRUD stays first and Select remains the default. DDL is a separate group for supported ordinary tables.
    private List<PaletteCommand> StatementItems(CatalogObjectRef obj, Point anchor) =>
        new[] { StatementKind.Select, StatementKind.Insert, StatementKind.Update, StatementKind.Delete }
            .Select(kind => new PaletteCommand(name: kind.ToString(), execute: () => Request(obj, kind, anchor)))
            .ToList();

    private List<PaletteCommand> DdlItems(CatalogObject listed, Point anchor)
    {
        SqlDialectKind? dialect = SqlVocabulary.For(_connection.Spec.ProviderInfo.Dialect)?.Dialect;
        if (listed.Kind != CatalogObjectKind.Table || dialect is not (SqlDialectKind.PostgreSql or SqlDialectKind.SqlServer))
        {
            return [];
        }

        CatalogObjectRef obj = listed.Ref;
        var items = new List<PaletteCommand>();
        CatalogDetails? details = _outline.DetailsOf(obj) is { State: DetailsState.Loaded, Details: { } loaded } ? loaded : null;
        if (details?.TableDdlUnavailable is null)
        {
            items.Add(new PaletteCommand("Drop and recreate table", () => Request(obj, StatementKind.RecreateTable, anchor)));
        }
        if (details is null || DdlScripts.HasPrimaryKey(details))
        {
            items.Add(new PaletteCommand("Drop and recreate primary key", () => Request(obj, StatementKind.RecreatePrimaryKey, anchor)));
        }

        if (details is null)
        {
            items.Add(new PaletteCommand("Drop and recreate index…", () => Request(obj, StatementKind.RecreateIndex, anchor)));
        }
        else
        {
            foreach (CatalogIndex index in DdlScripts.StandaloneIndexes(details))
            {
                items.Add(new PaletteCommand("Drop and recreate index " + index.Name, () => OpenDdl(details, StatementKind.RecreateIndex, index)));
            }
        }

        return items;
    }

    // The menu anchor is on the requested line, at the column where the object's name starts on the object's own line. A
    // column row of an expanded table has the table's menu under the table's name, scrolled as the outline is. The menu is moved to fit the screen.
    private Point StatementMenuPosition(IReadOnlyList<OutlineLine> lines, CatalogObjectRef obj, int row)
    {
        // The object's line is found through the outline's index: the lines are built only when read, so a search would build them all.
        int index = _outline.LineOf(obj);
        OutlineLine? objectLine = index >= 0 && index < lines.Count ? lines[index] : null;
        int column = objectLine?.Spans.TakeWhile(span => span.Role is not (OutlineRole.Schema or OutlineRole.Name)).Sum(span => TextWidth.Columns(span.Text)) ?? 0;
        return _area.ViewportToScreen(new Point(Math.Max(0, column - ClampedLeft()), row - _top));
    }

    // The statement of an object: written at once when its details are loaded, else requested. A request replaces the pending one, and the
    // object is opened (as Right opens it) so that its details are asked for.
    private void Request(CatalogObjectRef obj, StatementKind kind, Point anchor)
    {
        if (_outline.DetailsOf(obj) is { State: DetailsState.Loaded, Details: { } details })
        {
            OpenStatement(details, kind, anchor);
            return;
        }

        _pending = new PendingStatement(obj, kind, anchor);
        Change(() => _outline.Expand(obj));
        CompletePending();
    }

    // Writes the pending statement once its object's details have arrived, or drops the request when they failed or the object is gone. Waits
    // while the details are not read yet.
    private void CompletePending()
    {
        if (_pending is not { } pending)
        {
            return;
        }

        DetailsEntry entry = _outline.DetailsOf(pending.Object);
        switch (entry.State)
        {
            case DetailsState.Loaded when entry.Details is { } details:
                _pending = null;
                OpenStatement(details, pending.Kind, pending.Anchor);
                break;
            case DetailsState.Failed:
                _pending = null;
                _showMessage(entry.Message ?? "The details could not be read.");
                break;
            case DetailsState.Absent:
                _pending = null;
                _showMessage($"{OutlineFilter.Qualified(pending.Object)} is no longer in the database.");
                break;
        }
    }

    // Opens the statement in a query tab, titled with its kind and the table's name (without its schema). The text comes from StatementScripts,
    // in the dialect of the connection's provider.
    private void OpenStatement(CatalogDetails details, StatementKind kind, Point anchor)
    {
        _pending = null;
        if (details.Columns is null)
        {
            _showMessage(NoColumnsMessage);
            return;
        }

        if (kind == StatementKind.NewTableDraft)
        {
            OpenDraftFrom(details);
            return;
        }

        SqlDialectKind? dialect = SqlVocabulary.For(_connection.Spec.ProviderInfo.Dialect)?.Dialect;
        if (kind is StatementKind.RecreateTable or StatementKind.RecreatePrimaryKey or StatementKind.RecreateIndex)
        {
            if (kind == StatementKind.RecreateIndex)
            {
                IReadOnlyList<CatalogIndex> indexes = DdlScripts.StandaloneIndexes(details);
                if (indexes.Count == 0)
                {
                    _showMessage("This table has no standalone indexes to recreate.");
                    return;
                }

                CommandPalette.ShowContext(_app, new System.Drawing.Rectangle(anchor, new System.Drawing.Size(1, 1)),
                    indexes.Select(index => new PaletteCommand(index.Name, () => OpenDdl(details, kind, index))).ToList());
                return;
            }

            OpenDdl(details, kind);
            return;
        }

        string text = kind switch
        {
            StatementKind.Select => StatementScripts.Select(details, dialect),
            StatementKind.Insert => StatementScripts.Insert(details, dialect),
            StatementKind.Update => StatementScripts.Update(details, dialect),
            StatementKind.Delete => StatementScripts.Delete(details, dialect),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The statement is not known."),
        };
        _openQuery(kind.ToString().ToLowerInvariant() + " " + details.Ref.Name, text);
    }

    private void OpenDraftFrom(CatalogDetails details)
    {
        var keys = CatalogPrimaryKey.Columns(details);
        var columns = new List<DraftColumn>();
        var omittedDefaults = new List<string>();
        foreach (var column in details.Columns!)
        {
            int key = 0;
            for (int i = 0; i < keys.Count; i++)
                if (keys[i].Name == column.Name) { key = i + 1; break; }
            string value = column.Default ?? "";
            var test = new TableDraft("", "placeholder", [new DraftColumn("placeholder", column.DataType, true, 0, value)]);
            if (test.Problems(_connection.Spec.ProviderInfo).Any(problem => problem.Column == 4))
            {
                omittedDefaults.Add(column.Name);
                value = "";
            }
            columns.Add(new DraftColumn(column.Name, column.DataType, column.Nullable ?? true, key, value));
        }
        string omissions = "Rows, identity and generated expressions, indexes, non-primary constraints, collations and other table options are not copied. Unknown nullability defaults to nullable.";
        if (omittedDefaults.Count > 0) omissions += " Unsupported defaults omitted: " + string.Join(", ", omittedDefaults) + ".";
        if (Confirm.Choose(_app, "New table from this table", [new DialogField("Source", OutlineFilter.Qualified(details.Ref)), new DialogField("Omissions", omissions)], "_Cancel", "_Continue") == 1)
            _openDraft?.Invoke(new TableDraft(details.Ref.Schema ?? "", "", columns));
    }

    private void OpenDdl(CatalogDetails details, StatementKind kind, CatalogIndex? index = null)
    {
        _pending = null;
        if (kind == StatementKind.RecreatePrimaryKey && !DdlScripts.HasPrimaryKey(details))
        {
            _showMessage("This table has no primary key to recreate.");
            return;
        }

        SqlDialectKind? dialect = SqlVocabulary.For(_connection.Spec.ProviderInfo.Dialect)?.Dialect;
        if (dialect is null) return;
        try
        {
            (string title, string text) = kind switch
            {
                StatementKind.RecreateTable => ("recreate " + details.Ref.Name, DdlScripts.RecreateTable(details, dialect.Value)),
                StatementKind.RecreatePrimaryKey => ("recreate primary key " + details.Ref.Name, DdlScripts.RecreatePrimaryKey(details, dialect.Value)),
                StatementKind.RecreateIndex when index is not null => ("recreate index " + index.Name, DdlScripts.RecreateIndex(details, dialect.Value, index)),
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            };
            _openQuery(title, text);
        }
        catch (NotSupportedException error)
        {
            _showMessage(error.Message);
        }
    }

    // A collapsed object's pending statement is dropped: its details are not asked for while it is closed.
    private void ForgetPendingOf(CatalogObjectRef obj)
    {
        if (_pending?.Object == obj)
        {
            _pending = null;
        }
    }
}
