using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>
/// P/Invoke and COM declarations for the Windows shell's Recycle Bin, used by <see cref="TrashBin"/>. The COM interfaces are source
/// generated: <see cref="IFileOperation"/> is called on the object the shell creates, and <see cref="RecycleSink"/> is given to it.
/// Every method returns an HRESULT as an <see cref="int"/> with <see cref="PreserveSigAttribute"/>, so a failure comes back as a number
/// and not as an exception.
/// </summary>
/// <remarks>NOT VERIFIED ON WINDOWS: written without a Windows machine to run it on.</remarks>
[SupportedOSPlatform("windows")]
internal static partial class WindowsShell
{
    private const string Shell32 = "shell32.dll";
    private const string Ole32 = "ole32.dll";

    /// <summary>COINIT_APARTMENTTHREADED: a single-threaded apartment.</summary>
    internal const uint CoinitApartmentThreaded = 0x2;

    /// <summary>COINIT_DISABLE_OLE1DDE: no DDE support.</summary>
    internal const uint CoinitDisableOle1Dde = 0x4;

    /// <summary>CLSCTX_ALL: in-process, local and remote servers.</summary>
    internal const uint ClsctxAll = 0x17;

    /// <summary>FOF_SILENT: no progress window.</summary>
    internal const uint FofSilent = 0x4;

    /// <summary>FOF_NOCONFIRMATION: no confirmation dialogs. Used so that nothing waits for a person.</summary>
    internal const uint FofNoConfirmation = 0x10;

    /// <summary>FOF_ALLOWUNDO: the item goes to the Recycle Bin rather than being deleted.</summary>
    internal const uint FofAllowUndo = 0x40;

    /// <summary>FOF_NOERRORUI: no error dialogs.</summary>
    internal const uint FofNoErrorUi = 0x400;

    /// <summary>FOFX_EARLYFAILURE: the operation stops at the first failure.</summary>
    internal const uint FofxEarlyFailure = 0x00100000;

    /// <summary>FOFX_RECYCLEONDELETE: a delete recycles the item where the shell can.</summary>
    internal const uint FofxRecycleOnDelete = 0x00080000;

    /// <summary>TSF_DELETE_RECYCLE_IF_POSSIBLE: set in the flags of a delete that the shell would send to the Recycle Bin.</summary>
    internal const uint TsfDeleteRecycleIfPossible = 0x80;

    /// <summary>COPYENGINE_E_USER_CANCELLED: returned from a pre-delete notification to stop that item.</summary>
    internal const int CopyEngineUserCancelled = unchecked((int)0x80270000);

    /// <summary>IID_IShellItem.</summary>
    internal static readonly Guid ShellItemIid = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    /// <summary>CLSID_FileOperation.</summary>
    internal static readonly Guid FileOperationClsid = new("3AD05575-8857-4850-9277-11B85BDB8E09");

    /// <summary>IID_IFileOperation.</summary>
    internal static readonly Guid FileOperationIid = new("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8");

