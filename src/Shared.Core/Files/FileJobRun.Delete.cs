namespace Shared.Core;

/// <summary>Deleting a tree, and counting it before a copy.</summary>
internal sealed partial class FileJobRun
{
    /// <summary>
    /// Deletes one entry. A folder is only opened here: its entries are deleted by the walk, and the folder itself once it is empty. A link
    /// is removed as a link, and what it points to is never touched.
    /// </summary>
    /// <param name="path">The entry to delete.</param>
    /// <param name="stack">The open folders of the walk.</param>
    /// <param name="known">
    /// The kind of the entry as its folder's listing gave it, on Windows. Null for a top-level source, whose kind is read by
    /// <see cref="FileEntry.Kind"/>. A known child that has gone since the listing is gone, as a missing child is.
    /// </param>
    private void DeleteEntry(string path, Stack<Frame> stack, EntryKind? known = null)
    {
        _cancel.ThrowIfCancellationRequested();
        _progress.SetCurrent(path);
        try
        {
            EntryKind kind = known ?? FileEntry.Kind(path);
            if (kind == EntryKind.Missing)
            {
                if (stack.Count > 0)
                {
                    return; // Something else deleted it since its folder was listed, and gone is what was asked for.
                }

                Fail(path, $"Cannot delete '{path}' because it does not exist.");
                return;
            }

            // A listed child that has gone since the listing: gone is what was asked for.
            bool listedChild = known is not null && stack.Count > 0;
            if (kind == EntryKind.Folder)
            {
                _progress.OnEntering?.Invoke(path);
                try
                {
                    stack.Push(DeleteFrame(path));
                }
                catch (DirectoryNotFoundException) when (listedChild)
                {
                    // The folder went after it was listed.
                }

                return;
            }

            try
            {
                DeleteLeaf(path, kind);
            }
            catch (DirectoryNotFoundException) when (listedChild)
            {
                return; // The folder that held the entry went after it was listed.
            }

            _progress.ItemDone();
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            FailFrom(path, ex);
        }
    }

    /// <summary>
    /// The frame that deletes the entries of a folder. On Windows the kinds come from the same listing, so that no entry is asked about
    /// again; elsewhere the names are listed and each entry is read when it is reached.
    /// </summary>
    private Frame DeleteFrame(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            List<(string Name, EntryKind Kind)> entries = FolderListing.Kinds(path);
            var names = entries.Select(entry => entry.Name).ToList();
            var kinds = entries.Select(entry => entry.Kind).ToList();
            return new Frame(path, "", names, Created: false, Moving: false, Mode: null, Modified: null, _errors.Count, _skipEvents, kinds);
        }

        return new Frame(path, "", ListNames(path), Created: false, Moving: false, Mode: null, Modified: null, _errors.Count, _skipEvents);
    }

    /// <summary>Removes a file, a FIFO, or a link. A link to a folder is removed without its target, as Windows needs a folder call for it.</summary>
    private static void DeleteLeaf(string path, EntryKind kind)
    {
        if (kind == EntryKind.Link && OperatingSystem.IsWindows() && Directory.Exists(path))
        {
            Directory.Delete(path, recursive: false);
        }
        else
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Counts the files, links and specials under <paramref name="root"/>, and the bytes of the files, so that a copy or a cross-device move
    /// has a total to show. Cancellable. A folder that cannot be read is not counted here: the copy reports it when it reaches it.
    /// </summary>
    private void Scan(List<string> sources)
    {
        foreach (string source in sources)
        {
            if (Copying || (Moving && !SameDeviceAsDestination(source)))
            {
                ScanTree(source);
            }
        }
    }

    private void ScanTree(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            _cancel.ThrowIfCancellationRequested();
            string path = pending.Pop();
            try
            {
                switch (FileEntry.Kind(path))
                {
                    case EntryKind.Folder:
                        foreach (string name in ListNames(path))
                        {
                            pending.Push(Path.Join(path, name));
                        }

                        break;

                    case EntryKind.File:
                        _progress.AddTotals(1, new FileInfo(path).Length);
                        break;

                    case EntryKind.Link or EntryKind.Special:
                        _progress.AddTotals(1, 0);
                        break;
                }
            }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
            {
                // The copy reports this entry when it reaches it, so the count simply leaves it out.
            }
        }
    }

    /// <summary>Whether a move can be a rename. A device that cannot be read is treated as another one, so the move is counted.</summary>
    private bool SameDeviceAsDestination(string source)
    {
        try
        {
            return FileEntry.SameDevice(source, _destination);
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return false;
        }
    }
}
