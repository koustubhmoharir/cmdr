namespace Shared.Core;

/// <summary>
/// A move of each source to the Trash. A source the Trash cannot take is set aside, and at the end of the job the host decides whether
/// those are deleted permanently.
/// </summary>
internal sealed partial class FileJobRun
{
    private readonly List<FileJobError> _setAside = [];

    /// <summary>True while the set-aside phase deletes permanently. Set only after the host has agreed.</summary>
    private bool _removingSetAside;

    private bool Trashing => _request.Kind == FileJobKind.Trash;

    /// <summary>
    /// Moves one top-level source to the Trash. A source that the Trash cannot take is added to the set-aside list: it is neither done nor
    /// an error until the host has answered for the whole list.
    /// </summary>
    private void TrashTop(string source)
    {
        string? refusal = _host.Guard("delete", source);
        if (refusal is not null)
        {
            Fail(source, refusal);
            return;
        }

        _progress.SetCurrent(source);
        try
        {
            if (FileEntry.Kind(source) == EntryKind.Missing)
            {
                Fail(source, $"Cannot delete '{source}' because it does not exist.");
                return;
            }

            string? reason = TrashBin.MoveToTrash(source);
            if (reason is null)
            {
                _progress.ItemDone();
                _done++;
            }
            else
            {
                _setAside.Add(new FileJobError(source, $"'{source}' cannot go to the {TrashBin.Name}: {reason}."));
            }
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            FailFrom(source, ex);
        }
    }

    /// <summary>
    /// Asks the host, once, what to do with the set-aside sources. The answer true deletes each one as a delete job would, and counts the
    /// ones that go without a new error. The answer false leaves them, and counts them as Left.
    /// </summary>
    private void SettleSetAside()
    {
        if (_setAside.Count == 0)
        {
            return;
        }

        _cancel.ThrowIfCancellationRequested();
        bool delete = _host.DeletePermanently(_setAside.ToArray());
        _cancel.ThrowIfCancellationRequested();
        if (!delete)
        {
            _left = _setAside.Count;
            return;
        }

        _removingSetAside = true;
        try
        {
            foreach (FileJobError item in _setAside)
            {
                int errorsBefore = _errors.Count;
                var stack = new Stack<Frame>();
                DeleteEntry(item.Path, stack);
                Drain(stack);
                if (_errors.Count == errorsBefore)
                {
                    _deleted++;
                }
            }
        }
        finally
        {
            _removingSetAside = false;
        }
    }
}
