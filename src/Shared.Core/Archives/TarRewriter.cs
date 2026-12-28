using System.Formats.Tar;
using System.IO.Compression;

namespace Shared.Core;

/// <summary>
/// Writes a plain tar archive that is the kept entries of an old one, copied block for block, followed by the added items. A kept hard link
/// whose file is dropped becomes a regular file with the content, mode and time of the link. The end of the archive is written by the tar
/// writer, so it always has its two zero blocks.
/// </summary>
internal static class TarRewriter
{
    private const int CopyBuffer = 81920;
    private const int EndBlock = 512;

    /// <summary>Writes the new tar to <paramref name="destination"/>, which must not exist.</summary>
    /// <param name="source">The plain tar that the kept entries are copied from.</param>
    /// <param name="layout">The layout of <paramref name="source"/>.</param>
    /// <param name="drops">The paths whose entries are dropped.</param>
    /// <param name="addedFor">
    /// The items to add after the kept entries, each with its path in the archive. It is given the keys of the paths that the archive keeps,
    /// so that the items can make up the folders that the kept entries do not hold.
    /// </param>
    /// <param name="destination">The plain tar to write.</param>
    /// <param name="progress">Reports the bytes done and the bytes expected, or null.</param>
    /// <param name="cancellation">Stops the write.</param>
    internal static void Write(
        string source,
        TarLayout layout,
        ArchiveDrops drops,
        Func<IReadOnlySet<string>, IReadOnlyList<ArchiveAddedItem>> addedFor,
        string destination,
        Action<long, long>? progress,
        CancellationToken cancellation)
    {
        var kept = new List<TarGroup>();
        var converted = new List<(TarGroup Link, TarGroup File)>();
        var lastFile = new Dictionary<string, TarGroup>(PathComparison.Comparer);
        var keptKeys = new HashSet<string>(PathComparison.Comparer);

        // The last entry of each path. An earlier hard link of a path is never converted: the later entry of the path takes its place, and
        // a converted link is written at the end, which would put it after that entry.
        var lastIndex = new Dictionary<string, int>(PathComparison.Comparer);
        for (int i = 0; i < layout.Groups.Count; i++)
        {
            if (!layout.Groups[i].IsGlobal && layout.Groups[i].Type is not null && ArchivePath.KeyOf(layout.Groups[i].Name, backslashSeparates: false) is { } own)
            {
                lastIndex[own] = i;
            }
        }

        for (int i = 0; i < layout.Groups.Count; i++)
        {
            TarGroup group = layout.Groups[i];
            if (group.IsGlobal || group.Type is null)
            {
                kept.Add(group);
                continue;
            }

            string? key = ArchivePath.KeyOf(group.Name, backslashSeparates: false);
            bool dropped = key is not null && drops.DropsKey(key);
            if (key is not null && !dropped)
            {
                keptKeys.Add(key);
            }

            if (key is not null && group.Type is TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile)
            {
                lastFile[key] = group;
            }

            if (!dropped && key is not null && group.Type == TarEntryType.HardLink && ArchivePath.KeyOf(group.LinkName, backslashSeparates: false) is { } target
                && drops.DropsKey(target) && lastFile.TryGetValue(target, out TarGroup? file))
            {
                if (lastIndex[key] == i)
                {
                    converted.Add((group, file));
                }

                continue;
            }

            if (!dropped)
            {
                kept.Add(group);
            }
        }

        IReadOnlyList<ArchiveAddedItem> added = addedFor(keptKeys);
        long expected = kept.Sum(group => group.End - group.Start) + converted.Sum(item => item.File.DataLength) + added.Sum(item => item.Kind == ArchiveNodeKind.File ? item.Size : 0);
        long done = 0;
        void Advance(long bytes)
        {
            done += bytes;
            progress?.Invoke(done, expected);
        }

        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        foreach (TarGroup group in kept)
        {
            CopyRange(input, group.Start, group.End - group.Start, output, cancellation, Advance);
        }

        long beforeWriter = output.Position;
        using (var writer = new TarWriter(output, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach ((TarGroup link, TarGroup file) in converted)
            {
                using Stream content = new SectionStream(input, file.DataOffset, file.DataLength);
                var entry = new PaxTarEntry(TarEntryType.RegularFile, link.Name)
                {
                    DataStream = content,
                    Mode = link.Mode,
                    ModificationTime = link.ModificationTime,
                };
                writer.WriteEntry(entry);
                Advance(file.DataLength);
            }

            foreach (ArchiveAddedItem item in added.OrderBy(item => item.Path, StringComparer.Ordinal))
            {
                AddItem(writer, item, cancellation, Advance);
            }
        }

        // The tar writer ends the archive with its two zero blocks only when it has written an entry. Otherwise they are written here.
        if (output.Position == beforeWriter)
        {
            output.Write(new byte[2 * EndBlock]);
        }
    }

    /// <summary>Compresses a plain tar to a gzip file, with the optimal level. Both files are not the same file.</summary>
    internal static void Gzip(string plain, string destination, CancellationToken cancellation)
    {
        using var input = new FileStream(plain, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            var buffer = new byte[CopyBuffer];
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                gzip.Write(buffer, 0, read);
            }
        }
    }