    /// <summary>
    /// SHQUERYRBINFO. The default sequential layout matches the C struct on 64-bit Windows, where its 64-bit fields sit at offsets 8 and 16.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    /// <summary>
    /// Reports the size and item count of the Recycle Bin of a drive. A failing HRESULT means the drive has no Recycle Bin.
    /// </summary>
    /// <returns>An HRESULT: negative is failure.</returns>
    [LibraryImport(Shell32, EntryPoint = "SHQueryRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHQueryRecycleBin(string root, ref SHQUERYRBINFO info);

    /// <summary>Creates a shell item for a path. The item is returned with one reference, which the caller releases.</summary>
    /// <returns>An HRESULT: negative is failure.</returns>
    [LibraryImport(Shell32, EntryPoint = "SHCreateItemFromParsingName", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHCreateItemFromParsingName(string path, nint bindContext, in Guid riid, out nint item);

    /// <summary>Creates an object of a class and returns an interface pointer to it, with one reference that the caller releases.</summary>
    /// <returns>An HRESULT: negative is failure.</returns>
    [LibraryImport(Ole32)]
    internal static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

    /// <summary>Initializes COM on the calling thread. S_OK and S_FALSE both mean it must be balanced by <see cref="CoUninitialize"/>.</summary>
    /// <returns>An HRESULT: negative is failure, and then there is nothing to balance.</returns>
    [LibraryImport(Ole32)]
    internal static partial int CoInitializeEx(nint reserved, uint coInit);

    /// <summary>Balances a successful <see cref="CoInitializeEx"/> on the calling thread.</summary>
    [LibraryImport(Ole32)]
    internal static partial void CoUninitialize();
}

/// <summary>The shell's file operation: queues deletes and renames, then performs them. Its vtable order is the shell's.</summary>
[SupportedOSPlatform("windows")]
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8")]
internal partial interface IFileOperation
{
    [PreserveSig]
    int Advise(IFileOperationProgressSink pfops, out uint pdwCookie);

    [PreserveSig]
    int Unadvise(uint dwCookie);

    [PreserveSig]
    int SetOperationFlags(uint dwOperationFlags);

    [PreserveSig]
    int SetProgressMessage(string pszMessage);

    [PreserveSig]
    int SetProgressDialog(nint popd);

    [PreserveSig]
    int SetProperties(nint pproparray);

    [PreserveSig]
    int SetOwnerWindow(nint hwndOwner);

    [PreserveSig]
    int ApplyPropertiesToItem(nint psiItem);

    [PreserveSig]
    int ApplyPropertiesToItems(nint punkItems);

    [PreserveSig]
    int RenameItem(nint psiItem, string pszNewName, nint pfopsItem);

    [PreserveSig]
    int RenameItems(nint pUnkItems, string pszNewName);

    [PreserveSig]
    int MoveItem(nint psiItem, nint psiDestinationFolder, string pszNewName, nint pfopsItem);

    [PreserveSig]
    int MoveItems(nint punkItems, nint psiDestinationFolder);

    [PreserveSig]
    int CopyItem(nint psiItem, nint psiDestinationFolder, string pszCopyName, nint pfopsItem);

    [PreserveSig]
    int CopyItems(nint punkItems, nint psiDestinationFolder);

    [PreserveSig]
    int DeleteItem(nint psiItem, nint pfopsItem);

    [PreserveSig]
    int DeleteItems(nint punkItems);

    [PreserveSig]
    int NewItem(nint psiDestinationFolder, uint dwFileAttributes, string pszName, string pszTemplateName, nint pfopsItem);

    [PreserveSig]
    int PerformOperations();

    [PreserveSig]
    int GetAnyOperationsAborted(out int pfAnyOperationsAborted);
}

/// <summary>The progress notifications of an <see cref="IFileOperation"/>. Its vtable order is the shell's.</summary>
[SupportedOSPlatform("windows")]
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2")]
internal partial interface IFileOperationProgressSink
{
    [PreserveSig]
    int StartOperations();

    [PreserveSig]
    int FinishOperations(int hrResult);

    [PreserveSig]
    int PreRenameItem(uint dwFlags, nint psiItem, string pszNewName);

    [PreserveSig]
    int PostRenameItem(uint dwFlags, nint psiItem, string pszNewName, int hrRename, nint psiNewlyCreated);

    [PreserveSig]
    int PreMoveItem(uint dwFlags, nint psiItem, nint psiDestinationFolder, string pszNewName);

    [PreserveSig]
    int PostMoveItem(uint dwFlags, nint psiItem, nint psiDestinationFolder, string pszNewName, int hrMove, nint psiNewlyCreated);

    [PreserveSig]
    int PreCopyItem(uint dwFlags, nint psiItem, nint psiDestinationFolder, string pszNewName);

    [PreserveSig]
    int PostCopyItem(uint dwFlags, nint psiItem, nint psiDestinationFolder, string pszNewName, int hrCopy, nint psiNewlyCreated);

    [PreserveSig]
    int PreDeleteItem(uint dwFlags, nint psiItem);

    [PreserveSig]
    int PostDeleteItem(uint dwFlags, nint psiItem, int hrDelete, nint psiNewlyCreated);

    [PreserveSig]
    int PreNewItem(uint dwFlags, nint psiDestinationFolder, string pszNewName);

    [PreserveSig]
    int PostNewItem(uint dwFlags, nint psiDestinationFolder, string pszNewName, string pszTemplateName, uint dwFileAttributes, int hrNew, nint psiNewItem);

    [PreserveSig]
    int UpdateProgress(uint iWorkTotal, uint iWorkSoFar);

    [PreserveSig]
    int ResetTimer();

    [PreserveSig]
    int PauseTimer();

    [PreserveSig]
    int ResumeTimer();
}

/// <summary>
/// The progress sink given to an <see cref="IFileOperation"/> for one delete. It stops the shell before it would delete an item
/// permanently, and records a delete that failed.
/// </summary>
[SupportedOSPlatform("windows")]
[GeneratedComClass]
internal sealed partial class RecycleSink : IFileOperationProgressSink
{
    /// <summary>True once the shell has been about to delete an item permanently, which means it could not recycle it.</summary>
    public bool WouldNotRecycle { get; private set; }

    /// <summary>The HRESULT of a failed delete, or 0 when none failed.</summary>
    public int DeleteFailure { get; private set; }

    public int StartOperations() => 0;

    public int FinishOperations(int hrResult) => 0;

    public int PreRenameItem(uint dwFlags, nint psiItem, string pszNewName) => 0;

    public int PostRenameItem(uint dwFlags, nint psiItem, string pszNewName, int hrRename, nint psiNewlyCreated) => 0;

    public int PreMoveItem(uint dwFlags, nint psiItem, nint psiDestinationFolder, string pszNewName) => 0;

    public int PostMoveItem(uint dwFlags, nint psiItem, nint psiDestinationFolder, string pszNewName, int hrMove, nint psiNewlyCreated) => 0;

    public int PreCopyItem(uint dwFlags, nint psiItem, nint psiDestinationFolder, string pszNewName) => 0;

    public int PostCopyItem(uint dwFlags, nint psiItem, nint psiDestinationFolder, string pszNewName, int hrCopy, nint psiNewlyCreated) => 0;

    public int PreDeleteItem(uint dwFlags, nint psiItem)
    {
        if ((dwFlags & WindowsShell.TsfDeleteRecycleIfPossible) != 0)
        {
            return 0;
        }

        // The shell would delete this item permanently. Stop it instead.
        WouldNotRecycle = true;
        return WindowsShell.CopyEngineUserCancelled;
    }

    public int PostDeleteItem(uint dwFlags, nint psiItem, int hrDelete, nint psiNewlyCreated)
    {
        if (hrDelete < 0)
        {
            DeleteFailure = hrDelete;
        }

        return 0;
    }

    public int PreNewItem(uint dwFlags, nint psiDestinationFolder, string pszNewName) => 0;

    public int PostNewItem(uint dwFlags, nint psiDestinationFolder, string pszNewName, string pszTemplateName, uint dwFileAttributes, int hrNew, nint psiNewItem) => 0;

    public int UpdateProgress(uint iWorkTotal, uint iWorkSoFar) => 0;

    public int ResetTimer() => 0;

    public int PauseTimer() => 0;

    public int ResumeTimer() => 0;
}
