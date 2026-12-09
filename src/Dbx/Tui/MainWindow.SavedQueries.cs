using Dbx.Core;
using Dbx.Core.Config;
using Dbx.Core.Queries;
using Shared.Tui;

namespace Dbx.Tui;

/// <summary>
/// The saved and built-in queries of the window: the Open list (Ctrl+P), the rename and removal of a saved query from it, Save (Ctrl+S)
/// and Save as (Alt+S). Every change goes through <see cref="DbxConfigEditor"/>; the window keeps the configuration the editor returns, and the
/// open query tabs of the connection follow the change (their source, title and saved text).
/// </summary>
internal sealed partial class MainWindow
{
    // The title of the message boxes of the saves, and of the removal.
    private const string SaveTitle = "Save query";
    private const string SaveAsTitle = "Save as";
    private const string RemoveTitle = "Remove query";

    // Ctrl+P: the Open list of the selected connection. A rename or a removal shows the list again, at the same entry, so that the list stays as
    // the user left it; Enter opens the entry (or selects its tab when it is already open) and Esc closes the list.
    private void ShowOpenQuery()
    {
        SyncEditors();
        ConnectionTab? connection = Workspace.SelectedConnectionTab;
        if (connection is null)
        {
            return;
        }

        IReadOnlyList<BuiltInTabKind> kinds = _builtInTabs(connection.Spec.ProviderInfo).Select(definition => definition.Kind).ToList();
        int entry = 0;
        while (true)
        {
            IReadOnlyList<QueryListEntry> entries = QueryListRows.Entries(Config, connection.Spec, kinds);
            QueryListChoice? choice = QueryListDialog.Ask(_app, entries, Math.Clamp(entry, 0, Math.Max(0, entries.Count - 1)));
            if (choice is null)
            {
                break;
            }

            entry = choice.Entry;
            QueryListEntry chosen = entries[choice.Entry];
            if (choice.Action == QueryListAction.Open)
            {
                OpenFromList(chosen);
                break;
            }

            if (choice.Action == QueryListAction.Rename)
            {
                RenameSaved(connection, chosen.Name);
            }
            else
            {
                RemoveSaved(connection, chosen.Name);
            }

            Refresh();
        }

        Refresh();
    }

    // Enter in the list: a built-in tab is selected when it is open, and opened after the selected tab when it is not. A query opens in a new tab
    // after the selected one, titled with its name; a tab of the same query that is open in the connection is selected instead.
    private void OpenFromList(QueryListEntry entry)
    {
        switch (entry)
        {
            case TabEntry tab:
            {
                int open = Workspace.FindBuiltInTab(tab.Kind);
                if (open >= 0)
                {
                    Workspace.SelectTab(open);
                }
                else
                {
                    _ = Workspace.OpenBuiltInTab(tab.Kind);
                }

                break;
            }

            case QueryEntry query:
            {
                int existing = Workspace.FindQuery(query.Source);
                if (existing >= 0)
                {
                    Workspace.SelectTab(existing);
                }
                else
                {
                    _ = Workspace.OpenQuery(query.Source, query.Name, query.Sql);
                }

                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(entry), entry, "The entry is not handled.");
        }
    }

    // F2 in the list: a prompt for the new name. The saved query is renamed in the file and the open tabs of it follow.
    private void RenameSaved(ConnectionTab connection, string oldName)
    {
        string connectionName = connection.Spec.Name;
        NamePromptDialog.Ask(_app, "Rename query", "Name", oldName, newName => RenameTo(connectionName, oldName, newName));
    }

