using Dbx.Core.Catalog;
using Dbx.Core.Language;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Dbx.Tui;

/// <summary>
/// The statements of the Tables and views tab. Alt+S on an object's line writes a statement of the table in a query tab after the selected
/// one (<see cref="StatementScripts"/>): a table asks for the statement first (select, insert, update or delete, select by default), a view
/// gets its select at once. The object's details are needed for the statement: when they are not loaded, the object is opened (as Right
/// does), and the statement opens when its details arrive.
/// </summary>
/// <remarks>
/// The pending request is one: a newer Alt+S replaces it. It is dropped when its object is collapsed, when the listing is refreshed, or when the
/// tab is shut. A request whose details fail, or whose object the database no longer has, shows the reason and is dropped.
/// </remarks>
internal sealed partial class TablesAndViewsView
{
    /// <summary>The message of a table whose details the provider gave with no columns.</summary>
    private const string NoColumnsMessage = "The provider does not list this table's columns.";

    /// <summary>The statements, in the order the chooser shows them: its first button is the default.</summary>
    private enum StatementKind
    {
        Select,
        Insert,
        Update,
        Delete,
    }

    /// <summary>A statement asked for, of an object whose details are not loaded yet.</summary>
    /// <param name="Object">The object.</param>
    /// <param name="Kind">The kind of statement.</param>
    private sealed record PendingStatement(CatalogObjectRef Object, StatementKind Kind);

    // The statement request waiting for its object's details, or null when none waits.
    private PendingStatement? _pending;

    // The keys of the statements: Alt+S writes the statement of the cursor's object. Returns true for the key.
    private bool OnStatementKey(Key key)
    {
        if (key != Key.S.WithAlt)
        {
            return false;
        }

        Statement();
        return true;
    }

    // Alt+S: on an object's line, a table asks which statement (the chooser's default is Select), and a view writes its select. A line with no
    // object does nothing.
    private void Statement()
    {
        IReadOnlyList<OutlineLine> lines = Lines();
        if (_cursor < 0 || _cursor >= lines.Count || lines[_cursor].Object is not { } obj)
        {
            return;
        }

        CatalogObject? listed = _outline.Listing?.Objects.FirstOrDefault(candidate => candidate.Ref == obj);
        if (listed is null)
        {
            return;
        }

        // Details that were loaded without columns say so at once: there is no statement to ask about.
        if (_outline.DetailsOf(obj) is { State: DetailsState.Loaded, Details.Columns: null })
        {
            _showMessage(NoColumnsMessage);
            return;
        }

        StatementKind kind = StatementKind.Select;
        if (listed.Kind is CatalogObjectKind.Table or CatalogObjectKind.PartitionedTable or CatalogObjectKind.ForeignTable)
        {
            int? choice = Confirm.Choose(_app, "Statement", OutlineFilter.Qualified(obj), "Select", "Insert", "Update", "Delete");
            if (choice is null)
            {
                return;
            }

            kind = (StatementKind)choice.Value;
        }

        Request(obj, kind);
    }

    // The statement of an object: written at once when its details are loaded, else requested. A request replaces the pending one, and the
    // object is opened (as Right opens it) so that its details are asked for.
    private void Request(CatalogObjectRef obj, StatementKind kind)
    {
        if (_outline.DetailsOf(obj) is { State: DetailsState.Loaded, Details: { } details })
        {
            OpenStatement(details, kind);
            return;
        }

        _pending = new PendingStatement(obj, kind);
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
                OpenStatement(details, pending.Kind);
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
    private void OpenStatement(CatalogDetails details, StatementKind kind)
    {
        if (details.Columns is null)
        {
            _showMessage(NoColumnsMessage);
            return;
        }

        SqlDialectKind? dialect = SqlVocabulary.For(_connection.Spec.ProviderInfo.Dialect)?.Dialect;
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

    // A collapsed object's pending statement is dropped: its details are not asked for while it is closed.
    private void ForgetPendingOf(CatalogObjectRef obj)
    {
        if (_pending?.Object == obj)
        {
            _pending = null;
        }
    }
}
