using System.Text;

namespace Shared.Core;

/// <summary>
/// The content walk's file system operations on 64-bit Linux, through libc (see <see cref="LinuxDirectory"/>). A folder is listed with
/// <c>readdir</c>, whose <c>d_type</c> gives each entry's kind without a call per entry; only an entry of unknown kind is looked up
/// with <c>statx</c>. A file is read with <c>pread</c>, so a search costs one open, the reads and one close.
/// </summary>
internal sealed class ContentWalkLinux : ContentWalkIo
{
    /// <inheritdoc/>
    public override ContentChild Root(string fullPath)
    {
        byte[] native = new byte[Encoding.UTF8.GetByteCount(fullPath) + 1];
        Encoding.UTF8.GetBytes(fullPath, native);
        return new ContentChild(string.Empty, fullPath, native, ContentKind.Folder);
    }

    /// <inheritdoc/>
    public override List<ContentChild>? List(ContentChild folder)
    {
        if (folder.NativePath is not { } folderNative)
        {
            return null;
        }

        nint directory = LinuxDirectory.OpenDirectory(folderNative);
        if (directory == 0)
        {
            return null;
        }

        try
        {
            var children = new List<ContentChild>();
            for (nint entry = LinuxDirectory.ReadEntry(directory); entry != 0; entry = LinuxDirectory.ReadEntry(directory))
            {
                ReadOnlySpan<byte> name = LinuxDirectory.EntryName(entry);
                if (name.SequenceEqual("."u8) || name.SequenceEqual(".."u8))
                {
                    continue;
                }

                string text = Encoding.UTF8.GetString(name);
                string fullPath = JoinPath(folder.FullPath, text);
                if (name.SequenceEqual(".git"u8))
                {
                    children.Add(new ContentChild(text, fullPath, null, ContentKind.GitEntry));
                    continue;
                }

                byte[] native = JoinNative(folderNative, name);
                ContentKind? kind = KindOf(LinuxDirectory.EntryType(entry), native);
                if (kind is { } known)
                {
                    children.Add(new ContentChild(text, fullPath, native, known));
                }
            }

            return children;
        }
        finally
        {
            LinuxDirectory.CloseDirectory(directory);
        }
    }

    /// <inheritdoc/>
    public override ContentReader? Open(ContentChild file)
    {
        if (file.NativePath is not { } native)
        {
            return null;
        }

        int descriptor = LinuxDirectory.OpenFile(native);
        return descriptor < 0 ? null : new LinuxReader(descriptor);
    }

    /// <summary>The kind of an entry from its <c>d_type</c>, or from <c>statx</c> when the file system did not record it. Null for other kinds.</summary>
    private static ContentKind? KindOf(byte type, byte[] native)
    {
        if (type == LinuxDirectory.DtReg)
        {
            return ContentKind.File;
        }

        if (type == LinuxDirectory.DtDir)
        {
            return ContentKind.Folder;
        }

        if (type != LinuxDirectory.DtUnknown)
        {
            return null;
        }

        int mode = LinuxDirectory.EntryModeType(native);
        return mode switch
        {
            LinuxDirectory.ModeRegular => ContentKind.File,
            LinuxDirectory.ModeDirectory => ContentKind.Folder,
            _ => null,
        };
    }

    /// <summary>The path of an entry as the operating system's text form: the folder's path, a separator when it has none, then the name.</summary>
    private static string JoinPath(string folder, string name)
    {
        return folder.EndsWith('/') ? folder + name : folder + "/" + name;
    }

    /// <summary>The native path of an entry: the folder's bytes, a separator when needed, the raw name bytes, then the terminating NUL.</summary>
    private static byte[] JoinNative(byte[] folderNative, ReadOnlySpan<byte> name)
    {
        // The folder's path without its terminating NUL.
        int folderLength = folderNative.Length - 1;
        bool separator = folderLength == 0 || folderNative[folderLength - 1] != (byte)'/';
        byte[] result = new byte[folderLength + (separator ? 1 : 0) + name.Length + 1];
        folderNative.AsSpan(0, folderLength).CopyTo(result);
        int at = folderLength;
        if (separator)
        {
            result[at++] = (byte)'/';
        }

        name.CopyTo(result.AsSpan(at));
        return result;
    }

    /// <summary>A file opened through libc. The descriptor is closed once.</summary>
    private sealed class LinuxReader : ContentReader
    {
        private int _descriptor;

        public LinuxReader(int descriptor)
        {
            _descriptor = descriptor;
        }

        public override int Read(Span<byte> buffer, long offset)
        {
            return LinuxDirectory.ReadAt(_descriptor, buffer, offset);
        }

        public override void Dispose()
        {
            if (_descriptor >= 0)
            {
                LinuxDirectory.CloseFile(_descriptor);
                _descriptor = -1;
            }
        }
    }
}
