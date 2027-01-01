using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using Shared.Core;

namespace Cleanup.Core;

[SupportedOSPlatform("windows")]
internal sealed class WindowsCleanupPlatform : ICleanupPlatform
{
    private readonly SecurityIdentifier _owner;

    public WindowsCleanupPlatform(string homeFolder, string tempFolder)
    {
        HomeFolder = homeFolder;
        TempFolder = tempFolder;
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        _owner = identity.User ?? throw new UnauthorizedAccessException("The current user has no SID.");
        RunsElevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public PlatformKind Kind => PlatformKind.Windows;
    public bool IsSupported => true;
    public string HomeFolder { get; }
    public string TempFolder { get; }
    public string UserToken => _owner.Value;
    public bool RunsElevated { get; }
    public bool CheckUsePerEntry => true;
    public int UncheckedProcesses => 0;

    public bool BelongsToCurrentUser(string path)
    {
        FileAttributes attributes = File.GetAttributes(path);
        if (IsReparseOrOffline(attributes))
        {
            return false;
        }

        FileSystemSecurity security = attributes.HasFlag(FileAttributes.Directory)
            ? new DirectoryInfo(path).GetAccessControl(AccessControlSections.Owner)
            : new FileInfo(path).GetAccessControl(AccessControlSections.Owner);
        return _owner.Equals(security.GetOwner(typeof(SecurityIdentifier)));
    }

    public bool MayBeTakenFromAnyUser(string path) => !IsReparseOrOffline(File.GetAttributes(path));

    private static bool IsReparseOrOffline(FileAttributes attributes) => (attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0;

    public IReadOnlyList<string> SqlServerFolders
    {
        get
        {
            const string key = @"SOFTWARE\Microsoft\Microsoft SQL Server";
            var folders = new List<string>();
            try
            {
                using RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using RegistryKey? names = machine.OpenSubKey(key + @"\Instance Names\SQL");
                if (names is null)
                {
                    return folders;
                }

                foreach (string instance in names.GetValueNames())
                {
                    if (names.GetValue(instance) is not string id)
                    {
                        continue;
                    }

                    try
                    {
                        using RegistryKey? server = machine.OpenSubKey($@"{key}\{id}\MSSQLServer");
                        foreach (string value in new[] { "DefaultLog", "DefaultData" })
                        {
                            if (server?.GetValue(value) is string folder && Path.IsPathFullyQualified(folder))
                            {
                                folders.Add(Path.TrimEndingDirectorySeparator(folder));
                            }
                        }
                    }
                    catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
                    {
                        // This instance gives no folder.
                    }
                }
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
            {
                // No folder, never an error.
            }

            return folders;
        }
    }

    public InUseAnswer InUse(string path) => WindowsTreeUsage.CheckUse(path);

    public bool IsProcessRunning(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return true; // An inaccessible process is not known to have ended.
        }
    }

    public string? DeviceOf(string path) => WindowsTreeUsage.DeviceOf(path);

    public TreeUsageReport Measure(string path, Func<string, bool>? onEntry, CancellationToken cancellation) =>
        WindowsTreeUsage.Measure(path, onEntry, cancellation);
}
