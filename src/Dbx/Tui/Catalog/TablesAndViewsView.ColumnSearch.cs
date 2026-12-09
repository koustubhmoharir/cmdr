using Dbx.Core.Catalog;
using Terminal.Gui.Input;

namespace Dbx.Tui;

/// <summary>
/// The column search of the Tables and views tab. Alt+C switches the filter field to searching the columns on the server, for a catalog
/// with <see cref="CatalogCapabilities.ColumnSearch"/>: the label reads <c>Columns: </c>, and the field holds the column text. Each change of
/// the text restarts a pause of <see cref="SearchPause"/>; when the pause ends, one search runs. The outline then shows only the objects
/// with a matching column.
/// </summary>
/// <remarks>
/// A change of the text cancels the search that runs, so that only the search of the last text can apply. Each search has a number: a result
/// whose number is no longer the current one is dropped, as is a result after the mode is left or the tab is shut. The name filter's text is
/// kept while the column mode is on, and the column text while it is off, so that each is restored on the switch.
/// </remarks>
internal sealed partial class TablesAndViewsView
{
    /// <summary>How long the column text must rest before a search is sent. Each change restarts it.</summary>
    internal static readonly TimeSpan SearchPause = TimeSpan.FromMilliseconds(300);

    /// <summary>The label of the column mode.</summary>
    private const string ColumnLabel = "Columns: ";

    // Whether the column mode is on. The name filter's text is kept while it is off (_nameText) and the column text while it is on (_columnText).
    private bool _columnMode;
    private string _nameText = string.Empty;
    private string _columnText = string.Empty;

    // Set while the view sets the field's text itself, so that the change is not taken for a typed one.
    private bool _switching;

    // The timer of the pause after the last change of the column text, or null. The number of the current search: a result with another number
    // is dropped. The token of the search that runs, or null when none runs.
    private object? _pauseTimer;
    private int _searchNumber;
    private CancellationTokenSource? _searchCancel;

    /// <summary>Whether the column mode is on, for the tests.</summary>
    internal bool ColumnMode => _columnMode;

    /// <summary>Whether the pause after a change of the column text is running, for the tests.</summary>
    internal bool SearchPending => _pauseTimer is not null;

    /// <summary>
    /// Ends the pause at once and starts the search it was waiting for, as its timer does when it ends; does nothing when no pause runs. For the tests.
    /// </summary>
    internal void FireSearchPause()
    {
        if (_pauseTimer is not null)
        {
            RemovePause();
            StartColumnSearch();
        }
    }

    // Alt+C switches the column mode. Returns true for the key. Without column search the tab says so and the mode stays off.
    private bool OnColumnKey(Key key)
    {
        if (key != Key.C.WithAlt)
        {
            return false;
        }

        if (!_outline.Capabilities.HasFlag(CatalogCapabilities.ColumnSearch))
        {
            _showMessage("Column search is not supported by this provider.");
            return true;
        }

        if (_columnMode)
        {
            LeaveColumnMode();
        }
        else
        {
            EnterColumnMode();
        }

        return true;
    }

    // The field becomes the column text. The outline's name filter is cleared (the column search replaces it), and a column text that was
    // kept is searched again at once.
    private void EnterColumnMode()
    {
        _nameText = _filter.Text;
        _columnMode = true;
        SetLabel();
        SetFieldText(_columnText);
        Change(() =>
        {
            _outline.SetFilter(string.Empty);
            _outline.SetColumnSearch(null);
        }, first: true);
        if (_columnText.Length > 0)
        {
            StartColumnSearch();
        }
    }

    // The field becomes the name filter again, with the text it had. The search is cancelled and its state cleared.
    private void LeaveColumnMode()
    {
        _columnText = _filter.Text;
        StopColumnSearch();
        _columnMode = false;
        SetLabel();
        SetFieldText(_nameText);
        Change(() =>
        {
            _outline.SetColumnSearch(null);
            _outline.SetFilter(_nameText);
        }, first: true);
    }

    // The label and the field's place after it, as the mode says.
    private void SetLabel()
    {
        _label.Text = _columnMode ? ColumnLabel : FilterLabel;
        _filter.X = _label.Text.Length;
    }

    // Sets the field's text without taking the change for a typed one.
    private void SetFieldText(string text)
    {
        _switching = true;
        try
        {
            _filter.Text = text;
        }
        finally
        {
            _switching = false;
        }
    }

    // The field's text changed: the name filter applies in the name mode, the column search in the column mode.
    private void OnFilterTextChanged()
    {
        if (_switching)
        {
            return;
        }

        if (_columnMode)
        {
            OnColumnTextChanged();
        }
        else
        {
            Change(() => _outline.SetFilter(_filter.Text), first: true);
        }
    }

    // A change of the column text. A search that runs is for the old text, so it is cancelled now; the outline shows no search until the next
    // one. Empty text is no search: every object shows. Other text starts the pause that ends in one search.
    private void OnColumnTextChanged()
    {
        _columnText = _filter.Text;
        RemovePause();
        CancelSearch();
        Change(() =>
        {
            _outline.SetColumnSearching(false);
            if (_columnText.Length == 0)
            {
                _outline.SetColumnSearch(null);
            }
        });

        if (_columnText.Length > 0 && !_shutdown)
        {
            _pauseTimer = _app.AddTimeout(SearchPause, OnSearchPause);
        }
    }

    // The pause ended: its timer is gone, and the search of the text starts.
    private bool OnSearchPause()
    {
        _pauseTimer = null;
        StartColumnSearch();
        return false;
    }

    // Starts the search of the field's text, cancelling any search that runs. Its result applies when it arrives, on the UI thread, unless
    // a newer search or the leaving of the mode has replaced it. Nothing starts for empty text, or after the tab is shut.
    private void StartColumnSearch()
    {
        string text = _filter.Text;
        if (_shutdown || !_columnMode || text.Length == 0)
        {
            return;
        }

        CancelSearch();
        int number = _searchNumber;
        var cancel = new CancellationTokenSource();
        _searchCancel = cancel;
        Change(() => _outline.SetColumnSearching(true));

        Task<CatalogColumnSearch> task = _catalog.SearchColumnsAsync(_connection.Spec, text, cancel.Token);
        _ = task.ContinueWith(
            done => _app.Invoke(() => SearchFinished(number, done)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // A search's result, on the UI thread. A failure is shown in the message line and the outline keeps what it had.
    private void SearchFinished(int number, Task<CatalogColumnSearch> done)
    {
        if (_shutdown || number != _searchNumber || done.IsCanceled)
        {
            return;
        }

        _searchCancel = null;
        if (done.IsFaulted)
        {
            Change(() => _outline.SetColumnSearching(false));
            _showMessage(FailureMessage(done.Exception!));
            return;
        }

        CatalogColumnSearch result = done.Result;
        Change(() =>
        {
            _outline.SetColumnSearching(false);
            _outline.SetColumnSearch(result.Matches, result.Capped);
        });
    }

    // Stops everything the column search has in hand: the pause, and the search that runs. Its result is dropped when it arrives.
    private void StopColumnSearch()
    {
        RemovePause();
        CancelSearch();
        _outline.SetColumnSearching(false);
    }

    // Cancels the search that runs, if any, and moves the search number on so that its result is dropped.
    private void CancelSearch()
    {
        _searchNumber++;
        _searchCancel?.Cancel();
        _searchCancel = null;
    }

    // Removes the pause's timer, if one runs.
    private void RemovePause()
    {
        if (_pauseTimer is not null)
        {
            _app.RemoveTimeout(_pauseTimer);
            _pauseTimer = null;
        }
    }
}
