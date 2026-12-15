using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>
/// The Windows Recycle Bin. An item is moved with the shell's file operation, one item per operation, on a thread of its own in a
/// single-threaded apartment, which the shell's objects require.
/// </summary>
/// <remarks>NOT VERIFIED ON WINDOWS: written without a Windows machine to run it on.</remarks>
public static partial class TrashBin
{
    private const string NoRecycleBinOnDrive = "its drive has no Recycle Bin";
    private const string TooLargeForRecycleBin = "it is too large for the Recycle Bin or its drive has none";

    /// <summary>Why the item cannot go to the Recycle Bin, or null when it can. The item must exist.</summary>
    [SupportedOSPlatform("windows")]
    private static string? RecycleBinUnavailable(string fullPath)
    {
        string root = Path.GetPathRoot(fullPath) ?? "";
        if (root.Length == 0)
        {
            return NoRecycleBinOnDrive;
        }

        var info = new WindowsShell.SHQUERYRBINFO { cbSize = Marshal.SizeOf<WindowsShell.SHQUERYRBINFO>() };
        return WindowsShell.SHQueryRecycleBin(root, ref info) < 0 ? NoRecycleBinOnDrive : null;
    }

    /// <summary>
    /// Moves the item to the Recycle Bin on a single-threaded apartment thread, and rethrows on the caller whatever that thread threw.
    /// The item must exist.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static string? MoveToRecycleBin(string fullPath)
    {
        RequireItem(fullPath);
        string? reason = RecycleBinUnavailable(fullPath);
        if (reason is not null)
        {
            return reason;
        }

        string? refusal = null;
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                refusal = RecycleOnApartmentThread(fullPath);
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
        return refusal;
    }

    /// <summary>Initializes COM on the calling thread, recycles the item, and balances the initialization.</summary>
    [SupportedOSPlatform("windows")]
    private static string? RecycleOnApartmentThread(string fullPath)
    {
        int hr = WindowsShell.CoInitializeEx(0, WindowsShell.CoinitApartmentThreaded | WindowsShell.CoinitDisableOle1Dde);
        if (hr < 0)
        {
            throw HResultFailure(hr);
        }

        try
        {
            return RecycleItem(fullPath);
        }
        finally
        {
            WindowsShell.CoUninitialize();
        }
    }

    /// <summary>Creates the shell item for the path, and recycles it with a file operation of its own.</summary>
    [SupportedOSPlatform("windows")]
    private static string? RecycleItem(string fullPath)
    {
        int hr = WindowsShell.SHCreateItemFromParsingName(fullPath, 0, in WindowsShell.ShellItemIid, out nint item);
        if (hr < 0)
        {
            throw HResultFailure(hr);
        }

        try
        {
            hr = WindowsShell.CoCreateInstance(in WindowsShell.FileOperationClsid, 0, WindowsShell.ClsctxAll, in WindowsShell.FileOperationIid, out nint instance);
            if (hr < 0)
            {
                throw HResultFailure(hr);
            }

            // The wrapper takes its own reference, so this one is released whether or not the wrapping succeeded.
            IFileOperation operation;
            try
            {
                operation = (IFileOperation)new StrategyBasedComWrappers().GetOrCreateObjectForComInstance(instance, CreateObjectFlags.UniqueInstance);
            }
            finally
            {
                Marshal.Release(instance);
            }

            try
            {
                return DeleteToRecycleBin(operation, item, fullPath);
            }
            finally
            {
                ((ComObject)(object)operation).FinalRelease();
            }
        }
        finally
        {
            Marshal.Release(item);
        }
    }

    /// <summary>
    /// Queues the item's delete, which recycles it, and performs it. Returns the reason when the shell would have deleted it permanently,
    /// and throws for a failure. Null when the item was recycled, which is checked by looking for it.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static string? DeleteToRecycleBin(IFileOperation operation, nint item, string fullPath)
    {
        const uint flags = WindowsShell.FofSilent | WindowsShell.FofNoConfirmation | WindowsShell.FofAllowUndo
            | WindowsShell.FofNoErrorUi | WindowsShell.FofxEarlyFailure | WindowsShell.FofxRecycleOnDelete;
        int hr = operation.SetOperationFlags(flags);
        if (hr < 0)
        {
            throw HResultFailure(hr);
        }

        var sink = new RecycleSink();
        hr = operation.Advise(sink, out uint cookie);
        if (hr < 0)
        {
            throw HResultFailure(hr);
        }

        try
        {
            hr = operation.DeleteItem(item, 0);
            if (hr < 0)
            {
                throw HResultFailure(hr);
            }

            int performed = operation.PerformOperations();

            // The answer to an abort is the item itself: if it is still there, it was not moved.
            _ = operation.GetAnyOperationsAborted(out _);

            if (sink.WouldNotRecycle)
            {
                return TooLargeForRecycleBin;
            }

            if (performed < 0)
            {
                throw HResultFailure(performed);
            }

            if (sink.DeleteFailure < 0)
            {
                throw HResultFailure(sink.DeleteFailure);
            }

            if (FileEntry.Kind(fullPath) != EntryKind.Missing)
            {
                throw new IOException($"'{fullPath}' was not moved to the Recycle Bin.");
            }

            return null;
        }
        finally
        {
            operation.Unadvise(cookie);
        }
    }

    private static IOException HResultFailure(int hr) =>
        new(Marshal.GetExceptionForHR(hr)?.Message ?? $"HRESULT 0x{hr:X8}", hr);
}
