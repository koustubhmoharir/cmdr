using System.Security;
using Mdedit.Tui;
using Scratchpad.Core;
using Scratchpad.Core.Saving;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Scratchpad.Tui;

/// <summary>
/// Opens scratchpads in a workspace: AsciiDoc files whose header has the attribute of a scratchpad. It comes before the AsciiDoc
/// editor, which opens every other AsciiDoc file.
/// </summary>
public sealed class ScratchpadEditorFactory : IEditorFactory, IEditorFactoryRefusal
{
    // The start of a file that is read to look for the attribute.
    private const int StartBytes = 4096;

    public string Id => "pad";
    public string Name => "Scratchpad";

    public bool Matches(string path) => Inspect(path) is { Marked: true, Error: null };

    public string? Refusal(string path) =>
        Inspect(path).Error is { } error ? $"Not a scratchpad: line {error.Line}: {error.Message}" : null;

    public IEditorSession? Open(IEditorHost host, string path, FileCreation creation)
    {
        ArgumentNullException.ThrowIfNull(host);
        string full = System.IO.Path.GetFullPath(path);
        var scheduler = new AppSaveScheduler(host.App);
        PadSaver saver;
        Pad pad;
        if (creation != FileCreation.None && MdeditHost.Missing(full))
        {
            if (!Directory.Exists(System.IO.Path.GetDirectoryName(full)))
            {
                throw new IOException($"{full}: directory does not exist");
            }

            if (creation == FileCreation.Ask && !MdeditHost.AskNewFile(host.App, full))
            {
                return null;
            }

            saver = PadSaver.Create(full, scheduler, out pad);
        }
        else
        {
            if (Directory.Exists(full))
            {
                throw new IOException($"{full}: is a directory");
            }

            saver = PadSaver.Open(full, scheduler, out pad);
        }

        var window = new PadWindow(saver, pad, host, new FileIncludeSource(full));
        return new PadSession(window, saver);
    }

    // Whether the file is an AsciiDoc file that names the scratchpad's attribute, and then why it is none. Only the start of a
    // file is read unless it has the attribute. A file that cannot be read has neither.
    private static (bool Marked, PadFormatError? Error) Inspect(string path)
    {
        if (System.IO.Path.GetExtension(path).ToLowerInvariant() is not (".adoc" or ".asciidoc" or ".asc"))
        {
            return default;
        }

        try
        {
            // Checked before the file is opened, since opening a FIFO would block.
            string full = System.IO.Path.GetFullPath(path);
            if (!File.Exists(full) || !FileIncludeSource.IsRegularFile(full))
            {
                return default;
            }

            using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = new byte[StartBytes];
            int length = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            if (!PadReader.HasMarker(Lenient(start.AsSpan(0, length))))
            {
                return default;
            }

            // A file over the limit of bytes that any text of a scratchpad takes is one that is too large.
            var bytes = new byte[(4 * PadLimits.MaxBytes) + 1];
            stream.Position = 0;
            length = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            if (length == bytes.Length)
            {
                return (true, new PadFormatError(1, "The scratchpad is larger than 1 MB"));
            }

            try
            {
                return (true, PadReader.Read(SourceText.Decode(bytes.AsSpan(0, length), full).Text).Error);
            }
            catch (TextFileException ex)
            {
                return (true, new PadFormatError(ex.Line ?? 1, ex.Message));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException)
        {
            return default;
        }
    }

    // The start of a file as text: it can end inside a character, and only the header's ASCII is looked for.
    private static string Lenient(ReadOnlySpan<byte> start)
    {
        if (start is [0xFF, 0xFE, ..])
        {
            return System.Text.Encoding.Unicode.GetString(start[2..]);
        }

        if (start is [0xFE, 0xFF, ..])
        {
            return System.Text.Encoding.BigEndianUnicode.GetString(start[2..]);
        }

        return System.Text.Encoding.UTF8.GetString(start is [0xEF, 0xBB, 0xBF, ..] ? start[3..] : start);
    }
}

internal sealed class PadSession : IEditorSession, IEditorNavigation, IEditorViewState
{
    private readonly PadWindow _window;
    private readonly PadSaver _saver;

    internal PadSession(PadWindow window, PadSaver saver)
    {
        _window = window;
        _saver = saver;
        window.Session = this;
        window.SessionChanged += OnChanged;
    }

    public View View => _window;
    public string Path => _saver.Path;
    public bool IsDirty => !_window.Leaving && _saver.IsDirty;
    public bool IsBusy => false;
    public long Revision => _window.Revision;
    public string? LossWarning => null;
    public event Action? Changed;
    private void OnChanged() => Changed?.Invoke();

    public bool PrepareToLeave()
    {
        _window.PrepareLeave();
        return true;
    }

    public void Activate() => _window.ActivateSession();
    public void Deactivate() => _window.DeactivateSession();
    public void Save(Action<bool> completed) => _window.SaveSession(completed);
    public Action CapturePosition() => _window.CapturePosition();
    public void GoToFragment(string fragment) => _window.GoToFragment(fragment);
    public string CaptureViewState() => _window.CaptureViewState();
    public void RestoreViewState(string state) => _window.RestoreViewState(state);

    public void Dispose()
    {
        _window.SessionChanged -= OnChanged;
        _window.Detach();
        _saver.Dispose();
        _window.Dispose();
    }
}
