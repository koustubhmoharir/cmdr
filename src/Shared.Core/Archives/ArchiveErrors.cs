using System.Security.Cryptography;

namespace Shared.Core;

/// <summary>
/// Turns what a third-party library throws into what an archive read reports. The library's exceptions have many types, and most of them
/// mean that the archive is damaged, so they become an <see cref="ArchiveException"/> that says so. A password is the same message as for
/// zip. A cancel is an <see cref="OperationCanceledException"/>, even when the library has wrapped it. A failure of the archive file itself
/// is an <see cref="IOException"/> that is passed on as it is, since it is not a fault of the archive.
/// </summary>
internal static class ArchiveErrors
{
    /// <summary>The exception to throw in place of <paramref name="ex"/>, which was thrown while reading <paramref name="archiveName"/>.</summary>
    /// <param name="ex">What the library threw.</param>
    /// <param name="archiveName">The name of the archive file, for the message.</param>
    /// <param name="cancellation">Checked first: when it is cancelled, the answer is a cancel whatever the library threw.</param>
    /// <param name="entryName">The name of the entry being read, when the failure is in its content.</param>
    internal static Exception Translate(Exception ex, string archiveName, CancellationToken cancellation, string? entryName = null)
    {
        if (ex is OperationCanceledException)
        {
            return ex;
        }

        if (cancellation.IsCancellationRequested)
        {
            return new OperationCanceledException(cancellation);
        }

        if (ex is ArchiveException)
        {
            return ex;
        }

        if (FileFailure(ex) is { } file)
        {
            return file;
        }

        if (Contains(ex, IsPasswordFailure))
        {
            return new ArchiveException($"'{archiveName}' is protected by a password, which termex cannot open.", ex);
        }

        string where = entryName is null ? $"'{archiveName}'" : $"'{entryName}' in '{archiveName}'";
        if (Contains(ex, e => e is NotSupportedException or NotImplementedException))
        {
            return new ArchiveException($"{where} is unsupported: it uses something that termex does not read ({FirstLine(ex)}).", ex);
        }

        return new ArchiveException($"{where} is damaged: {FirstLine(ex)}", ex);
    }

    /// <summary>The failure of the archive file, when one is in the chain of <paramref name="ex"/>. It is an IOException of the file itself.</summary>
    internal static ArchiveFileException? FileFailure(Exception ex) => Find(ex, e => e is ArchiveFileException) as ArchiveFileException;

    private static bool IsPasswordFailure(Exception e) =>
        e is CryptographicException || e is SharpCompress.Common.CryptographicException;

    private static bool Contains(Exception ex, Func<Exception, bool> test) => Find(ex, test) is not null;

    private static Exception? Find(Exception ex, Func<Exception, bool> test)
    {
        // The chain is short, but a cycle would never end, so the walk is bounded.
        Exception? current = ex;
        for (int depth = 0; current is not null && depth < 32; depth++)
        {
            if (test(current))
            {
                return current;
            }

            current = current.InnerException;
        }

        return null;
    }

    private static string FirstLine(Exception ex)
    {
        string text = ex.Message;
        int end = text.IndexOfAny(['\r', '\n']);
        return (end >= 0 ? text[..end] : text).Trim();
    }
}

/// <summary>The archive file could not be read. It is an <see cref="IOException"/>, so it is not reported as damage.</summary>
internal sealed class ArchiveFileException(string message, Exception inner) : IOException(message, inner);
