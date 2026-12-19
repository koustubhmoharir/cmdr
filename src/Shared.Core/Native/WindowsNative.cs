using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>P/Invoke declarations for the Win32 file information API.</summary>
/// <remarks>
/// The parameters are blittable (<see cref="nint"/> for the handle, and a struct passed by <c>out</c>). BOOL return values are declared
/// as <see cref="int"/>: non-zero is success.
/// </remarks>
[SupportedOSPlatform("windows")]
internal static partial class WindowsNative
{
    private const string Kernel32 = "kernel32.dll";

    /// <summary>Fills <paramref name="info"/> for an open file. Non-zero is success.</summary>
    [LibraryImport(Kernel32, EntryPoint = "GetFileInformationByHandle", SetLastError = true)]
    internal static partial int GetFileInformationByHandle(nint file, out BY_HANDLE_FILE_INFORMATION info);

    /// <summary>
    /// Moves a file or folder. Without MOVEFILE_COPY_ALLOWED (2) a move to another volume fails with ERROR_NOT_SAME_DEVICE rather than copying,
    /// so the caller decides. Non-zero is success.
    /// </summary>
    [LibraryImport(Kernel32, EntryPoint = "MoveFileExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int MoveFileEx(string existingPath, string newPath, uint flags);

    /// <summary>Receives the progress of a <see cref="CopyFileEx"/>. Returns PROGRESS_CONTINUE (0) or PROGRESS_CANCEL (1).</summary>
    internal delegate uint CopyProgressRoutine(
        long totalFileSize,
        long totalBytesTransferred,
        long streamSize,
        long streamBytesTransferred,
        uint streamNumber,
        uint callbackReason,
        nint sourceFile,
        nint destinationFile,
        nint data);

    /// <summary>
    /// Copies a file with its attributes and alternate streams (such as the download mark). A progress routine that returns PROGRESS_CANCEL
    /// stops the copy with ERROR_REQUEST_ABORTED. Non-zero is success. The delegate is a parameter, which LibraryImport does not take.
    /// </summary>
    [DllImport(Kernel32, EntryPoint = "CopyFileExW", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern int CopyFileEx(
        string existingFileName,
        string newFileName,
        CopyProgressRoutine? progressRoutine,
        nint data,
        nint cancel,
        uint copyFlags);

    /// <summary>BY_HANDLE_FILE_INFORMATION: the attributes, the volume serial number and the file index (which with the serial identifies a file).</summary>
    // Native FILETIME consists of two DWORDs and has four-byte alignment.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct BY_HANDLE_FILE_INFORMATION
    {
        public uint FileAttributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }
}