    // The rename of a saved query: the error is the message of the editor, or null when the query is renamed (or the name is the same).
    private string? RenameTo(string connectionName, string oldName, string newName)
    {
        if (string.Equals(newName, oldName, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            DbxConfig config = new DbxConfigEditor(Config.Path).RenameQuery(connectionName, oldName, newName);
            ReplaceConfig(config);
            foreach (QueryTab tab in OpenQueriesOf(connectionName).Where(tab => tab.Source is QuerySource.Saved saved && saved.Name == oldName).ToList())
            {
                tab.ChangeSource(new QuerySource.Saved(newName), newName, tab.SavedText);
            }

            return null;
        }
        catch (DbxException ex)
        {
            return ex.Message;
        }
    }

    // Del in the list: the saved query is removed after a confirmation. Its open tabs become ad hoc tabs with their text, marked as changed.
    private void RemoveSaved(ConnectionTab connection, string name)
    {
        string connectionName = connection.Spec.Name;
        if (Confirm.Choose(_app, RemoveTitle, $"Remove query '{name}'?", "Remove", "Cancel") != 0)
        {
            return;
        }

        try
        {
            DbxConfig config = new DbxConfigEditor(Config.Path).RemoveQuery(connectionName, name);
            ReplaceConfig(config);
            foreach (QueryTab tab in OpenQueriesOf(connectionName).Where(tab => tab.Source is QuerySource.Saved saved && saved.Name == name).ToList())
            {
                tab.ChangeSource(null, tab.Title, null);
            }
        }
        catch (DbxException ex)
        {
            Confirm.Choose(_app, RemoveTitle, ex.Message, "OK");
        }
    }

    // Alt+S: the Save as prompt for the selected query tab, whatever its source.
    private void SaveAsSelectedQuery()
    {
        SyncEditors();
        if (Workspace.SelectedConnectionTab is { } connection && Workspace.SelectedQueryTab is { } query)
        {
            SaveAs(connection, query);
        }
    }

    // Ctrl+S: a saved query's tab is saved under its name, with the text it was loaded with as the expected text. A built-in or an ad hoc tab is
    // saved as a new query, through Save as.
    private void SaveSelectedQuery()
    {
        SyncEditors();
        if (Workspace.SelectedConnectionTab is not { } connection || Workspace.SelectedQueryTab is not { } query)
        {
            return;
        }

        if (query.Source is QuerySource.Saved saved)
        {
            SaveSaved(connection, query, saved.Name);
        }
        else
        {
            SaveAs(connection, query);
        }

        Refresh();
    }

    // Ctrl+S of a saved query: an error (a conflict with the file, or another problem) is shown in a message box, and the tab stays modified.
    private void SaveSaved(ConnectionTab connection, QueryTab query, string name)
    {
        string connectionName = connection.Spec.Name;
        try
        {
            DbxConfig config = new DbxConfigEditor(Config.Path).SaveQuery(connectionName, name, query.Text, query.SavedText);
            RecordSave(config, connectionName, name, query, query.Text);
        }
        catch (DbxException ex)
        {
            Confirm.Choose(_app, SaveTitle, ex.Message, "OK");
        }
    }

    // Alt+S: the name of the query is asked for, prefilled with the tab's title for a built-in query, the current name for a saved one, and empty
    // for an ad hoc one. A name that exists in the connection is replaced after a confirmation.
    private void SaveAs(ConnectionTab connection, QueryTab query)
    {
        string prefill = query.Source switch
        {
            QuerySource.Saved saved => saved.Name,
            QuerySource.BuiltIn => query.Title,
            _ => string.Empty,
        };
        string connectionName = connection.Spec.Name;
        // A built-in query's declarations go into a new saved copy; an ad hoc or saved text declares none.
        IReadOnlyList<ParameterSpec>? builtInParameters = query.Source is QuerySource.BuiltIn ? DeclaredParameters(query, connection.Spec) : null;
        NamePromptDialog.Ask(_app, SaveAsTitle, "Name", prefill, name => SaveAsNamed(connectionName, query, name, builtInParameters));
        Refresh();
    }

    // The save of a tab under a name: the error for the prompt, or null when the query is saved. The expected text of an existing query is the
    // one the configuration has, so that the editor refuses a change made to the file since it was read. Only a new query takes the
    // declarations; a replaced query keeps its own parameters.
    private string? SaveAsNamed(string connectionName, QueryTab query, string name, IReadOnlyList<ParameterSpec>? builtInParameters)
    {
        string? expected = null;
        IReadOnlyList<ParameterSpec>? parameters = builtInParameters;
        QuerySpec? existing = Config.Find(connectionName)?.Queries.FirstOrDefault(saved => string.Equals(saved.Name, name, StringComparison.Ordinal));
        if (existing is not null)
        {
            if (Confirm.Choose(_app, SaveAsTitle, $"A query named '{name}' already exists in '{connectionName}'. Replace it?", "Replace", "Cancel") != 0)
            {
                return "Not saved: the existing query was kept.";
            }

            expected = existing.Sql;
            parameters = null;
        }

        try
        {
            DbxConfig config = new DbxConfigEditor(Config.Path).SaveQuery(connectionName, name, query.Text, expected, parameters);
            RecordSave(config, connectionName, name, query, query.Text);
            return null;
        }
        catch (DbxException ex)
        {
            return ex.Message;
        }
    }

    // After a save: the configuration is kept, the tab holds the saved query as its source with the saved text, and the other open tabs of the
    // same saved query in the connection take the saved text too (the file holds it now).
    private void RecordSave(DbxConfig config, string connectionName, string name, QueryTab query, string sql)
    {
        ReplaceConfig(config);
        var source = new QuerySource.Saved(name);
        foreach (QueryTab tab in OpenQueriesOf(connectionName).ToList())
        {
            if (ReferenceEquals(tab, query) || tab.Source == source)
            {
                tab.ChangeSource(source, name, sql);
            }
        }
    }

    // The query tabs of every open tab of the connection with the name (the same connection may be open more than once).
    private IEnumerable<QueryTab> OpenQueriesOf(string connectionName) => Workspace.ConnectionTabs
        .Where(connection => string.Equals(connection.Spec.Name, connectionName, StringComparison.Ordinal))
        .SelectMany(connection => connection.QueryTabs);

    // The parameters a query tab's text declares: a saved query's, as the configuration has them now; a built-in query's, from its definition; and
    // none for an ad hoc text. A text with no declaration takes every parameter as text.
    private IReadOnlyList<ParameterSpec> DeclaredParameters(QueryTab query, ConnectionSpec spec)
    {
        if (query.Source is QuerySource.Saved saved)
        {
            QuerySpec? found = Config.Find(spec.Name)?.Queries.FirstOrDefault(candidate => string.Equals(candidate.Name, saved.Name, StringComparison.Ordinal));
            return found?.Parameters ?? [];
        }

        if (query.Source is QuerySource.BuiltIn builtIn)
        {
            BuiltInQuery? found = BuiltInQueries.For(spec.ProviderInfo).FirstOrDefault(candidate => string.Equals(candidate.Name, builtIn.Name, StringComparison.Ordinal));
            return found?.Parameters ?? [];
        }

        return [];
    }
}