    private static void AddItem(TarWriter writer, ArchiveAddedItem item, CancellationToken cancellation, Action<long> advance)
    {
        DateTimeOffset modified = item.ModifiedUtc is { } time
            ? new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc))
            : DateTimeOffset.UnixEpoch;
        switch (item.Kind)
        {
            case ArchiveNodeKind.Folder:
                writer.WriteEntry(new PaxTarEntry(TarEntryType.Directory, item.Path + "/")
                {
                    Mode = item.Mode ?? (UnixFileMode)0x1ED,
                    ModificationTime = modified,
                });
                return;

            case ArchiveNodeKind.Link:
                writer.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, item.Path)
                {
                    LinkName = item.LinkTarget ?? string.Empty,
                    Mode = item.Mode ?? (UnixFileMode)0x1FF,
                    ModificationTime = modified,
                });
                return;
        }

        if (!ArchiveAddition.IsRegularFile(item.DiskPath))
        {
            throw new ArchiveException($"'{ArchivePaths.NameOf(item.Path)}' is gone, or is no longer a regular file, so nothing was saved.");
        }

        using var content = new FileStream(item.DiskPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (content.Length != item.Size)
        {
            throw new ArchiveException($"'{ArchivePaths.NameOf(item.Path)}' changed while the archive was saved, so nothing was changed.");
        }

        var entry = new PaxTarEntry(TarEntryType.RegularFile, item.Path)
        {
            DataStream = new ProgressStream(content, cancellation, advance),
            Mode = item.Mode ?? (UnixFileMode)0x1A4,
            ModificationTime = modified,
        };
        try
        {
            writer.WriteEntry(entry);
        }
        catch (IOException ex)
        {
            throw new ArchiveException($"'{ArchivePaths.NameOf(item.Path)}' changed while the archive was saved, so nothing was changed.", ex);
        }
    }

    private static void CopyRange(FileStream input, long from, long length, Stream output, CancellationToken cancellation, Action<long> advance)
    {
        if (from < 0 || length < 0 || from + length > input.Length)
        {
            throw new ArchiveException("The archive changed while it was being saved, so nothing was changed.");
        }

        input.Position = from;
        var buffer = new byte[CopyBuffer];
        long remaining = length;
        while (remaining > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            int read = input.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
            if (read == 0)
            {
                throw new ArchiveException("The archive changed while it was being saved, so nothing was changed.");
            }

            output.Write(buffer, 0, read);
            remaining -= read;
            advance(read);
        }
    }

    /// <summary>A read-only view of a part of the file, so that a hard link can be written from the content of the file it copies.</summary>
    private sealed class SectionStream(FileStream file, long offset, long length) : Stream
    {
        private long _position;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => _position;
            set => _position = value;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int at, int count)
        {
            int wanted = (int)Math.Min(count, length - _position);
            if (wanted <= 0)
            {
                return 0;
            }

            file.Position = offset + _position;
            int read = file.Read(buffer, at, wanted);
            _position += read;
            return read;
        }

        public override long Seek(long target, SeekOrigin origin)
        {
            _position = origin switch
            {
                SeekOrigin.Begin => target,
                SeekOrigin.Current => _position + target,
                _ => length + target,
            };
            return _position;
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int at, int count) => throw new NotSupportedException();
    }

    /// <summary>The content of an added file, counted for progress and cancelled at each read.</summary>
    private sealed class ProgressStream(Stream inner, CancellationToken cancellation, Action<long> advance) : Stream
    {
        public override bool CanRead => true;

        // The tar writer needs the length before the content, so the stream must be seekable like the file it wraps.
        public override bool CanSeek => inner.CanSeek;

        public override bool CanWrite => false;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int at, int count)
        {
            cancellation.ThrowIfCancellationRequested();
            int read = inner.Read(buffer, at, count);
            advance(read);
            return read;
        }

        public override long Seek(long target, SeekOrigin origin) => inner.Seek(target, origin);

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int at, int count) => throw new NotSupportedException();
    }
}
