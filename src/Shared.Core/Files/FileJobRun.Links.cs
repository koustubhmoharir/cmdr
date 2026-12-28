using LinkState = Shared.Core.FileIdentity.LinkState;

namespace Shared.Core;

/// <summary>Hard links among the files that a move takes to another file system (Linux): they stay one file.</summary>
internal sealed partial class FileJobRun
{
    private readonly MovedLinks _movedLinks = new();

    /// <summary>A test hook: the result of <c>link</c> is taken to be a failure when this gives a value other than 0.</summary>
    internal static readonly AsyncLocal<Func<int>?> LinkFailure = new();

    /// <summary>
    /// Makes <paramref name="temp"/> another name of the copy that an earlier name of the same file became. False, with nothing left at
    /// <paramref name="temp"/>, when there is none or it cannot be linked; the file is then copied.
    /// </summary>
    private bool TryLinkMoved(LinkState source, string temp)
    {
        if (_movedLinks.Find(source) is not { } placed)
        {
            return false;
        }

        // The copy must still be the file that was put there.
        if (FileIdentity.TryReadLinkState(placed.Target) is not { } target || !target.SameContent(placed.State))
        {
            return false;
        }

        if ((LinkFailure.Value?.Invoke() ?? 0) != 0 || LinuxNative.Link(placed.Target, temp) != 0)
        {
            return false;
        }

        // The name may have been given to another file between the check and the link.
        if (FileIdentity.TryReadLinkState(temp) is not { } linked || !linked.SameContent(placed.State))
        {
            DeleteQuietly(temp);
            return false;
        }

        _progress.AddBytes((long)source.Length);
        return true;
    }

    /// <summary>The files with several names that a move has placed, until all their names are placed.</summary>
    internal sealed class MovedLinks
    {
        /// <summary>Where a file was put, and what was put there.</summary>
        internal readonly record struct Placed(string Target, LinkState State);

        private readonly Dictionary<FileIdentity.FileKey, (LinkState Source, Placed Copy, uint Names)> _files = [];

        /// <summary>How many files are still waited for.</summary>
        internal int Count => _files.Count;

        /// <summary>
        /// Where an earlier name of <paramref name="source"/> was put. It is looked up whatever the link count is now, which is lower
        /// once earlier names are deleted. An inode can be reused, so the length and modified time must be the same too.
        /// </summary>
        internal Placed? Find(LinkState source) =>
            _files.TryGetValue(source.Key, out var file) && file.Source.SameContent(source) ? file.Copy : null;

        /// <summary>
        /// Records that a name of <paramref name="source"/> is now at <paramref name="copy"/>. A file is forgotten once as many names
        /// were placed as it had links, so that a later file with its inode is not taken for it.
        /// </summary>
        internal void Record(LinkState source, Placed copy)
        {
            if (_files.TryGetValue(source.Key, out var file) && file.Source.SameContent(source))
            {
                file = (file.Source, copy, file.Names + 1);
            }
            else if (source.Links > 1)
            {
                file = (source, copy, 1);
            }
            else
            {
                _files.Remove(source.Key);
                return;
            }

            if (file.Names >= file.Source.Links)
            {
                _files.Remove(source.Key);
            }
            else
            {
                _files[source.Key] = file;
            }
        }
    }
}
