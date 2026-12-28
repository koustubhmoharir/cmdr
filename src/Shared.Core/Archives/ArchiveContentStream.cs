namespace Shared.Core;

/// <summary>
/// The content of one file of an archive, read through its pass. Disposing it closes the archive and gives back the store's reference, so it
/// reads on after the document is closed. The store is released once, however often it is disposed.
/// </summary>
internal sealed class ArchiveContentStream(ArchivePass pass, ArchiveStore store) : ForwardStream
{
    private readonly Stream _content = pass.Content;
    private bool _released;

    public override int Read(byte[] buffer, int offset, int count) => _content.Read(buffer, offset, count);

    public override int Read(Span<byte> buffer) => _content.Read(buffer);

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_released)
        {
            _released = true;
            pass.Dispose();
            store.Release();
        }

        base.Dispose(disposing);
    }
}
