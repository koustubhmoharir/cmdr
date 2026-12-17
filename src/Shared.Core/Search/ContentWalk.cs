namespace Shared.Core;

/// <summary>What a content walk makes of one entry of a folder. Links, devices, FIFOs and sockets are not listed at all.</summary>
internal enum ContentKind
{
    /// <summary>A regular file, which is searched.</summary>
    File,

    /// <summary>A folder, which is entered unless it is excluded or ignored.</summary>
    Folder,

    /// <summary>A <c>.git</c> entry of any kind. It is never entered or searched; its presence makes a nested repository.</summary>
    GitEntry,
}

/// <summary>One entry of a listed folder, or the root of a walk.</summary>
/// <param name="Name">The entry's name, decoded leniently from its bytes.</param>
/// <param name="FullPath">The entry's full path, in the form the operating system uses.</param>
/// <param name="NativePath">The path for the libc calls: null-terminated UTF-8 bytes of the path. Null on the managed path.</param>
/// <param name="Kind">What the entry is.</param>
internal sealed record ContentChild(string Name, string FullPath, byte[]? NativePath, ContentKind Kind);

/// <summary>
/// The file system operations of a content walk, in one of two forms: the libc calls on Linux, or the managed APIs elsewhere. A walk
/// calls it from several threads at once, so an implementation holds no state that a call changes.
/// </summary>
internal abstract class ContentWalkIo
{
    /// <summary>The root of a walk, for a folder given by its full path.</summary>
    /// <param name="fullPath">The full path of the folder.</param>
    public abstract ContentChild Root(string fullPath);

    /// <summary>
    /// The entries of a folder that are files, folders or <c>.git</c> entries. A link, device, FIFO or socket is left out. Null when the
    /// folder cannot be read, and the folder is then skipped.
    /// </summary>
    /// <param name="folder">The folder to list.</param>
    public abstract List<ContentChild>? List(ContentChild folder);

    /// <summary>
    /// Opens a regular file for reading. Null when it cannot be opened, and the file is then skipped. The reader must be disposed.
    /// </summary>
    /// <param name="file">The file, a regular file as <see cref="List"/> gave it.</param>
    public abstract ContentReader? Open(ContentChild file);
}

/// <summary>Reads an open file at an offset, as <see cref="ReadAt"/> does. It is disposed when the file's search ends.</summary>
internal abstract class ContentReader : IDisposable
{
    /// <summary>Reads bytes at an offset. It returns 0 at the end of the file, and also when the read fails.</summary>
    /// <param name="buffer">The buffer to fill, possibly partly.</param>
    /// <param name="offset">The offset of the first byte to read.</param>
    public abstract int Read(Span<byte> buffer, long offset);

    /// <summary>Releases the file.</summary>
    public abstract void Dispose();
}
