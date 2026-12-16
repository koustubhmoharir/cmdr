using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>
/// The P/Invoke declarations of Everything's SDK. The DLL is chosen by the process's architecture: Everything64.dll for x64 and
/// EverythingARM64.dll for Arm64. The declarations name one library, <see cref="Library"/>, and a resolver maps it to the file, so that the
/// same declarations serve both. When the DLL is missing, a call throws <see cref="DllNotFoundException"/>, and the search then uses the file system.
/// </summary>
/// <remarks>
/// The SDK's functions are __stdcall, which is the only calling convention on x64 and Arm64. A BOOL is an int, and non-zero is true. The
/// settings are kept by the DLL, so these calls must be made one search at a time (see <see cref="EverythingApi"/>). An assembly can have
/// only one resolver, and this class sets it.
/// </remarks>
[SupportedOSPlatform("windows")]
internal static unsafe partial class EverythingNative
{
    internal const string Library = "EverythingSdk";

    static EverythingNative()
    {
        NativeLibrary.SetDllImportResolver(typeof(EverythingNative).Assembly, Resolve);
    }

    /// <summary>The DLL's file name for this process's architecture, or null for an architecture that the SDK does not ship a DLL for.</summary>
    internal static string? FileName() => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.X64 => "Everything64.dll",
        Architecture.Arm64 => "EverythingARM64.dll",
        _ => null,
    };

    /// <summary>Sets the search string, in the syntax of the Everything search box.</summary>
    [LibraryImport(Library, EntryPoint = "Everything_SetSearchW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial void SetSearchW(string search);

    /// <summary>Makes the search match against full paths rather than names. Non-zero enables it.</summary>
    [LibraryImport(Library, EntryPoint = "Everything_SetMatchPath")]
    internal static partial void SetMatchPath(int enable);

    /// <summary>The most results the next query returns. The total is still counted.</summary>
    [LibraryImport(Library, EntryPoint = "Everything_SetMax")]
    internal static partial void SetMax(uint max);

    /// <summary>Which parts of a result the query fetches. It must be set before the query (Everything 1.4.1 and later).</summary>
    [LibraryImport(Library, EntryPoint = "Everything_SetRequestFlags")]
    internal static partial void SetRequestFlags(uint flags);

    /// <summary>Runs the search and waits for the answer. Non-zero is success; zero means Everything did not answer (see <see cref="GetLastError"/>).</summary>
    [LibraryImport(Library, EntryPoint = "Everything_QueryW")]
    internal static partial int QueryW(int wait);

    /// <summary>The reason the last query did not answer: 2 when Everything is not running.</summary>
    [LibraryImport(Library, EntryPoint = "Everything_GetLastError")]
    internal static partial uint GetLastError();

    /// <summary>How many results the last query returned, at most the maximum that was set.</summary>
    [LibraryImport(Library, EntryPoint = "Everything_GetNumResults")]
    internal static partial uint GetNumResults();

    /// <summary>How many matches the last query had in all, including those that were not returned.</summary>
    [LibraryImport(Library, EntryPoint = "Everything_GetTotResults")]
    internal static partial uint GetTotResults();

    /// <summary>
    /// The file attributes of a result, as the file system gives them (see <c>EVERYTHING_REQUEST_ATTRIBUTES</c>). It is requested with the query,
    /// and is the invalid-attributes value (0xFFFFFFFF) when Everything could not give them.
    /// </summary>
    [LibraryImport(Library, EntryPoint = "Everything_GetResultAttributes")]
    internal static partial uint GetResultAttributes(uint index);

    /// <summary>
    /// Copies the full path of a result into the buffer. A null buffer gives the length, which is how big the buffer needs to be.
    /// </summary>
    [LibraryImport(Library, EntryPoint = "Everything_GetResultFullPathNameW")]
    internal static partial uint GetResultFullPathNameW(uint index, char* buffer, uint sizeInChars);

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != Library || FileName() is not { } file)
        {
            return IntPtr.Zero;
        }

        // The runtime searches as it does for any native library: the application's folder, and for a single-file application the folder it
        // extracts its native libraries to. Returning zero leaves the default search to report the missing DLL.
        return NativeLibrary.TryLoad(file, assembly, searchPath, out IntPtr handle) ? handle : IntPtr.Zero;
    }
}
