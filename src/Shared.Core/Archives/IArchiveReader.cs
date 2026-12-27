namespace Shared.Core;

/// <summary>
/// A forward pass over the entries of one archive. It is not a file system: content is streamed, and only the current entry is held.
/// The zip and tar readers both implement it, so that a third-party library can be added behind the same shape later.
/// </summary>
internal interface IArchiveReader : IDisposable
{
    /// <summary>The next entry, or null at the end. The content of the previous entry is closed by this call.</summary>
    /// <exception cref="ArchiveException">The archive is damaged, or it uses something that termex cannot open.</exception>
    ArchiveEntry? Next();

    /// <summary>The content of the entry last returned by <see cref="Next"/>, when it is a file. Valid until the next call to <see cref="Next"/>.</summary>
    Stream Content { get; }
}
