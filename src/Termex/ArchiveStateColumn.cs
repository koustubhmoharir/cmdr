using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;

namespace Termex;

/// <summary>
/// The State column of the archive tab: what the save will do to an entry, as <c>added</c>, <c>replaced</c> or <c>deleted</c>, and <c>changed</c> for a
/// folder that stays as it is while something below it does not. It is shown only while a listed entry has a state.
/// </summary>
internal static class ArchiveStateColumn
{
    /// <summary>Makes the column. It asks for the listing each time, since a change of the archive makes a new one.</summary>
    /// <param name="archive">The archive's file, which the full paths of the entries start with.</param>
    /// <param name="listing">The listing that the list shows now.</param>
    internal static FileListColumn Of(string archive, Func<ArchiveListing> listing)
    {
        ArchiveListing? read = null;
        HashSet<string> above = [];

        // The folders above a change are found once for a listing, not once for each cell.
        string StateOf(FolderEntry entry)
        {
            ArchiveListing now = listing();
            if (!ReferenceEquals(now, read))
            {
                above = FoldersAboveChanges(now);
                read = now;
            }

            string path = ArchiveEntries.EntryPathOf(archive, entry.FullPath);
            return now.Find(path)?.Change switch
            {
                ArchiveChange.Added => "added",
                ArchiveChange.Replaced => "replaced",
                ArchiveChange.Deleted => "deleted",
                ArchiveChange.None when above.Contains(path) => "changed",
                _ => string.Empty,
            };
        }

        return new FileListColumn(
            "State",
            null,
            StateOf,
            RightAligned: false,
            MinWidth: 5,
            MaxWidth: 8,
            Foreground: null,
            NameWidthNeeded: 20,
            HideWhenEmpty: true,
            Parts: (entry, colors) =>
            {
                string state = StateOf(entry);
                return [new FileListPart(state, state switch
                {
                    "added" => colors.FolderName,
                    "replaced" => colors.FileName,
                    "deleted" => PickerColors.Missing,
                    _ => PickerColors.Directory,
                })];
            });
    }

    private static HashSet<string> FoldersAboveChanges(ArchiveListing listing)
    {
        var folders = new HashSet<string>(PathComparison.Comparer);
        foreach (ArchiveNode node in listing.Below(string.Empty))
        {
            if (node.Change == ArchiveChange.None) continue;
            string path = node.Path;
            for (int slash = path.LastIndexOf('/'); slash > 0; slash = path.LastIndexOf('/'))
            {
                path = path[..slash];
                if (!folders.Add(path)) break;
            }
        }

        return folders;
    }
}
