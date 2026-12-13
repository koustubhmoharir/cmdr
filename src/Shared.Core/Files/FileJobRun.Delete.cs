namespace Shared.Core;

/// <summary>Deleting a tree, and counting it before a copy.</summary>
internal sealed partial class FileJobRun
{
    /// <summary>
    /// Deletes one entry. A folder is only opened here: its entries are deleted by the walk, and the folder itself once it is empty. A link
    /// is removed as a link, and what it points to is never touched.
    /// </summary>
    private void DeleteEntry(string path, Stack<Frame> stack)
    {
        _cancel.ThrowIfCancellationRequested();
        _progress.SetCurrent(path);
        try
        {
            EntryKind kind = FileEntry.Kind(path);
            if (kind == EntryKind.Missing)
            {
                if (stack.Count > 0)
                {
                    return; // Something else deleted it since its folder was listed, and gone is what was asked for.
                }

                Fail(path, $"Cannot delete '{path}' because it does not exist.");
                return;
            }

            if (kind == EntryKind.Folder)
            {
                stack.Push(new Frame(path, "", ListNames(path), Created: false, Moving: false, Mode: null, Modified: null, _errors.Count, _skipEvents));
                return;
            }

            DeleteLeaf(path, kind);
            _progress.ItemDone();
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            FailFrom(path, ex);
        }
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
