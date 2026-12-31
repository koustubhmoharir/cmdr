using Shared.Core;
using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Termex;

/// <summary>
/// The text of an entry of an archive, open read-only in a tab of its own. The text is a copy that is read when the tab is opened, so nothing is saved
/// and the archive is not changed. The view is the text editor's, in its read-only mode, with the same search, go to line, wrap, line numbers and
/// highlighting. It has no language server and is not restored with the workspace.
/// </summary>
internal sealed class ReadOnlyTextSession : ToolSession
{
    /// <summary>The message for a content that is too large to open, which the editor's limit also applies to.</summary>
    internal const string TooLarge = "The text is larger than the 16 MiB limit.";

    private readonly TextEditorView _view;

    /// <summary>Creates the tab of an entry's text, which is shown at once.</summary>
    /// <param name="workspace">The workspace, which the view uses for its dialogs and its settings.</param>
    /// <param name="archivePath">The archive's file.</param>
    /// <param name="entry">The entry's path in the archive, with '/' between its parts.</param>
    /// <param name="stamp">The entry's size and time when its text was read.</param>
    /// <param name="text">The text of the entry, read by <see cref="ReadEntry"/>.</param>
    /// <param name="display">The line numbers the text editor shows, which the entry's view shares.</param>
    internal ReadOnlyTextSession(Workspace workspace, string archivePath, string entry, (long? Size, DateTime? Modified) stamp, SourceText text, TextDisplayOptions display)
    {
        ArchivePath = archivePath;
        EntryPath = entry;
        Stamp = stamp;
        // The path is the archive preview's, so that both take the same choice of language.
        _view = new TextEditorView(workspace, ArchiveEntries.FullPathOf(archivePath, entry), text, display, readOnly: true, onDisk: false);
    }

    /// <summary>The archive's file, which the tab names.</summary>
    internal string ArchivePath { get; }

    /// <summary>The entry's path in the archive. Together with <see cref="ArchivePath"/> it tells the tab of one entry from another.</summary>
    internal string EntryPath { get; }

    /// <summary>The entry's size and time when its text was read, which tell that the entry has changed since.</summary>
    internal (long? Size, DateTime? Modified) Stamp { get; }

    /// <summary>The tab's label: the entry's name, and the archive's name in brackets, as in <c>file.cs (foo.zip)</c>.</summary>
    internal string TabLabel => $"{Name(EntryPath)} ({System.IO.Path.GetFileName(ArchivePath)})";

    /// <summary>The path the tab shows in the title: the archive's name, then the entry's path, as in <c>foo.zip › dir/file.cs</c>.</summary>
    public override string Path => $"{System.IO.Path.GetFileName(ArchivePath)} › {EntryPath}";

    /// <inheritdoc/>
    public override View View => _view;

    /// <inheritdoc/>
    public override void Activate()
    {
        // Another tab may have changed the line numbers or the wrap while this one was hidden.
        _view.ApplyLineNumbers();
        _view.ApplyWrap();
        _view.Area.SetFocus();
    }

    /// <summary>
    /// Reads the text of an entry as the text editor reads a file: the same decoding, and at most the editor's limit. A content that is too large is
    /// refused before it is read when its declared length says so, and whatever is read is checked as it arrives.
    /// </summary>
    /// <param name="archive">The entries of the archive, as they were when the text was asked for.</param>
    /// <param name="entry">The entry's path.</param>
    /// <param name="cancellation">Stops the reading.</param>
    /// <returns>The text, decoded.</returns>
    /// <exception cref="TextFileException">The entry is too large, or is not text.</exception>
    /// <exception cref="Shared.Core.ArchiveException">The entry cannot be read from the archive.</exception>
    /// <exception cref="IOException">The archive cannot be read.</exception>
    internal static SourceText ReadEntry(ArchiveListing archive, string entry, long? declared, CancellationToken cancellation)
    {
        if (declared is { } length && length > TextEditorFactory.MaxBytes) throw new TextFileException(TooLarge) { Path = entry };
        using Stream content = archive.OpenContent(entry, cancellation);
        return ReadText(content, entry, cancellation);
    }

    // The bytes of the content, read in pieces so that the limit stops a larger one at once, then decoded as the text editor decodes a file.
    private static SourceText ReadText(Stream content, string entry, CancellationToken cancellation)
    {
        using var bytes = new MemoryStream();
        var piece = new byte[64 * 1024];
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            int read = content.Read(piece, 0, piece.Length);
            if (read == 0) break;
            if (bytes.Length + read > TextEditorFactory.MaxBytes) throw new TextFileException(TooLarge) { Path = entry };
            bytes.Write(piece, 0, read);
        }

        return TextEditorFactory.Decode(bytes.ToArray(), entry);
    }

    private static string Name(string entry)
    {
        int slash = entry.LastIndexOf('/');
        return slash < 0 ? entry : entry[(slash + 1)..];
    }
}
